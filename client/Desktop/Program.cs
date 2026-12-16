using System.Drawing;
using System.Net;
using BelfProctor.Services.Platform;
using Photino.NET;

namespace BelfDesktop;

internal static class Program
{
    private const int EmbeddedBrowserUnavailableExitCode = 20;
    private const int SmokeTestFailedExitCode = 21;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--smoke-test")
            return RunSmokeTest();
        if (args.Length != 0)
        {
            Console.Error.WriteLine("BELF Desktop принимает контекст запуска только через stdin.");
            return EmbeddedBrowserUnavailableExitCode;
        }

        DesktopLaunchContext context;
        try
        {
            context = DesktopLaunchContext.Read(Console.In);
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(error.Message);
            return EmbeddedBrowserUnavailableExitCode;
        }

        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("BELF-Desktop/2.0.3");
            var ticketClient = new ClientAccessTicketClient(httpClient, context);
            ClientAccessTicket initialTicket;
            try
            {
                initialTicket = ticketClient.IssueAsync().GetAwaiter().GetResult();
            }
            catch (ClientAccessTicketException error)
            {
                return RunErrorWindow(error.Message);
            }

            var bridgeSecret = PhotinoBridgeProtocol.CreateBridgeSecret();
            var bootstrapUri = PhotinoBridgeProtocol.BuildBootstrapUri(
                context.FrontendUri,
                initialTicket,
                bridgeSecret);
            var window = CreateWindow()
                .RegisterWebMessageReceivedHandler((sender, message) =>
                {
                    if (!PhotinoBridgeProtocol.TryReadTicketRequest(
                            message,
                            bridgeSecret,
                            out var requestId)
                        || sender is not PhotinoWindow nativeWindow)
                    {
                        return;
                    }

                    _ = IssueTicketAndRespondAsync(
                        nativeWindow,
                        ticketClient,
                        requestId);
                })
                .Load(bootstrapUri.AbsoluteUri);

            window.WaitForClose();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Не удалось запустить встроенный браузер BELF: {error.Message}");
            return EmbeddedBrowserUnavailableExitCode;
        }
    }

    private static async Task IssueTicketAndRespondAsync(
        PhotinoWindow window,
        ClientAccessTicketClient ticketClient,
        string requestId)
    {
        string response;
        try
        {
            var ticket = await ticketClient.IssueAsync();
            response = PhotinoBridgeProtocol.CreateTicketResponse(requestId, ticket);
        }
        catch (ClientAccessTicketException)
        {
            response = PhotinoBridgeProtocol.CreateTicketErrorResponse(requestId);
        }

        try
        {
            window.Invoke(() => window.SendWebMessage(response));
        }
        catch
        {
            // Closing the native window while a renewal is in flight is normal.
        }
    }

    private static PhotinoWindow CreateWindow()
    {
        var window = new PhotinoWindow()
            .SetTitle("BELF")
            .SetUseOsDefaultSize(false)
            .SetSize(new Size(1280, 800))
            .Center()
            .SetResizable(true)
            .SetContextMenuEnabled(false)
            .SetDevToolsEnabled(false)
            .SetGrantBrowserPermissions(false)
            .SetMediaAutoplayEnabled(false)
            .SetMediaStreamEnabled(false)
            .SetFileSystemAccessEnabled(false)
            .SetJavascriptClipboardAccessEnabled(false)
            .SetNotificationsEnabled(false)
            .SetIgnoreCertificateErrorsEnabled(false)
            .SetWebSecurityEnabled(true);

        var iconPath = ResolveIconPath();
        if (iconPath is not null)
            window.SetIconFile(iconPath);
        return window;
    }

    private static int RunErrorWindow(string message)
    {
        try
        {
            var safeMessage = WebUtility.HtmlEncode(message);
            var html = $$"""
                <!doctype html>
                <html lang="ru">
                <meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
                <title>BELF — ошибка входа</title>
                <style>
                  :root { color-scheme: light dark; font-family: system-ui, sans-serif; }
                  body { display:grid; min-height:100vh; margin:0; place-items:center; background:#f3f4f6; color:#212121; }
                  main { width:min(560px, calc(100% - 48px)); padding:32px; border-radius:20px; background:white; box-shadow:0 18px 50px #0002; }
                  h1 { margin:0 0 12px; font-size:24px; }
                  p { margin:0; line-height:1.55; }
                </style>
                <main><h1>Не удалось открыть BELF</h1><p>{{safeMessage}}</p></main>
                </html>
                """;
            var window = CreateWindow().LoadRawString(html);
            window.WaitForClose();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Не удалось показать окно BELF: {error.Message}");
        }
        return EmbeddedBrowserUnavailableExitCode;
    }

    private static int RunSmokeTest()
    {
        var ready = false;
        try
        {
            var window = CreateWindow()
                .RegisterWebMessageReceivedHandler((sender, message) =>
                {
                    if (message != "belf-desktop-smoke-ready" || sender is not PhotinoWindow nativeWindow)
                        return;
                    ready = true;
                    nativeWindow.Close();
                })
                .LoadRawString("""
                    <!doctype html><meta charset="utf-8"><title>BELF smoke</title>
                    <script>window.external.sendMessage('belf-desktop-smoke-ready')</script>
                    """);
            _ = CloseAfterTimeoutAsync(window, TimeSpan.FromSeconds(15));
            window.WaitForClose();
            return ready ? 0 : SmokeTestFailedExitCode;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"BELF Desktop smoke test failed: {error.Message}");
            return SmokeTestFailedExitCode;
        }
    }

    private static async Task CloseAfterTimeoutAsync(PhotinoWindow window, TimeSpan timeout)
    {
        await Task.Delay(timeout);
        try
        {
            window.Invoke(window.Close);
        }
        catch
        {
            // The successful smoke path already closed the window.
        }
    }

    private static string? ResolveIconPath()
    {
        var baseDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var candidates = OperatingSystem.IsWindows()
            ? new[] { Path.Combine(baseDirectory, "BelfProgramIcon.ico") }
            : OperatingSystem.IsMacOS()
                ? new[]
                {
                    Path.GetFullPath(Path.Combine(baseDirectory, "..", "Resources", "BelfProgramIcon.icns")),
                    Path.Combine(baseDirectory, "BelfProgramIcon.svg"),
                }
                : new[] { Path.Combine(baseDirectory, "BelfProgramIcon.svg") };
        return candidates.FirstOrDefault(File.Exists);
    }
}
