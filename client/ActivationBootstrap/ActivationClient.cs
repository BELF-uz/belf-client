using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Belf.ActivationBootstrap;

public sealed class ActivationClient(HttpClient http, RSA publicKey, Version clientVersion)
{
    private static readonly HashSet<string> KnownModules =
        ["core", "messaging", "files", "projects", "search", "proctoring"];
    private static readonly Regex Sha256Pattern = new("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);
    public async Task<StagedActivation> ActivateAndStageAsync(
        ActivationRequest request, string stagingDirectory, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync(
            "api/v1/client-activations", request, ActivationJsonContext.Default.ActivationRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
        var envelope = await response.Content.ReadFromJsonAsync(
            ActivationJsonContext.Default.ActivationEnvelope, cancellationToken)
            ?? throw new InvalidDataException("Activation service returned an empty response.");
        var manifest = VerifyEnvelope(envelope, publicKey);
        ValidateManifest(manifest, http.BaseAddress);

        Directory.CreateDirectory(stagingDirectory);
        var packages = new List<StagedPackage>();
        foreach (var package in manifest.Packages)
            packages.Add(new StagedPackage(package, await DownloadPackageAsync(package, stagingDirectory, cancellationToken)));
        return new StagedActivation(manifest, packages);
    }

    public ActivationManifest VerifyEnvelope(ActivationEnvelope envelope, RSA key)
    {
        var payload = Convert.FromBase64String(envelope.Payload);
        var signature = Convert.FromBase64String(envelope.Signature);
        if (!key.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Activation manifest signature is invalid.");
        return System.Text.Json.JsonSerializer.Deserialize(payload, ActivationJsonContext.Default.ActivationManifest)
            ?? throw new InvalidDataException("Activation manifest is empty.");
    }

    private void ValidateManifest(ActivationManifest manifest, Uri? activationBaseAddress)
    {
        if (manifest.SchemaVersion != 1 || manifest.ExpiresAt <= DateTimeOffset.UtcNow || manifest.ExpiresAt <= manifest.IssuedAt)
            throw new InvalidDataException("Activation manifest is expired or incompatible.");
        if (manifest.Modules.Count == 0 || manifest.Modules.Any(module => !KnownModules.Contains(module)) ||
            manifest.Modules.Distinct(StringComparer.Ordinal).Count() != manifest.Modules.Count)
            throw new InvalidDataException("Activation manifest contains invalid modules.");
        if (manifest.Packages.Select(package => package.ModuleId).Distinct(StringComparer.Ordinal).Count() != manifest.Packages.Count)
            throw new InvalidDataException("Activation manifest contains duplicate packages.");
        if (manifest.Packages.Select(package => package.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Packages.Count)
            throw new InvalidDataException("Activation manifest contains duplicate package file names.");
        foreach (var package in manifest.Packages)
        {
            if (!manifest.Modules.Contains(package.ModuleId, StringComparer.Ordinal) || package.SizeBytes <= 0 ||
                !Sha256Pattern.IsMatch(package.Sha256) || Path.GetFileName(package.FileName) != package.FileName ||
                !package.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(package.Version) || package.Version.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("Activation package metadata is invalid.");
            if (!Version.TryParse(package.MinClientVersion, out var minimum) ||
                (package.MaxClientVersion is not null && !Version.TryParse(package.MaxClientVersion, out _)))
                throw new InvalidDataException("Module compatibility range is invalid.");
            var maximum = package.MaxClientVersion is null ? null : Version.Parse(package.MaxClientVersion);
            if (clientVersion < minimum || maximum is not null && clientVersion > maximum)
                throw new InvalidDataException($"Module {package.ModuleId} is incompatible with client {clientVersion}.");
            var uri = new Uri(package.DownloadUrl, UriKind.Absolute);
            var localDevelopment = activationBaseAddress?.IsLoopback == true && uri.IsLoopback;
            if (uri.Scheme != Uri.UriSchemeHttps && !localDevelopment)
                throw new InvalidDataException("Activation packages must use HTTPS.");
        }
    }

    private async Task<string> DownloadPackageAsync(
        ModulePackage package, string stagingDirectory, CancellationToken cancellationToken)
    {
        var destination = Path.Combine(stagingDirectory, package.FileName);
        var temporary = destination + ".partial";
        try
        {
            using var response = await http.GetAsync(package.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                await source.CopyToAsync(target, cancellationToken);
            var info = new FileInfo(temporary);
            if (info.Length != package.SizeBytes) throw new InvalidDataException("Package size mismatch.");
            await using var stream = File.OpenRead(temporary);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            if (!actual.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Package hash mismatch.");
            File.Move(temporary, destination, true);
            return destination;
        }
        catch
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            throw;
        }
    }
}
