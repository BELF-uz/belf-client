using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace BelfProctor.Services;

/// <summary>A signed, complete client release. The server-provided archive hash is only
/// a transport check; the pinned BELF key authenticates the manifest and every file.</summary>
public static class ClientUpdatePackage
{
    public const string PublicKeyFile = "belf-update-public.pem";
    private const long MaxExpandedBytes = 1024L * 1024 * 1024;
    private const int MaxFiles = 5000;

    public static void VerifyAndExtract(string archivePath, string targetDirectory,
        string expectedVersion, string publicKeyPath)
    {
        if (!File.Exists(publicKeyPath)) throw new InvalidDataException("BELF update trust key is missing");
        if (!Version.TryParse(expectedVersion, out _)) throw new InvalidDataException("Invalid update version");
        using var archive = ZipFile.OpenRead(archivePath);
        var manifestEntry = archive.GetEntry("manifest.json")
            ?? throw new InvalidDataException("Update manifest is missing");
        var signatureEntry = archive.GetEntry("manifest.sig")
            ?? throw new InvalidDataException("Update signature is missing");
        if (manifestEntry.Length > 1024 * 1024 || signatureEntry.Length > 16 * 1024)
            throw new InvalidDataException("Update metadata exceeds size limit");
        byte[] manifestBytes;
        using (var stream = manifestEntry.Open())
        using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); manifestBytes = buffer.ToArray(); }
        string signatureText;
        using (var reader = new StreamReader(signatureEntry.Open())) signatureText = reader.ReadToEnd();
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(publicKeyPath));
        if (!rsa.VerifyData(manifestBytes, Convert.FromBase64String(signatureText.Trim()),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("BELF update signature is invalid");

        var manifest = JsonSerializer.Deserialize<UpdateManifest>(manifestBytes,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Invalid update manifest");
        if (!string.Equals(manifest.Version, expectedVersion, StringComparison.Ordinal) ||
            manifest.Files is null || manifest.Files.Count == 0 || manifest.Files.Count > MaxFiles)
            throw new InvalidDataException("Update manifest version or file count is invalid");

        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            if (entry.FullName is "manifest.json" or "manifest.sig") continue;
            ValidatePath(entry.FullName);
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                !files.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Update contains a link or duplicate path");
            expanded = checked(expanded + entry.Length);
            if (expanded > MaxExpandedBytes || files.Count > MaxFiles)
                throw new InvalidDataException("Update exceeds extraction limits");
        }
        if (files.Count != manifest.Files.Count || !files.ContainsKey("BELF.Client.exe"))
            throw new InvalidDataException("Update is incomplete or contains unlisted files");

        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            ValidatePath(file.Path);
            if (!expected.Add(file.Path) || !files.TryGetValue(file.Path, out var entry) ||
                !System.Text.RegularExpressions.Regex.IsMatch(file.Sha256 ?? "", "^[0-9a-fA-F]{64}$") ||
                file.Size != entry.Length)
                throw new InvalidDataException("Update file manifest is invalid");
        }

        // Verify all content before creating the target, so a corrupted package never
        // becomes an install candidate. Hash again while extracting (TOCTOU-safe).
        foreach (var file in manifest.Files)
        {
            using var input = files[file.Path].Open();
            var hash = SHA256.HashData(input);
            if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(file.Sha256)))
                throw new InvalidDataException($"Update file hash mismatch: {file.Path}");
        }
        if (Directory.Exists(targetDirectory))
            throw new IOException("Update target version already exists");
        Directory.CreateDirectory(targetDirectory);
        try
        {
            foreach (var file in manifest.Files)
            {
                var destination = Path.Combine(targetDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = files[file.Path].Open();
                using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                input.CopyTo(output);
                output.Flush(true);
                output.Position = 0;
                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(output), Convert.FromHexString(file.Sha256)))
                    throw new InvalidDataException($"Update changed during extraction: {file.Path}");
            }
        }
        catch
        {
            Directory.Delete(targetDirectory, true);
            throw;
        }
    }

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\\') ||
            path.Contains(':') || path.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException("Unsafe update file path");
    }

    public sealed record UpdateManifest(string Version, List<UpdateFile> Files);
    public sealed record UpdateFile(string Path, string Sha256, long Size);
}
