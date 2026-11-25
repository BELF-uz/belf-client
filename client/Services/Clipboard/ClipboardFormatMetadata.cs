using System.Runtime.InteropServices;

namespace BelfProctor.Services.Clipboard;

/// <summary>Classifies advertised Windows clipboard formats without opening or reading clipboard data.</summary>
public static class ClipboardFormatMetadata
{
    private const uint CfBitmap = 2;
    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint CfHdrop = 15;
    private const uint CfDibV5 = 17;

    public static string Classify(ReadOnlySpan<uint> formats)
    {
        if (formats.Contains(CfHdrop)) return "Files";
        if (formats.Contains(CfBitmap) || formats.Contains(CfDib) || formats.Contains(CfDibV5)) return "Image";
        if (formats.Contains(CfUnicodeText)) return "Text";
        return "Other";
    }

    public static string? ReadCurrentFormat()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (IsClipboardFormatAvailable(CfHdrop)) return "Files";
        if (IsClipboardFormatAvailable(CfBitmap) || IsClipboardFormatAvailable(CfDib) ||
            IsClipboardFormatAvailable(CfDibV5)) return "Image";
        if (IsClipboardFormatAvailable(CfUnicodeText)) return "Text";
        return "Other";
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);
}
