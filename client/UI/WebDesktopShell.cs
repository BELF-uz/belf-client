using System.Diagnostics;
using BelfProctor.Models;

namespace BelfProctor.UI;

/// <summary>
/// Opens the BELF web workspace in the packaged desktop shell on Windows.
/// Keeping the WPF/WebView2 UI in a companion process lets the endpoint agent
/// remain cross-platform and Native AOT. Other platforms use the system browser.
/// </summary>
public static class WebDesktopShell
{
    private const int EmbeddedBrowserUnavailableExitCode = 20;

    public static void Run(ProctorSettings settings)
    {
        var webUrl = string.IsNullOrWhiteSpace(settings.WebUrl)
            ? settings.ServerUrl
            : settings.WebUrl;
        var frontendUri = BuildFrontendUri(webUrl);

        if (OperatingSystem.IsWindows() && TryRunEmbeddedBrowser(frontendUri))
            return;

        OpenSystemBrowser(frontendUri);
    }

    private static bool TryRunEmbeddedBrowser(Uri frontendUri)
    {
        var desktopExecutable = Path.Combine(AppContext.BaseDirectory, "BELF.Desktop.exe");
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
            return desktop.ExitCode != EmbeddedBrowserUnavailableExitCode;
        }
        catch
        {
            return false;
        }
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
