using System.Drawing;
using System.Drawing.Imaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BelfProctor.Models;
using System.Runtime.InteropServices;
using System.IO;
using System.Diagnostics;
using System.Runtime.Versioning;
using BelfProctor.Services.WorkTracking;

namespace BelfProctor.Services;

public class ScreenshotService : IScreenshotService
{
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
        IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    private const uint SRCCOPY = 0x00CC0020;
    private readonly ILogger<ScreenshotService> _logger;
    private readonly ProctorSettings _settings;
    private readonly IDataTransmissionService _dataTransmissionService;

    public ScreenshotService(
        ILogger<ScreenshotService> logger,
        IOptions<ProctorSettings> settings,
        IDataTransmissionService dataTransmissionService)
    {
        _logger = logger;
        _settings = settings.Value;
        _dataTransmissionService = dataTransmissionService;
        if (OperatingSystem.IsWindows()) EnsureDpiAwareness();
    }

    public async Task CaptureScreenshotAsync()
    {
        try
        {
            var filePath = await CaptureScreenshotToFileAsync();
            
            // Отправляем скриншот на сервер
            // DataTransmissionService сам решит, удалить файл или переместить в Pending
            var foreground = ForegroundWindowSnapshot.Capture();
            await _dataTransmissionService.SendScreenshotAsync(filePath, new WorkScreenshotMetadata
            {
                CaptureReason = "scheduled",
                ProcessName = foreground?.ProcessName
            });
            
            // Очищаем старые скриншоты
            await CleanupOldScreenshotsAsync();
            
            _logger.LogDebug("Screenshot captured: {FilePath}", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to capture screenshot");
        }
    }

    public async Task<string> CaptureScreenshotToFileAsync()
    {
        var basePath = Environment.ExpandEnvironmentVariables(_settings.ScreenshotPath);
        Directory.CreateDirectory(basePath);
        var cid = string.IsNullOrWhiteSpace(_settings.ClientId) ? "client" : new string(_settings.ClientId.Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c).ToArray());
        var fileName = $"screenshot_{cid}_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
        var filePath = Path.Combine(basePath, fileName);

        if (OperatingSystem.IsWindows())
        {
            CaptureWindows(filePath);
            return filePath;
        }

        if (OperatingSystem.IsMacOS())
        {
            await RunCaptureToolAsync("/usr/sbin/screencapture", ["-x", "-t", "jpg", filePath]);
            return filePath;
        }

        if (OperatingSystem.IsLinux())
        {
            var candidates = new (string Command, string[] Arguments)[]
            {
                ("grim", ["-t", "jpeg", filePath]),
                ("gnome-screenshot", ["-f", filePath]),
                ("scrot", [filePath]),
                ("import", ["-window", "root", filePath]),
            };
            foreach (var candidate in candidates)
            {
                try
                {
                    await RunCaptureToolAsync(candidate.Command, candidate.Arguments);
                    if (File.Exists(filePath)) return filePath;
                }
                catch (System.ComponentModel.Win32Exception) { }
            }
            throw new PlatformNotSupportedException(
                "Для скриншотов в Linux установите grim, gnome-screenshot, scrot или ImageMagick import.");
        }

        throw new PlatformNotSupportedException("Захват экрана не поддерживается на этой ОС.");
    }

    [SupportedOSPlatform("windows")]
    private void CaptureWindows(string filePath)
    {
            var bounds = GetScreenBounds();
            using var bitmap = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            var hdcDest = graphics.GetHdc();
            var hdcSrc = GetDC(IntPtr.Zero); // IntPtr.Zero = весь рабочий стол (не вызывает моргания в отличие от CopyFromScreen)
            try
            {
                BitBlt(hdcDest, 0, 0, bounds.Width, bounds.Height,
                    hdcSrc, bounds.X, bounds.Y, SRCCOPY);
            }
            finally
            {
                graphics.ReleaseHdc(hdcDest);
                ReleaseDC(IntPtr.Zero, hdcSrc);
            }
            
            var encoderParameters = new EncoderParameters(1);
            encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, _settings.ScreenshotQuality);
            
            var jpegCodec = ImageCodecInfo.GetImageDecoders()
                .FirstOrDefault(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
            
            if (jpegCodec != null)
            {
                bitmap.Save(filePath, jpegCodec, encoderParameters);
            }
            else
            {
                bitmap.Save(filePath, ImageFormat.Jpeg);
            }
    }

    private static async Task RunCaptureToolAsync(string command, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Не удалось запустить {command}.");
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{command} завершился с кодом {process.ExitCode}: {error.Trim()}");
    }

    public async Task CleanupOldScreenshotsAsync()
    {
        await Task.Run(() =>
        {
            try
            {
                var cutoffDate = DateTime.Now.AddDays(-_settings.MaxScreenshotAge);
                var basePath = Environment.ExpandEnvironmentVariables(_settings.ScreenshotPath);
                if (!Directory.Exists(basePath)) return;
                
                // Очищаем только основную папку скриншотов, не трогая Pending
                var screenshotFiles = Directory.GetFiles(basePath, "screenshot_*.jpg", SearchOption.TopDirectoryOnly);

                foreach (var file in screenshotFiles)
                {
                    var fileInfo = new FileInfo(file);
                    if (fileInfo.CreationTime < cutoffDate)
                    {
                        File.Delete(file);
                        _logger.LogDebug("Deleted old screenshot: {FilePath}", file);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to cleanup old screenshots");
            }
        });
    }

    private static Rectangle GetScreenBounds() => ScreenGeometry.GetVirtualScreenBounds();

    private static bool _dpiSet = false;
    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
    private enum PROCESS_DPI_AWARENESS
    {
        PROCESS_DPI_UNAWARE = 0,
        PROCESS_SYSTEM_DPI_AWARE = 1,
        PROCESS_PER_MONITOR_DPI_AWARE = 2
    }
    [DllImport("shcore.dll")]
    private static extern int SetProcessDpiAwareness(PROCESS_DPI_AWARENESS value);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();
    private static void EnsureDpiAwareness()
    {
        if (_dpiSet) return;
        try { if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)) { _dpiSet = true; return; } } catch { }
        try { if (SetProcessDpiAwareness(PROCESS_DPI_AWARENESS.PROCESS_PER_MONITOR_DPI_AWARE) == 0) { _dpiSet = true; return; } } catch { }
        try { if (SetProcessDPIAware()) { _dpiSet = true; return; } } catch { }
    }
}
