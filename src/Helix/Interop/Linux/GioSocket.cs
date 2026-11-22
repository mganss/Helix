using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>Blocking stream sockets through GIO, which the host already loads, instead of System.Net, which would add its
/// managed networking stack to every executable. Calls block the calling thread, so listeners accept on their own thread.</summary>
internal sealed unsafe class GioSocket : IDisposable
{
    private nint connection, input, output;
    private readonly Lock writing = new();
    private GioSocket(nint connection)
    {
        this.connection = connection;
        input = g_io_stream_get_input_stream(connection);
        output = g_io_stream_get_output_stream(connection);
    }

    /// <summary>A listener on 127.0.0.1, or 0 when the port is taken.</summary>
    internal static nint ListenLoopback(int port) => Listen(g_inet_socket_address_new_from_string("127.0.0.1", (uint)port));
    /// <summary>A listener on a Unix domain socket path, or 0.</summary>
    internal static nint ListenUnix(string path) => Listen(g_unix_socket_address_new(path));
    private static nint Listen(nint address)
    {
        if (address == 0) return 0;
        var listener = g_socket_listener_new();
        nint error = 0;
        var added = g_socket_listener_add_address(listener, address, 1, 0, 0, 0, &error) != 0; // G_SOCKET_TYPE_STREAM, G_SOCKET_PROTOCOL_DEFAULT
        g_object_unref(address);
        if (added) return listener;
        TakeError(error);
        g_object_unref(listener);
        return 0;
    }
    /// <summary>Waits for the next connection; null once <paramref name="cancellable"/> is cancelled or the listener fails.</summary>
    internal static GioSocket? Accept(nint listener, nint cancellable)
    {
        nint error = 0;
        var accepted = g_socket_listener_accept(listener, 0, cancellable, &error);
        if (accepted == 0) { TakeError(error); return null; }
        return new GioSocket(accepted);
    }
    /// <summary>Stops a listener: a waiting <see cref="Accept"/> returns null, and its thread then calls <see cref="Release"/>.</summary>
    internal static void Stop(nint cancellable) => g_cancellable_cancel(cancellable);
    internal static void Release(nint listener, nint cancellable)
    {
        g_socket_listener_close(listener);
        g_object_unref(listener);
        g_object_unref(cancellable);
    }
    /// <summary>A connection to a Unix domain socket, or null when nothing listens there.</summary>
    internal static GioSocket? ConnectUnix(string path)
    {
        var client = g_socket_client_new();
        var address = g_unix_socket_address_new(path);
        nint error = 0;
        var connected = g_socket_client_connect(client, address, 0, &error);
        g_object_unref(address); g_object_unref(client);
        if (connected == 0) { TakeError(error); return null; }
        return new GioSocket(connected);
    }

    /// <summary>Reads what is there, at most the buffer; 0 at the end of the stream or on an error.</summary>
    internal int Read(Span<byte> buffer)
    {
        if (input == 0) return 0;
        nint error = 0;
        nint read;
        fixed (byte* data = buffer) read = g_input_stream_read(input, (nint)data, (nuint)buffer.Length, 0, &error);
        if (read < 0) { TakeError(error); return 0; }
        return (int)read;
    }
    internal bool ReadExactly(Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var read = Read(buffer);
            if (read == 0) return false;
            buffer = buffer[read..];
        }
        return true;
    }
    /// <summary>Writes all of the bytes; callable from any thread, one writer at a time.</summary>
    internal bool Write(ReadOnlySpan<byte> bytes)
    {
        lock (writing)
        {
            if (output == 0) return false;
            nint error = 0;
            bool written;
            fixed (byte* data = bytes) written = g_output_stream_write_all(output, (nint)data, (nuint)bytes.Length, 0, 0, &error) != 0;
            if (!written) TakeError(error);
            return written;
        }
    }
    public void Dispose()
    {
        lock (writing)
        {
            if (connection == 0) return;
            g_io_stream_close(connection, 0, null);
            g_object_unref(connection);
            connection = input = output = 0;
        }
    }
}
