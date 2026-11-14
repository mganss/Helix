using Helix.Interop;

namespace Helix;

/// <summary>The Windows clipboard. Each Set method replaces everything on it; Get methods return null when that kind of content is not there.</summary>
public static class Clipboard
{
    /// <summary>Plain text.</summary>
    public static string? GetText() => ClipboardNative.GetText();
    /// <summary>Puts plain text.</summary>
    public static void SetText(string text) => ClipboardNative.SetText(text);
    /// <summary>Full paths of files and folders copied in Explorer.</summary>
    public static string[]? GetFiles() => ClipboardNative.GetFiles();
    /// <summary>Puts files and folders as Explorer's Copy does, so Paste in Explorer copies them. Relative paths are made full.</summary>
    public static void SetFiles(params IEnumerable<string> paths) => ClipboardNative.SetFiles(paths);
    /// <summary>The image as PNG bytes. Bitmaps copied by other apps are converted to PNG.</summary>
    public static byte[]? GetImage() => ClipboardNative.GetImage();
    /// <summary>Puts a PNG image, also as a bitmap for apps that do not read PNG. Throws <see cref="ArgumentException"/> for other data.</summary>
    public static void SetImage(byte[] png) => ClipboardNative.SetImage(png);
    /// <summary>The copied HTML fragment, as browsers and Word put it, without the surrounding document.</summary>
    public static string? GetHtml() => ClipboardNative.GetHtml();
    /// <summary>Puts an HTML fragment for apps that paste formatting, and <paramref name="text"/> for apps that paste plain text.</summary>
    public static void SetHtml(string html, string text) => ClipboardNative.SetHtml(html, text);
}
