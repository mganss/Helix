using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>The general pasteboard. NSPasteboard may be used from any thread.</summary>
internal static class MacClipboard
{
    private const string Text = "public.utf8-plain-text", Html = "public.html", Png = "public.png", Tiff = "public.tiff";
    private static T With<T>(Func<nint, T> body)
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try { return body(Send(Class("NSPasteboard"), "generalPasteboard")); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal static string? GetText() => With(board => String(Send(board, "stringForType:", Str(Text))));
    internal static void SetText(string text) => With(board => { Send(board, "clearContents"); return Send(board, "setString:forType:", Str(text), Str(Text)); });
    internal static string[]? GetFiles() => With(board =>
    {
        var options = Dictionary([Str("NSPasteboardURLReadingFileURLsOnlyKey")], [Number(true)]);
        var urls = Send(board, "readObjectsForClasses:options:", Array([Class("NSURL")]), options);
        var paths = new List<string>();
        for (var i = 0; i < Count(urls); i++) if (UrlPath(Item(urls, i)) is { } path) paths.Add(path);
        return paths.Count == 0 ? null : paths.ToArray();
    });
    // As Finder's Copy: file URLs, which Paste in Finder copies.
    internal static void SetFiles(IEnumerable<string> paths) => With(board =>
    {
        var urls = new List<nint>();
        foreach (var path in paths) urls.Add(FileUrl(Path.GetFullPath(path)));
        Send(board, "clearContents");
        return Send(board, "writeObjects:", Array(urls.ToArray()));
    });
    internal static byte[]? GetImage() => With(board =>
    {
        if (Send(board, "dataForType:", Str(Png)) is not 0 and var png) return Bytes(png);
        // Other apps often put TIFF only; it is converted, as bitmaps are on Windows.
        if (Send(board, "dataForType:", Str(Tiff)) is not 0 and var tiff && Send(Class("NSBitmapImageRep"), "imageRepWithData:", tiff) is not 0 and var image
            && Send(image, "representationUsingType:properties:", 4, Send(Class("NSDictionary"), "dictionary")) is not 0 and var converted) // NSBitmapImageFileTypePNG
            return Bytes(converted);
        return null;
    });
    internal static void SetImage(byte[] png)
    {
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(signature)) throw new ArgumentException("The image is not PNG data.", nameof(png));
        With(board =>
        {
            var data = Data(png);
            var image = Send(Class("NSBitmapImageRep"), "imageRepWithData:", data);
            if (image == 0) throw new ArgumentException("The PNG data could not be read.", nameof(png));
            Send(board, "clearContents");
            Send(board, "setData:forType:", data, Str(Png));
            // Also TIFF, for apps that do not read PNG.
            return Send(board, "setData:forType:", Send(image, "TIFFRepresentation"), Str(Tiff));
        });
    }
    internal static string? GetHtml() => With(board => String(Send(board, "stringForType:", Str(Html))));
    internal static void SetHtml(string html, string text) => With(board =>
    {
        Send(board, "clearContents");
        Send(board, "setString:forType:", Str(html), Str(Html));
        return Send(board, "setString:forType:", Str(text), Str(Text));
    });
}
