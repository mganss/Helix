using System.Buffers.Binary;
using System.Text;
using Helix;
using Helix.Interop;

// Clipboard data formats, without the clipboard: the HTML Format header, and PNG to and from the bitmaps other apps put.
internal static class ClipboardChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var fragment = "<b>Größe</b> ✓ <i>&amp;</i>";
        var clip = ClipboardNative.HtmlClip(fragment);
        var text = Encoding.UTF8.GetString(clip);
        int Offset(string name) => int.Parse(text.Substring(text.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1, 10));
        var bytes = clip.AsSpan();
        check(text.StartsWith("Version:0.9\r\n", StringComparison.Ordinal) && clip[^1] == 0
            && Encoding.UTF8.GetString(bytes[Offset("StartFragment")..Offset("EndFragment")]) == fragment
            && Encoding.UTF8.GetString(bytes[Offset("StartHTML")..Offset("EndHTML")]) == "<html><body>\r\n<!--StartFragment-->" + fragment + "<!--EndFragment-->\r\n</body></html>"
            && Offset("EndHTML") == clip.Length - 1,
            "HTML Format offsets count UTF-8 bytes and frame the fragment and the document.");
        check(ClipboardNative.HtmlFragment(clip) == fragment, "The fragment reads back, including non-ASCII text.");
        var browser = "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000192\r\nStartFragment:0000000141\r\nEndFragment:0000000156\r\n<html>\r\n<body>\r\n<!--StartFragment--><p>copied</p>\r\n<!--EndFragment-->\r\n</body>\r\n</html>"u8.ToArray();
        check(ClipboardNative.HtmlFragment(browser) == "<p>copied</p>\r\n", "A browser's HTML Format reads as its fragment.");
        check(ClipboardNative.HtmlFragment("Version:0.9\r\nStartHTML:-1\r\n<p>x</p>"u8) is null, "HTML without fragment offsets reads as null.");

        // 3 × 2 pixels as 0xAARRGGBB, top row first: the PNG goes to a bottom-up 32-bit DIB with the same straight alpha.
        uint[] pixels = [0xFFFF0000, 0x8000FF00, 0x000000FF, 0xFF102030, 0x40FFFFFF, 0xFF000000];
        var png = ToastNative.Png(3, 2, pixels);
        var dib = ClipboardNative.PngToDib(png);
        check(dib.Length == 40 + 24 && BinaryPrimitives.ReadInt32LittleEndian(dib) == 40 && BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)) == 2 && BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14)) == 32
            && BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16)) == 0,
            "A PNG becomes a 32-bit BI_RGB DIB with a BITMAPINFOHEADER.");
        check(Pixels(dib, 40, 3, 2).SequenceEqual(pixels), "DIB rows run bottom-up and keep the PNG's colors and alpha.");
        check(Throws(() => ClipboardNative.PngToDib([137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3])) && Throws(() => Clipboard.SetImage("GIF89a"u8.ToArray()))
            && Throws(() => Clipboard.SetFiles()), "Unreadable or non-PNG images and an empty file list throw before the clipboard is touched.");

        // Bitmaps from other apps become PNG: read back through PngToDib, which was checked above.
        uint[] opaque = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFF102030, 0xFFFFFFFF, 0xFF000000];
        check(FromDib(Dib(40, 32, 0, [], Bgra(opaque, alpha: false))) is { } rgb && rgb.SequenceEqual(opaque),
            "A 32-bit BI_RGB DIB converts to PNG, opaque, since its fourth byte is not alpha.");
        check(FromDib(Dib(40, 24, 0, [], Bgr(opaque))) is { } bgr && bgr.SequenceEqual(opaque), "A 24-bit DIB with padded rows converts to PNG.");
        check(FromDib(Dib(40, 32, 3, Masks(alpha: false), Bgra(opaque, alpha: false))) is { } fields && fields.SequenceEqual(opaque),
            "A BI_BITFIELDS DIB's color masks are skipped to find the pixels.");
        check(FromDib(Dib(124, 32, 3, [], Bgra(pixels, alpha: true))) is { } v5 && v5.SequenceEqual(pixels), "A DIBV5 with an alpha mask keeps its alpha.");
        uint[] palette = [0xFF336699, 0xFFFFCC00];
        check(FromDib(Dib(40, 8, 0, [.. palette.SelectMany(p => BitConverter.GetBytes(p & 0x00FFFFFF))], [0, 1, 0, 0, 1, 1, 0, 0], colors: 2)) is { } indexed
            && indexed.SequenceEqual([palette[1], palette[1], palette[0], palette[0], palette[1], palette[0]]), "An 8-bit DIB's color table is skipped to find the pixels.");
        check(ClipboardNative.DibToPng([1, 2, 3]) is null && ClipboardNative.DibToPng(Dib(40, 32, 0, [], [1, 2])) is null, "A truncated DIB reads as no image.");
    }

    private static uint[]? FromDib(byte[] dib) => ClipboardNative.DibToPng(dib) is { } png && png.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71])
        ? Pixels(ClipboardNative.PngToDib(png), 40, 3, 2) : null;
    private static uint[] Pixels(byte[] dib, int offset, int width, int height)
    {
        var result = new uint[width * height];
        for (var row = 0; row < height; row++)
            for (var column = 0; column < width; column++)
                result[row * width + column] = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(offset + ((height - 1 - row) * width + column) * 4));
        return result;
    }
    // A 3 × 2 bottom-up DIB with the given header size, bit depth and compression; extra is what follows the header.
    private static byte[] Dib(int headerSize, int bits, int compression, byte[] extra, byte[] rows, int colors = 0)
    {
        var header = new byte[headerSize];
        BinaryPrimitives.WriteInt32LittleEndian(header, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 3);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), 2);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(14), (short)bits);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), compression);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), rows.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(32), colors);
        if (headerSize == 124)
        {
            Masks(alpha: true).CopyTo(header, 40);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(56), 0x73524742); // LCS_sRGB
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(108), 4);        // LCS_GM_IMAGES
        }
        return [.. header, .. extra, .. rows];
    }
    private static byte[] Masks(bool alpha)
    {
        var masks = new byte[alpha ? 16 : 12];
        BinaryPrimitives.WriteUInt32LittleEndian(masks, 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(masks.AsSpan(4), 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(masks.AsSpan(8), 0x000000FF);
        if (alpha) BinaryPrimitives.WriteUInt32LittleEndian(masks.AsSpan(12), 0xFF000000);
        return masks;
    }
    // Rows bottom-up, as 32-bit BGRA (the fourth byte zero unless it is alpha) or 24-bit BGR padded to four bytes.
    private static byte[] Bgra(uint[] pixels, bool alpha)
    {
        var rows = new byte[24];
        for (var row = 0; row < 2; row++)
            for (var column = 0; column < 3; column++)
                BinaryPrimitives.WriteUInt32LittleEndian(rows.AsSpan(((1 - row) * 3 + column) * 4), alpha ? pixels[row * 3 + column] : pixels[row * 3 + column] & 0x00FFFFFF);
        return rows;
    }
    private static byte[] Bgr(uint[] pixels)
    {
        var rows = new byte[24];
        for (var row = 0; row < 2; row++)
            for (var column = 0; column < 3; column++)
            {
                var pixel = pixels[row * 3 + column];
                var at = (1 - row) * 12 + column * 3;
                rows[at] = (byte)pixel; rows[at + 1] = (byte)(pixel >> 8); rows[at + 2] = (byte)(pixel >> 16);
            }
        return rows;
    }
    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (ArgumentException) { return true; }
    }
}
