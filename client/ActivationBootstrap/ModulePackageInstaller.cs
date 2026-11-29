using System.IO.Compression;
using System.Text.Json;

namespace Belf.ActivationBootstrap;

public sealed class ModulePackageInstaller
{
    private const int MaxEntries = 20_000;
    private const long MaxExpandedBytes = 512L * 1024 * 1024;
    public async Task<IReadOnlyList<InstalledModule>> InstallAsync(
        StagedActivation activation, string installRoot, CancellationToken cancellationToken = default)
    {
        var modulesRoot = Path.GetFullPath(Path.Combine(installRoot, "modules"));
        Directory.CreateDirectory(modulesRoot);
        var installed = new List<InstalledModule>();
        try
        {
            foreach (var staged in activation.Packages)
                installed.Add(await InstallOneAsync(staged, modulesRoot, cancellationToken));
            return installed;
        }
        catch
        {
            foreach (var module in installed.AsEnumerable().Reverse())
                await RestorePointerAsync(module, modulesRoot);
            throw;
        }
    }

    public async Task<InstalledModule> RollbackAsync(
        string moduleId, string installRoot, CancellationToken cancellationToken = default)
    {
        var modulesRoot = Path.GetFullPath(Path.Combine(installRoot, "modules"));
        var moduleRoot = SafeChild(modulesRoot, moduleId);
        var pointerPath = Path.Combine(moduleRoot, "current.json");
        if (!File.Exists(pointerPath)) throw new InvalidOperationException("Module is not installed.");
        var current = JsonSerializer.Deserialize(
            await File.ReadAllTextAsync(pointerPath, cancellationToken), ActivationJsonContext.Default.ModulePointer)
            ?? throw new InvalidDataException("Module pointer is invalid.");
        if (current.ModuleId != moduleId || string.IsNullOrWhiteSpace(current.PreviousVersion))
            throw new InvalidOperationException("No previous module version is available.");
        var previousPath = SafeChild(SafeChild(moduleRoot, "versions"), current.PreviousVersion);
        var markerPath = Path.Combine(previousPath, "module.json");
        if (!Directory.Exists(previousPath) || !File.Exists(markerPath))
            throw new InvalidDataException("Previous module version is incomplete.");
        var identity = JsonSerializer.Deserialize(
            await File.ReadAllTextAsync(markerPath, cancellationToken), ActivationJsonContext.Default.ModuleIdentity)
            ?? throw new InvalidDataException("Previous module identity is invalid.");
        if (identity.Id != moduleId || identity.Version != current.PreviousVersion)
            throw new InvalidDataException("Previous module identity does not match the pointer.");

        var rolledBack = new ModulePointer(moduleId, current.PreviousVersion, current.Version, DateTimeOffset.UtcNow);
        var temporary = pointerPath + ".rollback";
        await File.WriteAllTextAsync(temporary,
            JsonSerializer.Serialize(rolledBack, ActivationJsonContext.Default.ModulePointer), cancellationToken);
        File.Move(temporary, pointerPath, true);
        return new InstalledModule(moduleId, rolledBack.Version, previousPath, rolledBack.PreviousVersion);
    }

    public async Task SetEnabledAsync(
        string moduleId, string installRoot, bool enabled, CancellationToken cancellationToken = default)
    {
        var modulesRoot = Path.GetFullPath(Path.Combine(installRoot, "modules"));
        var moduleRoot = SafeChild(modulesRoot, moduleId);
        var pointerPath = Path.Combine(moduleRoot, "current.json");
        if (!File.Exists(pointerPath)) throw new InvalidOperationException("Module is not installed.");
        var current = JsonSerializer.Deserialize(
            await File.ReadAllTextAsync(pointerPath, cancellationToken), ActivationJsonContext.Default.ModulePointer)
            ?? throw new InvalidDataException("Module pointer is invalid.");
        if (current.ModuleId != moduleId) throw new InvalidDataException("Module pointer identity is invalid.");
        var markerPath = Path.Combine(moduleRoot, "disabled.json");
        if (enabled)
        {
            if (File.Exists(markerPath)) File.Delete(markerPath);
            return;
        }
        var temporary = markerPath + ".tmp";
        var marker = new DisabledModule(moduleId, current.Version, DateTimeOffset.UtcNow);
        await File.WriteAllTextAsync(temporary,
            JsonSerializer.Serialize(marker, ActivationJsonContext.Default.DisabledModule), cancellationToken);
        File.Move(temporary, markerPath, true);
    }

    private async Task<InstalledModule> InstallOneAsync(
        StagedPackage staged, string modulesRoot, CancellationToken cancellationToken)
    {
        var moduleRoot = SafeChild(modulesRoot, staged.Package.ModuleId);
        var versionsRoot = SafeChild(moduleRoot, "versions");
        var target = SafeChild(versionsRoot, staged.Package.Version);
        var temporary = target + $".installing-{Guid.NewGuid():N}";
        Directory.CreateDirectory(temporary);
        try
        {
            ExtractVerifiedZip(staged.Path, temporary);
            var marker = Path.Combine(temporary, "module.json");
            if (!File.Exists(marker)) throw new InvalidDataException("Module package does not contain module.json.");
            var identity = JsonSerializer.Deserialize(
                await File.ReadAllTextAsync(marker, cancellationToken), ActivationJsonContext.Default.ModuleIdentity)
                ?? throw new InvalidDataException("Module identity is empty.");
            if (identity.Id != staged.Package.ModuleId || identity.Version != staged.Package.Version)
                throw new InvalidDataException("Module package identity does not match activation manifest.");

            Directory.CreateDirectory(versionsRoot);
            if (!Directory.Exists(target)) Directory.Move(temporary, target);
            else Directory.Delete(temporary, true);

            var pointerPath = Path.Combine(moduleRoot, "current.json");
            string? previousVersion = null;
            if (File.Exists(pointerPath))
            {
                try
                {
                    previousVersion = JsonSerializer.Deserialize(
                        await File.ReadAllTextAsync(pointerPath, cancellationToken),
                        ActivationJsonContext.Default.ModulePointer)?.Version;
                }
                catch (JsonException) { }
            }
            if (previousVersion == staged.Package.Version) previousVersion = null;
            var pointer = new ModulePointer(staged.Package.ModuleId, staged.Package.Version, previousVersion, DateTimeOffset.UtcNow);
            var pointerTemp = pointerPath + ".tmp";
            Directory.CreateDirectory(moduleRoot);
            await File.WriteAllTextAsync(pointerTemp,
                JsonSerializer.Serialize(pointer, ActivationJsonContext.Default.ModulePointer), cancellationToken);
            File.Move(pointerTemp, pointerPath, true);
            var disabledMarker = Path.Combine(moduleRoot, "disabled.json");
            if (File.Exists(disabledMarker)) File.Delete(disabledMarker);
            return new InstalledModule(staged.Package.ModuleId, staged.Package.Version, target, previousVersion);
        }
        catch
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
            throw;
        }
    }

    private static void ExtractVerifiedZip(string archivePath, string destination)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > MaxEntries) throw new InvalidDataException("Module archive contains too many entries.");
        long expanded = 0;
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        foreach (var entry in archive.Entries)
        {
            expanded = checked(expanded + entry.Length);
            if (expanded > MaxExpandedBytes) throw new InvalidDataException("Module archive is too large after extraction.");
            var destinationPath = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!destinationPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Module archive contains an unsafe path.");
            if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destinationPath); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            entry.ExtractToFile(destinationPath, false);
        }
    }

    private static string SafeChild(string root, string child)
    {
        if (string.IsNullOrWhiteSpace(child) || child is "." or ".." || child.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Unsafe module path component.");
        var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, child));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe module path.");
        return full;
    }

    private async Task RestorePointerAsync(InstalledModule module, string modulesRoot)
    {
        var moduleRoot = SafeChild(modulesRoot, module.ModuleId);
        var pointerPath = Path.Combine(moduleRoot, "current.json");
        if (module.PreviousVersion is null)
        {
            if (File.Exists(pointerPath)) File.Delete(pointerPath);
            return;
        }
        var pointer = new ModulePointer(module.ModuleId, module.PreviousVersion, null, DateTimeOffset.UtcNow);
        var temporary = pointerPath + ".rollback";
        await File.WriteAllTextAsync(temporary,
            JsonSerializer.Serialize(pointer, ActivationJsonContext.Default.ModulePointer));
        File.Move(temporary, pointerPath, true);
    }

}
