using System.Diagnostics;
using BelfProctor.Models;

namespace BelfProctor.UI;

/// <summary>
/// Opens the BELF web workspace in the user's default browser. The endpoint
/// agent stays UI-framework-free and can therefore be published as Native AOT.
/// </summary>
public static class WebDesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        var webUrl = string.IsNullOrWhiteSpace(settings.WebUrl)
            ? settings.ServerUrl
            : settings.WebUrl;
        var frontendUri = BuildFrontendUri(webUrl);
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
