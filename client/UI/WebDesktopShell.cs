using System.IO;
using System.Windows;
using BelfProctor.Models;
using BelfProctor.Services.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BelfProctor.UI;

public static class WebDesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        try
        {
            application.Run(new BelfWebDesktopWindow(settings));
        }
        catch (Exception exception)
        {
            BelfWebDesktopWindow.ShowStartupError(exception);
        }
    }
}

internal sealed class BelfWebDesktopWindow : Window
{
    private readonly WebView2 _webView = new();
    private readonly Uri _frontendUri;
    private readonly Uri _bootstrapUri;
    private readonly Uri _refreshUri;
    private readonly string _serverUrl;
    private readonly string _clientId;
    private readonly string _encryptionKey;

    public BelfWebDesktopWindow(ProctorSettings settings)
    {
        ClientAccessProof.ValidateConfiguration(
            settings.ServerUrl,
            settings.ClientId,
            settings.EncryptionKey);

        _serverUrl = settings.ServerUrl;
        _clientId = settings.ClientId;
        _encryptionKey = settings.EncryptionKey;
        _frontendUri = BuildFrontendUri(settings.ServerUrl);
        _bootstrapUri = new Uri(_frontendUri, ClientAccessProof.BootstrapPath);
        _refreshUri = new Uri(_frontendUri, ClientAccessProof.RefreshPath);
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
        try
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

            AddClientAccessFilter(core, _bootstrapUri);
            AddClientAccessFilter(core, _refreshUri);
            core.WebResourceRequested += SignClientAccessRequest;

            var bootstrapRequest = environment.CreateWebResourceRequest(
                _bootstrapUri.AbsoluteUri,
                "POST",
                null,
                string.Empty);
            core.NavigateWithWebResourceRequest(bootstrapRequest);
        }
        catch (Exception exception)
        {
            ShowStartupError(exception);
            Close();
        }
    }

    private static void AddClientAccessFilter(CoreWebView2 core, Uri uri) =>
        core.AddWebResourceRequestedFilter(
            uri.AbsoluteUri,
            CoreWebView2WebResourceContext.All);

    private void SignClientAccessRequest(
        object? sender,
        CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (!string.Equals(args.Request.Method, "POST", StringComparison.Ordinal))
            return;

        var path = string.Equals(
            args.Request.Uri,
            _bootstrapUri.AbsoluteUri,
            StringComparison.Ordinal)
            ? ClientAccessProof.BootstrapPath
            : string.Equals(
                args.Request.Uri,
                _refreshUri.AbsoluteUri,
                StringComparison.Ordinal)
                ? ClientAccessProof.RefreshPath
                : null;
        if (path is null)
            return;

        var proof = ClientAccessProof.CreateRequest(
            _serverUrl,
            path,
            _clientId,
            _encryptionKey);
        foreach (var header in proof.Headers)
            args.Request.Headers.SetHeader(header.Key, header.Value);
    }

    internal static Uri BuildFrontendUri(string serverUrl)
        => ClientAccessProof.NormalizeOrigin(serverUrl);

    internal static void ShowStartupError(Exception exception)
    {
        var detail = exception is InvalidOperationException
            ? exception.Message
            : "Проверьте подключение к сети и наличие Microsoft Edge WebView2 Runtime.";
        System.Windows.MessageBox.Show(
            $"Не удалось открыть платформу BELF.\n\n{detail}",
            "BELF — ошибка входа",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase) &&
        left.Port == right.Port;
}
