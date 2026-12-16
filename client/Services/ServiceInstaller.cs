using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Extensions.Logging;

namespace BelfProctor.Services;

/// <summary>
/// Self-installer for the BelfProctor Windows service.
///
/// The SCM-registered binPath includes <c>--auto-start</c> so the service
/// starts directly in worker mode.
/// </summary>
public static class ServiceInstaller
{
    public const string ServiceName = "BELFClientAgent";
    public const string DisplayName = "BELF Client Agent";
    public const string AutoStartArg = "--auto-start";

    public enum EnsureResult
    {
        AlreadyInstalled,
        Installed,
        ElevationRequested,
        Failed,
    }

    public static bool IsInstalled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var psi = CreateScStartInfo("query", ServiceName);
        try
        {
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(5000);
            // sc query exits 0 if service exists, 1060 if not.
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public static bool IsAdmin()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var p = new WindowsPrincipal(id);
            return p.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>
    /// Make sure the BelfProctor service exists and is started.
    /// If the current process is not elevated, relaunch the installed exe with
    /// UAC and signal the caller to exit. The relaunched copy runs from
    /// <paramref name="installedExePath"/> so the service binPath ends up
    /// pointing at the canonical install location.
    /// </summary>
    public static EnsureResult EnsureInstalled(string installedExePath, ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows()) return EnsureResult.Failed;
        if (IsInstalled())
        {
            logger?.LogInformation("Service already installed; ensuring it is running");
            TryStart(logger);
            return EnsureResult.AlreadyInstalled;
        }

        if (!IsAdmin())
        {
            logger?.LogInformation("Service install requires elevation; relaunching with UAC");
            if (RelaunchAsAdmin(installedExePath))
            {
                return EnsureResult.ElevationRequested;
            }
            return EnsureResult.Failed;
        }

        return Install(installedExePath, logger) ? EnsureResult.Installed : EnsureResult.Failed;
    }

    private static bool Install(string installedExePath, ILogger? logger)
    {
        if (!RunSc(CreateServiceStartInfo(installedExePath), logger))
        {
            return false;
        }
        // Recovery — restart on crash 5s/10s/30s, reset after 24h.
        RunSc(CreateScStartInfo("failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/10000/restart/30000"), logger);
        RunSc(CreateScStartInfo("description", ServiceName, "BELF corporate workspace and endpoint agent"), logger);
        return TryStart(logger);
    }

    internal static ProcessStartInfo CreateServiceStartInfo(string installedExePath)
    {
        // Pass the entire service command line as one argument. ArgumentList
        // escapes its literal quotes so sc.exe preserves paths with spaces.
        var binPath = $"\"{installedExePath}\" {AutoStartArg}";
        return CreateScStartInfo("create", ServiceName, "binPath=", binPath,
            "start=", "auto", "obj=", "LocalSystem", "DisplayName=", DisplayName);
    }

    private static bool TryStart(ILogger? logger)
    {
        return RunSc(CreateScStartInfo("start", ServiceName), logger, allowAlreadyRunning: true);
    }

    private static ProcessStartInfo CreateScStartInfo(params string[] args)
    {
        var psi = new ProcessStartInfo("sc.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        return psi;
    }

    private static bool RunSc(ProcessStartInfo psi, ILogger? logger, bool allowAlreadyRunning = false)
    {
        try
        {
            using var p = Process.Start(psi);
            if (p == null) return false;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            // 1056 = service already running, 1073 = service already exists.
            if (p.ExitCode == 0) return true;
            if (allowAlreadyRunning && p.ExitCode == 1056) return true;
            logger?.LogWarning(
                "sc.exe {Args} failed: code={Code} stdout={Stdout} stderr={Stderr}",
                string.Join(" ", psi.ArgumentList), p.ExitCode, stdout.Trim(), stderr.Trim());
            return false;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "sc.exe invocation threw");
            return false;
        }
    }

    private static bool RelaunchAsAdmin(string installedExePath)
    {
        try
        {
            // Prefer launching from the canonical install path so the elevated
            // child resolves its own MainModule.FileName to that path and the
            // service binPath ends up pointing there.
            var exe = installedExePath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                exe = Environment.ProcessPath;
            }
            if (string.IsNullOrWhiteSpace(exe)) return false;

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = "--install-service",
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            // User likely declined UAC.
            return false;
        }
    }
}
