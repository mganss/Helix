using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>The desktop clipboard through GdkClipboard: text, file lists, PNG images and HTML. GDK reads asynchronously, so
/// each read runs the GTK thread's loop until it completes; calls from other threads run there and wait.</summary>
internal static unsafe class LinuxClipboard
{
    private static nint Board => gdk_display_get_clipboard(gdk_display_get_default());

    private sealed class Read
    {
        internal bool Done;
        internal nint Result;
    }
    private static Read Start(out nint data)
    {
        var read = new Read();
        data = GCHandle.ToIntPtr(GCHandle.Alloc(read));
        return read;
    }
    private static Read Finish(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var read = (Read)handle.Target!;
        handle.Free();
        read.Done = true;
        return read;
    }

    internal static string? GetText() => OnGtk(() =>
    {
        var read = Start(out var data);
        gdk_clipboard_read_text_async(Board, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&TextRead, data);
        RunUntil(() => read.Done);
        return read.Result == 0 ? null : Take(read.Result);
    });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TextRead(nint board, nint result, nint data)
    {
        nint error = 0;
        var text = gdk_clipboard_read_text_finish(board, result, &error);
        if (error != 0) TakeError(error);
        Finish(data).Result = text;
    }
    internal static void SetText(string text) => OnGtk(() => { gdk_clipboard_set_text(Board, text); return 0; });

    // Files travel as text/uri-list, which every file manager reads and writes, and as GNOME's copied-files list, which
    // Nautilus pastes as a copy.
    internal static string[]? GetFiles()
    {
        var text = ReadBytes("text/uri-list") is { } list ? Encoding.UTF8.GetString(list) : null;
        if (text is null) return null;
        var paths = new List<string>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith('#')) continue;
            var path = OnGtk(() =>
            {
                nint error = 0;
                var native = g_filename_from_uri(line, 0, &error);
                if (native == 0) { TakeError(error); return null; }
                return Take(native);
            });
            if (path is not null) paths.Add(path);
        }
        return paths.Count == 0 ? null : [.. paths];
    }
    internal static void SetFiles(IEnumerable<string> paths)
    {
        var uris = new List<string>(); // Not LINQ Select, which brings the runtime type loader into the app.
        foreach (var path in paths)
            uris.Add(OnGtk(() =>
            {
                nint error = 0;
                var uri = g_filename_to_uri(Path.GetFullPath(path), null, &error);
                if (uri == 0) throw new ArgumentException($"{path} is not a valid path: {TakeError(error)}", nameof(paths));
                return Take(uri);
            }));
        SetBytes(("text/uri-list", Encoding.UTF8.GetBytes(string.Join("\r\n", uris) + "\r\n")),
            ("x-special/gnome-copied-files", Encoding.UTF8.GetBytes("copy\n" + string.Join("\n", uris))));
    }

    internal static byte[]? GetImage() => OnGtk<byte[]?>(() =>
    {
        var read = Start(out var data);
        gdk_clipboard_read_texture_async(Board, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&TextureRead, data);
        RunUntil(() => read.Done);
        if (read.Result == 0) return null;
        var bytes = gdk_texture_save_to_png_bytes(read.Result);
        g_object_unref(read.Result);
        try { return Bytes(bytes); } finally { g_bytes_unref(bytes); }
    });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TextureRead(nint board, nint result, nint data)
    {
        nint error = 0;
        var texture = gdk_clipboard_read_texture_finish(board, result, &error);
        if (error != 0) TakeError(error);
        Finish(data).Result = texture;
    }
    internal static void SetImage(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
            throw new ArgumentException("The image must be PNG data.", nameof(png));
        OnGtk(() =>
        {
            nint bytes;
            fixed (byte* data = png) bytes = g_bytes_new((nint)data, (nuint)png.Length);
            nint error = 0;
            var texture = gdk_texture_new_from_bytes(bytes, &error);
            g_bytes_unref(bytes);
            if (texture == 0) throw new ArgumentException("The image could not be read: " + TakeError(error), nameof(png));
            gdk_clipboard_set_texture(Board, texture);
            g_object_unref(texture);
            return 0;
        });
    }

    internal static string? GetHtml() => ReadBytes("text/html") is { } html ? Encoding.UTF8.GetString(html) : null;
    /// <summary>The clipboard's content in one format, or null when it has none.</summary>
    private static byte[]? ReadBytes(string format) => OnGtk(() =>
    {
        var read = Start(out var data);
        var mime = Marshal.StringToCoTaskMemUTF8(format);
        var types = stackalloc nint[2] { mime, 0 };
        gdk_clipboard_read_async(Board, (nint)types, 0, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&StreamRead, data);
        RunUntil(() => read.Done);
        Marshal.FreeCoTaskMem(mime);
        if (read.Result == 0) return null;
        // The stream may be fed by this process's own loop, so it is copied asynchronously too.
        var output = g_memory_output_stream_new_resizable();
        var copy = Start(out var copyData);
        g_output_stream_splice_async(output, read.Result, 3, 0, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Spliced, copyData); // CLOSE_SOURCE | CLOSE_TARGET
        RunUntil(() => copy.Done);
        g_object_unref(read.Result);
        var bytes = g_memory_output_stream_steal_as_bytes(output);
        g_object_unref(output);
        try { return Bytes(bytes); } finally { g_bytes_unref(bytes); }
    });
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void StreamRead(nint board, nint result, nint data)
    {
        nint error = 0;
        var stream = gdk_clipboard_read_finish(board, result, 0, &error);
        if (error != 0) TakeError(error);
        Finish(data).Result = stream;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Spliced(nint output, nint result, nint data)
    {
        nint error = 0;
        g_output_stream_splice_finish(output, result, &error);
        if (error != 0) TakeError(error);
        Finish(data);
    }
    internal static void SetHtml(string html, string text) =>
        SetBytes(("text/html", Encoding.UTF8.GetBytes(html)), ("text/plain;charset=utf-8", Encoding.UTF8.GetBytes(text)));
    /// <summary>Replaces the clipboard's content with these formats.</summary>
    private static void SetBytes(params (string Format, byte[] Data)[] formats) => OnGtk(() =>
    {
        var providers = new nint[formats.Length];
        for (var i = 0; i < formats.Length; i++)
        {
            nint bytes;
            fixed (byte* data = formats[i].Data) bytes = g_bytes_new((nint)data, (nuint)formats[i].Data.Length);
            providers[i] = gdk_content_provider_new_for_bytes(formats[i].Format, bytes);
            g_bytes_unref(bytes);
        }
        nint union;
        fixed (nint* array = providers) union = gdk_content_provider_new_union((nint)array, (nuint)providers.Length); // Takes the providers.
        gdk_clipboard_set_content(Board, union);
        g_object_unref(union);
        return 0;
    });

    private static byte[] Bytes(nint bytes)
    {
        nuint length;
        var data = g_bytes_get_data(bytes, (nint)(&length));
        return new ReadOnlySpan<byte>((void*)data, (int)length).ToArray();
    }
}
