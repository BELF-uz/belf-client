using System.Diagnostics;
using BelfProctor.Models;

namespace BelfProctor.UI;

/// <summary>
/// Opens the BELF web workspace in a packaged native WebView companion.
/// Keeping the UI in a companion process lets the endpoint agent remain
/// cross-platform and Native AOT while the shell uses each OS browser control.
/// </summary>
public static class WebDesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        var webUrl = string.IsNullOrWhiteSpace(settings.WebUrl)
            ? settings.ServerUrl
            : settings.WebUrl;
        var frontendUri = BuildFrontendUri(webUrl);

        if (TryRunEmbeddedBrowser(frontendUri))
            return;

        OpenSystemBrowser(frontendUri);
    }

    private static bool TryRunEmbeddedBrowser(Uri frontendUri)
    {
        var desktopExecutable = GetDesktopExecutablePath(AppContext.BaseDirectory);
        if (!File.Exists(desktopExecutable)) return false;

        try
        {
            var startInfo = new ProcessStartInfo(desktopExecutable)
            {
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            startInfo.ArgumentList.Add(frontendUri.AbsoluteUri);

            using var desktop = Process.Start(startInfo);
            if (desktop is null) return false;

            desktop.WaitForExit();
            return desktop.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    internal static string GetDesktopExecutablePath(string baseDirectory)
    {
        if (OperatingSystem.IsMacOS())
        {
            var bundledExecutable = Path.Combine(
                baseDirectory,
                "BELF.Desktop.app",
                "Contents",
                "MacOS",
                "BELF.Desktop");
            if (File.Exists(bundledExecutable)) return bundledExecutable;
        }

        return Path.Combine(
            baseDirectory,
            OperatingSystem.IsWindows() ? "BELF.Desktop.exe" : "BELF.Desktop");
    }

    private static void OpenSystemBrowser(Uri frontendUri)
    {
        Process.Start(new ProcessStartInfo(frontendUri.AbsoluteUri)
        {
            UseShellExecute = true,
        })?.Dispose();
    }

    internal static Uri BuildFrontendUri(string serverUrl)
    {
        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var configured) ||
            configured.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Некорректный адрес WebUI BELF.");

        return new UriBuilder(configured) { Path = "/", Query = "", Fragment = "" }.Uri;
    }
}
