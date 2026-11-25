using System.Text.Json;
using BelfProctor.Services.Modules;
using Xunit;

namespace BelfProctor.UnitTests;

public class InstalledModuleRegistryTests
{
    [Fact]
    public void Registry_RequiresMatchingPointerIdentityAndLicense()
    {
        var root = Path.Combine(Path.GetTempPath(), $"belf-modules-{Guid.NewGuid():N}");
        try
        {
            Install(root, "projects", "1.2.0");
            Install(root, "files", "1.0.0");
            var registry = new InstalledModuleRegistry(root, false);

            Assert.Equal(["projects"], registry.IntersectWithLicense(["projects", "messaging"]));
            File.WriteAllText(Path.Combine(root, "modules", "projects", "disabled.json"), "{}");
            Assert.Empty(registry.IntersectWithLicense(["projects"]));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Registry_FailsClosedForMissingOrMismatchedPackages()
    {
        var root = Path.Combine(Path.GetTempPath(), $"belf-modules-{Guid.NewGuid():N}");
        try
        {
            Install(root, "projects", "1.0.0", identityId: "files");
            Assert.Empty(new InstalledModuleRegistry(root, false).GetActiveModuleIds());
            Assert.Contains("projects", new InstalledModuleRegistry(Path.Combine(root, "missing"), true).GetActiveModuleIds());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void Install(string root, string id, string version, string? identityId = null)
    {
        var moduleRoot = Path.Combine(root, "modules", id);
        var versionRoot = Path.Combine(moduleRoot, "versions", version);
        Directory.CreateDirectory(versionRoot);
        File.WriteAllText(Path.Combine(moduleRoot, "current.json"), JsonSerializer.Serialize(new { moduleId = id, version }));
        File.WriteAllText(Path.Combine(versionRoot, "module.json"), JsonSerializer.Serialize(new { id = identityId ?? id, version }));
    }
}
