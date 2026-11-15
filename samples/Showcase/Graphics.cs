using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Showcase;

/// <summary>A small PNG writer, so the clipboard demo can copy an image the app draws itself.</summary>
public static class Png
{
    /// <summary>Concentric rings fading out towards the edge, with real transparency.</summary>
    public static byte[] Rings(int size)
    {
        var rgba = new byte[size * size * 4];
        var centre = (size - 1) / 2.0;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var d = Math.Sqrt((x - centre) * (x - centre) + (y - centre) * (y - centre)) / centre;
                var ring = 0.5 + 0.5 * Math.Cos(d * Math.PI * 7);
                var i = (y * size + x) * 4;
                rgba[i] = (byte)(40 + 60 * ring);
                rgba[i + 1] = (byte)(130 + 90 * ring);
                rgba[i + 2] = (byte)(200 + 55 * (1 - d / 2));
                rgba[i + 3] = (byte)(d >= 1 ? 0 : 255 * (1 - d * d * 0.6) * (0.55 + 0.45 * ring));
            }
        return Encode(size, size, rgba);
    }

    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        var raw = new byte[height * (width * 4 + 1)];
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(rgba, y * width * 4, raw, y * (width * 4 + 1) + 1, width * 4);   // filter type 0 per row
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;   // bit depth
        header[9] = 6;   // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        png.Write(typeBytes);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typeBytes, data));
        png.Write(number);
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(byte[] type, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}

/// <summary>Avatars that C# draws for each name, served with MapResources.</summary>
public static class Avatar
{
    public static string Svg(string name)
    {
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        if (initials.Length == 0) initials = "?";
        var hue = 0;
        foreach (var c in name) hue = (hue * 31 + c) % 360;
        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 96 96">
              <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
                <stop offset="0" stop-color="hsl({hue} 75% 62%)"/><stop offset="1" stop-color="hsl({(hue + 50) % 360} 70% 45%)"/>
              </linearGradient></defs>
              <rect width="96" height="96" rx="28" fill="url(#g)"/>
              <circle cx="78" cy="18" r="30" fill="#fff" opacity=".12"/>
              <text x="48" y="61" font-family="Segoe UI, sans-serif" font-size="36" font-weight="600" fill="#fff" text-anchor="middle">{System.Security.SecurityElement.Escape(initials)}</text>
            </svg>
            """;
    }
}
