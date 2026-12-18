using Helix.Interop;

namespace Helix;

/// <summary>The desktop clipboard. Each Set method replaces everything on it; Get methods return null when that kind of content
/// is not there. On macOS it is the general pasteboard. On Linux it is GTK's, which needs a display: calls from other threads run on the window's UI thread.</summary>
public static class Clipboard
{
    /// <summary>Plain text.</summary>
    public static string? GetText() => OperatingSystem.IsLinux() ? Interop.Linux.LinuxClipboard.GetText() : OperatingSystem.IsMacOS() ? Interop.Mac.MacClipboard.GetText() : ClipboardNative.GetText();
    /// <summary>Puts plain text.</summary>
    public static void SetText(string text)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxClipboard.SetText(text); else if (OperatingSystem.IsMacOS()) Interop.Mac.MacClipboard.SetText(text); else ClipboardNative.SetText(text);
    }
    /// <summary>Full paths of files and folders copied in Explorer or the file manager.</summary>
    public static string[]? GetFiles() => OperatingSystem.IsLinux() ? Interop.Linux.LinuxClipboard.GetFiles() : OperatingSystem.IsMacOS() ? Interop.Mac.MacClipboard.GetFiles() : ClipboardNative.GetFiles();
    /// <summary>Puts files and folders as Explorer's Copy does, so Paste in Explorer copies them. Relative paths are made full.</summary>
    public static void SetFiles(params IEnumerable<string> paths)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxClipboard.SetFiles(paths); else if (OperatingSystem.IsMacOS()) Interop.Mac.MacClipboard.SetFiles(paths); else ClipboardNative.SetFiles(paths);
    }
    /// <summary>The image as PNG bytes. Bitmaps copied by other apps are converted to PNG.</summary>
    public static byte[]? GetImage() => OperatingSystem.IsLinux() ? Interop.Linux.LinuxClipboard.GetImage() : OperatingSystem.IsMacOS() ? Interop.Mac.MacClipboard.GetImage() : ClipboardNative.GetImage();
    /// <summary>Puts a PNG image, also as a bitmap for apps that do not read PNG. Throws <see cref="ArgumentException"/> for other data.</summary>
    public static void SetImage(byte[] png)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxClipboard.SetImage(png); else if (OperatingSystem.IsMacOS()) Interop.Mac.MacClipboard.SetImage(png); else ClipboardNative.SetImage(png);
    }
    /// <summary>The copied HTML fragment, as browsers and Word put it, without the surrounding document.</summary>
    public static string? GetHtml() => OperatingSystem.IsLinux() ? Interop.Linux.LinuxClipboard.GetHtml() : OperatingSystem.IsMacOS() ? Interop.Mac.MacClipboard.GetHtml() : ClipboardNative.GetHtml();
    /// <summary>Puts an HTML fragment for apps that paste formatting, and <paramref name="text"/> for apps that paste plain text.</summary>
    public static void SetHtml(string html, string text)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxClipboard.SetHtml(html, text); else if (OperatingSystem.IsMacOS()) Interop.Mac.MacClipboard.SetHtml(html, text); else ClipboardNative.SetHtml(html, text);
    }
}
