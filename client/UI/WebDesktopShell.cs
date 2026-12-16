using System.Diagnostics;
using BelfProctor.Models;
using BelfProctor.Services.Platform;

namespace BelfProctor.UI;

/// <summary>
/// Opens the BELF workspace in the packaged native WebView companion. There is
/// intentionally no system-browser fallback: missing runtime components are an
/// installation error and must never bypass the BELF client boundary.
/// </summary>
public static class WebDesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var webUrl = string.IsNullOrWhiteSpace(settings.WebUrl)
            ? settings.ServerUrl
            : settings.WebUrl;
        var context = new DesktopLaunchContext(
            BuildFrontendUri(webUrl),
            ClientAccessProof.NormalizeOrigin(settings.ServerUrl),
            settings.ClientId,
            settings.EncryptionKey);
        var startInfo = CreateDesktopStartInfo(AppContext.BaseDirectory);
        if (!File.Exists(startInfo.FileName))
            throw new InvalidOperationException("Встроенный BELF Desktop не установлен.");

        using var desktop = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить встроенный BELF Desktop.");
        try
        {
            context.Write(desktop.StandardInput);
            desktop.StandardInput.Close();
            desktop.WaitForExit();
        }
        catch
        {
            if (!desktop.HasExited)
                desktop.Kill(entireProcessTree: true);
            throw;
        }

        if (desktop.ExitCode != 0)
            throw new InvalidOperationException(
                $"Встроенный BELF Desktop завершился с кодом {desktop.ExitCode}.");
    }

    internal static ProcessStartInfo CreateDesktopStartInfo(string baseDirectory)
    {
        var absoluteBaseDirectory = Path.GetFullPath(baseDirectory);
        return new ProcessStartInfo(GetDesktopExecutablePath(absoluteBaseDirectory))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            WorkingDirectory = absoluteBaseDirectory,
            CreateNoWindow = false,
        };
    }

    internal static string GetDesktopExecutablePath(string baseDirectory)
    {
        var absoluteBaseDirectory = Path.GetFullPath(baseDirectory);
        if (OperatingSystem.IsMacOS())
        {
            var bundledExecutable = Path.Combine(
                absoluteBaseDirectory,
                "BELF.Desktop.app",
                "Contents",
                "MacOS",
                "BELF.Desktop");
            if (File.Exists(bundledExecutable)) return bundledExecutable;
        }

        return Path.Combine(
            absoluteBaseDirectory,
            OperatingSystem.IsWindows() ? "BELF.Desktop.exe" : "BELF.Desktop");
    }

    internal static Uri BuildFrontendUri(string serverUrl) =>
        ClientAccessProof.NormalizeOrigin(serverUrl);
}
