using System.Text.Json;
using System.IO;

namespace BelfProctor.Services.Modules;

public sealed class InstalledModuleRegistry
{
    private static readonly HashSet<string> KnownModuleIds =
        ["core", "messaging", "files", "projects", "search", "notifications", "audit", "calendar", "proctoring"];
    private readonly string _modulesRoot;
    private readonly bool _allowBundledFallback;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public InstalledModuleRegistry(string installRoot, bool allowBundledFallback)
    {
        _modulesRoot = Path.GetFullPath(Path.Combine(installRoot, "modules"));
        _allowBundledFallback = allowBundledFallback;
    }

    public IReadOnlySet<string> GetActiveModuleIds()
    {
        if (!Directory.Exists(_modulesRoot))
            return _allowBundledFallback
                ? new HashSet<string>(KnownModuleIds, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);

        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var moduleRoot in Directory.EnumerateDirectories(_modulesRoot))
        {
            var moduleId = Path.GetFileName(moduleRoot);
            if (!KnownModuleIds.Contains(moduleId) || File.Exists(Path.Combine(moduleRoot, "disabled.json"))) continue;
            try
            {
                var pointer = JsonSerializer.Deserialize<ModulePointer>(
                    File.ReadAllText(Path.Combine(moduleRoot, "current.json")), _json);
                if (pointer is null || pointer.ModuleId != moduleId || !SafeComponent(pointer.Version)) continue;
                var versionRoot = SafeChild(Path.Combine(moduleRoot, "versions"), pointer.Version);
                var identity = JsonSerializer.Deserialize<ModuleIdentity>(
                    File.ReadAllText(Path.Combine(versionRoot, "module.json")), _json);
                if (identity?.Id == moduleId && identity.Version == pointer.Version) active.Add(moduleId);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return active;
    }

    public IReadOnlySet<string> IntersectWithLicense(IEnumerable<string> licensedModules)
    {
        var installed = GetActiveModuleIds();
        return licensedModules.Where(installed.Contains).ToHashSet(StringComparer.Ordinal);
    }

    private static bool SafeComponent(string value) =>
        !string.IsNullOrWhiteSpace(value) && value is not "." and not ".." &&
        value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static string SafeChild(string root, string child)
    {
        if (!SafeComponent(child)) throw new InvalidDataException("Unsafe module version.");
        var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, child));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsafe module path.");
        return full;
    }

    private sealed record ModulePointer(string ModuleId, string Version);
    private sealed record ModuleIdentity(string Id, string Version);
}
