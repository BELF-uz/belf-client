using System.IO;
using System.Windows;
using BelfProctor.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BelfProctor.UI;

public static class WebDesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        application.Run(new BelfWebDesktopWindow(settings));
    }
}

internal sealed class BelfWebDesktopWindow : Window
{
    private readonly WebView2 _webView = new();
    private readonly Uri _frontendUri;

    public BelfWebDesktopWindow(ProctorSettings settings)
    {
        _frontendUri = BuildFrontendUri(settings.ServerUrl);
        Title = "BELF";
        Width = 1280;
        Height = 800;
        MinWidth = 1000;
        MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _webView;
        Loaded += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        var userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BELF", "WebView2");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
        await _webView.EnsureCoreWebView2Async(environment);
        var core = _webView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;

        core.NavigationStarting += (_, args) =>
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var target) ||
                !SameOrigin(target, _frontendUri))
            {
                args.Cancel = true;
            }
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.Navigate(_frontendUri.AbsoluteUri);
    }

    internal static Uri BuildFrontendUri(string serverUrl)
    {
        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var configured) ||
            configured.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Некорректный адрес сервера BELF.");

        var builder = new UriBuilder(configured) { Path = "/", Query = "", Fragment = "" };
        return builder.Uri;
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase) &&
        left.Port == right.Port;
}
