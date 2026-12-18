using System.Buffers.Binary;
using System.Text;
using static Helix.Interop.Win32;

namespace Helix.Interop;

// Clipboard formats. Conversions run before the clipboard is opened, so it is held only while memory is copied.
internal static unsafe class ClipboardNative
{
    private const uint UnicodeText = 13, Dib = 8, DibV5 = 17, Drop = 15;
    private delegate T? Reader<T>(nint memory, ReadOnlySpan<byte> data);

    internal static string? GetText() => Read(UnicodeText, static (_, data) => UntilNull(new string(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, char>(data))));
    internal static void SetText(string text) => Write((UnicodeText, Utf16(text)));

    internal static string[]? GetFiles() => Read(Drop, static (memory, _) =>
    {
        var files = new string[DragQueryFile(memory, uint.MaxValue, null, 0)];
        for (var i = 0u; i < files.Length; i++)
        {
            var buffer = new char[DragQueryFile(memory, i, null, 0) + 1];
            fixed (char* file = buffer) files[i] = new string(file, 0, (int)DragQueryFile(memory, i, file, (uint)buffer.Length));
        }
        return files;
    });
    internal static void SetFiles(IEnumerable<string> paths)
    {
        var list = DesktopWindow.FullPaths(paths);
        if (list.Length == 0) throw new ArgumentException("Pass at least one path.", nameof(paths));
        // DROPFILES: the offset of the list (20), a point and a non-client flag (unused), and fWide; then the paths, each
        // ending in a null, and a final null.
        var names = Utf16(string.Join('\0', list) + '\0');
        var data = new byte[20 + names.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, 20);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), 1);
        names.CopyTo(data, 20);
        Write((Drop, data));
    }

    internal static byte[]? GetImage()
    {
        if (Read(RegisterClipboardFormat("PNG"), static (_, data) => data.ToArray()) is { } png) return png;
        // Windows makes CF_DIBV5 from CF_DIB or CF_BITMAP when only those are there.
        return Read(DibV5, static (_, data) => data.ToArray()) is { } dib ? DibToPng(dib) : null;
    }
    internal static void SetImage(byte[] png)
    {
        if (!png.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10])) throw new ArgumentException("This is not a PNG image.", nameof(png));
        Write((RegisterClipboardFormat("PNG"), png), (Dib, PngToDib(png)));
    }

    internal static string? GetHtml() => Read(RegisterClipboardFormat("HTML Format"), static (_, data) => HtmlFragment(data));
    internal static void SetHtml(string html, string text) =>
        Write((RegisterClipboardFormat("HTML Format"), HtmlClip(html)), (UnicodeText, Utf16(text)));

    /// <summary>The "HTML Format" clipboard data: a header with byte offsets into the UTF-8 text that follows it.</summary>
    internal static byte[] HtmlClip(string fragment)
    {
        const string before = "<html><body>\r\n<!--StartFragment-->", after = "<!--EndFragment-->\r\n</body></html>";
        static string Header(int startHtml, int endHtml, int startFragment, int endFragment) =>
            $"Version:0.9\r\nStartHTML:{startHtml:D10}\r\nEndHTML:{endHtml:D10}\r\nStartFragment:{startFragment:D10}\r\nEndFragment:{endFragment:D10}\r\n";
        var start = Header(0, 0, 0, 0).Length;
        var fragmentStart = start + Encoding.UTF8.GetByteCount(before);
        var fragmentEnd = fragmentStart + Encoding.UTF8.GetByteCount(fragment);
        var end = fragmentEnd + Encoding.UTF8.GetByteCount(after);
        return Encoding.UTF8.GetBytes(Header(start, end, fragmentStart, fragmentEnd) + before + fragment + after + '\0');
    }
    internal static string? HtmlFragment(ReadOnlySpan<byte> data)
    {
        var length = data.IndexOf((byte)0);
        if (length >= 0) data = data[..length];
        var start = Offset(data, "StartFragment:"u8);
        var end = Offset(data, "EndFragment:"u8);
        return start < 0 || end < start || end > data.Length ? null : Encoding.UTF8.GetString(data[start..end]);

        static int Offset(ReadOnlySpan<byte> data, ReadOnlySpan<byte> name)
        {
            var at = data.IndexOf(name);
            if (at < 0) return -1;
            var digits = data[(at + name.Length)..];
            var value = 0;
            var count = 0;
            for (; count < digits.Length && count < 10 && digits[count] is >= (byte)'0' and <= (byte)'9'; count++) value = value * 10 + digits[count] - '0';
            return count == 0 ? -1 : value;
        }
    }

    /// <summary>A bottom-up 32-bit CF_DIB of a PNG, for apps that do not read the PNG format.</summary>
    internal static byte[] PngToDib(byte[] png)
    {
        using var apartment = Apartment.Enter();
        nint factory = Factory(), converter = 0;
        try
        {
            uint width, height;
            int stride, size;
            byte[] pixels;
            try
            {
                converter = Bgra(factory, png);
                Com.Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Com.Method(converter, WindowsAbi.WICFormatConverter.GetSize))(converter, &width, &height));
                stride = checked((int)width * 4);
                size = checked(stride * (int)height);
                pixels = new byte[size];
                fixed (byte* target = pixels)
                    Com.Check(((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, byte*, int>)Com.Method(converter, WindowsAbi.WICFormatConverter.CopyPixels))(converter, null, (uint)stride, (uint)size, target));
            }
            catch (ComCallException) { throw new ArgumentException("The PNG image could not be read.", nameof(png)); }
            // BITMAPINFOHEADER: size, width, height (positive: bottom row first), planes, bits per pixel, BI_RGB, image size.
            var dib = new byte[40 + size];
            BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), (int)width);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), (int)height);
            BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
            BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), 32);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), size);
            for (var row = 0; row < height; row++) pixels.AsSpan(row * stride, stride).CopyTo(dib.AsSpan(40 + ((int)height - 1 - row) * stride));
            return dib;
        }
        finally { Com.Release(ref converter); Com.Release(ref factory); }
    }
    /// <summary>A PNG of a CF_DIB or CF_DIBV5, read by WIC as a .bmp file. Null when the bitmap cannot be read.</summary>
    internal static byte[]? DibToPng(byte[] dib)
    {
        if (dib.Length < 40) return null;
        // BITMAPFILEHEADER in front: "BM", the file size, and the offset of the pixels after the header, the three color
        // masks that follow a BITMAPINFOHEADER with BI_BITFIELDS (four with BI_ALPHABITFIELDS), and the color table.
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16));
        var used = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32));
        var masks = headerSize != 40 ? 0 : compression == 3 ? 12 : compression == 6 ? 16 : 0;
        var colors = used is > 0 and <= 256 ? used : bits <= 8 ? 1 << bits : 0;
        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B'; file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), 14 + headerSize + masks + colors * 4);
        dib.CopyTo(file, 14);

        using var apartment = Apartment.Enter();
        nint factory = Factory(), converter = 0, stream = 0, encoder = 0, frame = 0;
        try
        {
            converter = Bgra(factory, file);
            uint width, height;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Com.Method(converter, WindowsAbi.WICFormatConverter.GetSize))(converter, &width, &height));
            stream = SHCreateMemStream(null, 0);
            if (stream == 0) throw new OutOfMemoryException();
            var png = WindowsAbi.Guids.ContainerFormatPng;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Com.Method(factory, WindowsAbi.WICImagingFactory.CreateEncoder))(factory, &png, null, &encoder));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, int, int>)Com.Method(encoder, WindowsAbi.WICBitmapEncoder.Initialize))(encoder, stream, 2)); // WICBitmapEncoderNoCache
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint*, nint*, int>)Com.Method(encoder, WindowsAbi.WICBitmapEncoder.CreateNewFrame))(encoder, &frame, null));
            Com.Check(Com.SetPointer(frame, WindowsAbi.WICBitmapFrameEncode.Initialize, 0));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Com.Method(frame, WindowsAbi.WICBitmapFrameEncode.SetSize))(frame, width, height));
            var format = WindowsAbi.Guids.PixelFormat32bppBGRA;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Com.Method(frame, WindowsAbi.WICBitmapFrameEncode.SetPixelFormat))(frame, &format));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, int>)Com.Method(frame, WindowsAbi.WICBitmapFrameEncode.WriteSource))(frame, converter, null));
            Com.Check(Com.Call(frame, WindowsAbi.WICBitmapFrameEncode.Commit));
            Com.Check(Com.Call(encoder, WindowsAbi.WICBitmapEncoder.Commit));

            ulong length;
            var seek = (delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)Com.Method(stream, WindowsAbi.Stream.Seek);
            Com.Check(seek(stream, 0, 2, &length)); // STREAM_SEEK_END
            Com.Check(seek(stream, 0, 0, null));    // STREAM_SEEK_SET
            var result = new byte[checked((int)length)];
            uint read;
            fixed (byte* target = result)
                Com.Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)Com.Method(stream, WindowsAbi.Stream.Read))(stream, target, (uint)result.Length, &read));
            return read == result.Length ? result : null;
        }
        catch (ComCallException) { return null; }
        finally { Com.Release(ref frame); Com.Release(ref encoder); Com.Release(ref stream); Com.Release(ref converter); Com.Release(ref factory); }
    }

    private static nint Factory()
    {
        Com.Check(CoCreateInstance(WindowsAbi.Guids.ImagingFactory, 0, 1, WindowsAbi.WICImagingFactory.Iid, out var factory)); // CLSCTX_INPROC_SERVER
        return factory;
    }
    // The first frame of an encoded image as 32-bit BGRA with straight alpha; the converter holds the frame.
    private static nint Bgra(nint factory, ReadOnlySpan<byte> image)
    {
        nint stream = 0, decoder = 0, frame = 0, converter = 0;
        try
        {
            fixed (byte* data = image) stream = SHCreateMemStream(data, (uint)image.Length);
            if (stream == 0) throw new OutOfMemoryException();
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint*, int>)Com.Method(factory, WindowsAbi.WICImagingFactory.CreateDecoderFromStream))(factory, stream, null, 0, &decoder));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Com.Method(decoder, WindowsAbi.WICBitmapDecoder.GetFrame))(decoder, 0, &frame));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Com.Method(factory, WindowsAbi.WICImagingFactory.CreateFormatConverter))(factory, &converter));
            var format = WindowsAbi.Guids.PixelFormat32bppBGRA;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)Com.Method(converter, WindowsAbi.WICFormatConverter.Initialize))(converter, frame, &format, 0, 0, 0, 0));
            var result = converter;
            converter = 0;
            return result;
        }
        finally { Com.Release(ref converter); Com.Release(ref frame); Com.Release(ref decoder); Com.Release(ref stream); }
    }

    private static byte[] Utf16(string text) => Encoding.Unicode.GetBytes(text + '\0');
    private static string UntilNull(string text) => text.IndexOf('\0') is var end and >= 0 ? text[..end] : text;

    private static T? Read<T>(uint format, Reader<T> read) where T : class
    {
        if (!Open()) return null;
        try
        {
            var memory = GetClipboardData(format);
            if (memory == 0) return null;
            var data = (byte*)GlobalLock(memory);
            if (data == null) return null;
            try { return read(memory, new ReadOnlySpan<byte>(data, checked((int)GlobalSize(memory)))); } finally { GlobalUnlock(memory); }
        }
        finally { CloseClipboard(); }
    }
    // Replaces the clipboard's contents with all the formats at once.
    private static void Write(params ReadOnlySpan<(uint Format, byte[] Data)> formats)
    {
        if (!Open()) throw new InvalidOperationException("The clipboard is in use by another application.");
        try
        {
            EmptyClipboard();
            foreach (var (format, data) in formats)
            {
                var memory = GlobalAlloc(2, (nuint)data.Length); // GMEM_MOVEABLE
                if (memory == 0) throw new OutOfMemoryException();
                data.CopyTo(new Span<byte>(GlobalLock(memory), data.Length));
                GlobalUnlock(memory);
                if (SetClipboardData(format, memory) == 0) { GlobalFree(memory); throw new InvalidOperationException("Could not set the clipboard."); }
            }
        }
        finally { CloseClipboard(); }
    }
    // Clipboard viewers, such as Windows' clipboard history, hold it briefly after each change.
    private static bool Open()
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (OpenClipboard(0) != 0) return true;
            Thread.Sleep(20);
        }
        return false;
    }
}
