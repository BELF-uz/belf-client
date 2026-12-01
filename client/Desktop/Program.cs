using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BelfDesktop;

internal static class Program
{
    private const int EmbeddedBrowserUnavailableExitCode = 20;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1 ||
            !Uri.TryCreate(args[0], UriKind.Absolute, out var frontendUri) ||
            frontendUri.Scheme is not ("http" or "https"))
        {
            MessageBox.Show(
                "Некорректный адрес WebUI BELF.",
                "BELF",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return EmbeddedBrowserUnavailableExitCode;
        }

        var application = new Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose,
        };
        var window = new BelfWebDesktopWindow(frontendUri);
        application.Run(window);

        return window.InitializationFailed
            ? EmbeddedBrowserUnavailableExitCode
            : 0;
    }
}

internal sealed class BelfWebDesktopWindow : Window
{
    private readonly WebView2 _webView = new();
    private readonly Uri _frontendUri;

    public BelfWebDesktopWindow(Uri frontendUri)
    {
        _frontendUri = frontendUri;
        Title = "BELF";
        Width = 1280;
        Height = 800;
        MinWidth = 1000;
        MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _webView;
        Loaded += InitializeAsync;
    }

    public bool InitializationFailed { get; private set; }

    private async void InitializeAsync(object sender, RoutedEventArgs eventArgs)
    {
        Loaded -= InitializeAsync;

        try
        {
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BELF",
                "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: userData);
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
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var target) ||
                    target.Scheme is not ("http" or "https"))
                    return;

                if (SameOrigin(target, _frontendUri))
                {
                    core.Navigate(target.AbsoluteUri);
                    return;
                }

                OpenExternal(target);
            };
            core.PermissionRequested += (_, args) =>
                args.State = CoreWebView2PermissionState.Deny;
            core.Navigate(_frontendUri.AbsoluteUri);
        }
        catch (Exception error)
        {
            InitializationFailed = true;
            MessageBox.Show(
                $"Не удалось запустить встроенный браузер BELF.\n\n{error.Message}\n\n" +
                "WebUI будет открыт в системном браузере.",
                "BELF",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Close();
        }
    }

    private static void OpenExternal(Uri target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target.AbsoluteUri)
            {
                UseShellExecute = true,
            })?.Dispose();
        }
        catch
        {
            // An external link must not terminate the main BELF window.
        }
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase) &&
        left.Port == right.Port;
}
