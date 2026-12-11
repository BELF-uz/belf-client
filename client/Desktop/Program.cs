using System.Drawing;
using Photino.NET;

namespace BelfDesktop;

internal static class Program
{
    private const int EmbeddedBrowserUnavailableExitCode = 20;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1 || !TryReadFrontendUri(args[0], out var frontendUri))
        {
            Console.Error.WriteLine("Некорректный адрес WebUI BELF.");
            return EmbeddedBrowserUnavailableExitCode;
        }

        try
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
                .SetWebSecurityEnabled(true)
                .Load(frontendUri.AbsoluteUri);

            window.WaitForClose();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Не удалось запустить встроенный браузер BELF: {error.Message}");
            return EmbeddedBrowserUnavailableExitCode;
        }
    }

    internal static bool TryReadFrontendUri(string? value, out Uri frontendUri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            parsed.Scheme is "http" or "https")
        {
            frontendUri = parsed;
            return true;
        }

        frontendUri = null!;
        return false;
    }
}
