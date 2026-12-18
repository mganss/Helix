param([switch]$Check)

$ErrorActionPreference = 'Stop'

# Five half turns of a ribbon wound on a vertical cylinder, seen side on: the centre line is
# x = 128 + 118 sin t, y = 128 + 12.10 (t - pi) for t from -3pi/2 to 7pi/2, and the ribbon is 46 high. It starts
# at the top right and ends at the bottom left on reverse faces. Each half turn is one cubic Bezier per edge,
# with control arms 3pi/8 * 12.10 long (within 0.2 viewBox units of the sine). The ends meet the 10-unit margin,
# and the shape is the same turned 180 degrees, so it is centred in the square.
$front = @(
    'M10.00,48.00 C10.00,62.25 246.00,71.75 246.00,86.00 L246.00,132.00 C246.00,117.75 10.00,108.25 10.00,94.00Z'
    'M10.00,124.00 C10.00,138.25 246.00,147.75 246.00,162.00 L246.00,208.00 C246.00,193.75 10.00,184.25 10.00,170.00Z'
)
$reverse = @(
    'M246.00,10.00 C246.00,24.25 10.00,33.75 10.00,48.00 L10.00,94.00 C10.00,79.75 246.00,70.25 246.00,56.00Z'
    'M246.00,86.00 C246.00,100.25 10.00,109.75 10.00,124.00 L10.00,170.00 C10.00,155.75 246.00,146.25 246.00,132.00Z'
    'M246.00,162.00 C246.00,176.25 10.00,185.75 10.00,200.00 L10.00,246.00 C10.00,231.75 246.00,222.25 246.00,208.00Z'
)
# For single-ink printing, the reverse faces less everything within 5.5 units of a front face, so a gap separates
# them at the folds. Computed numerically from the paths above and fitted with cubic Beziers within 0.05 units.
$reverseWithGaps = @(
    'M14.36,44.64 C46.52,32.19 246.00,23.10 246.00,10.00 L246.00,56.00 C246.00,60.44 223.06,64.42 191.49,68.23 C177.10,66.50 162.66,64.99 148.24,63.52 C129.16,61.57 110.07,59.71 91.00,57.68 C77.53,56.24 64.00,54.74 50.58,52.91 C41.31,51.64 26.40,49.57 17.80,46.75 C17.43,46.63 15.09,45.79 14.96,45.62 C14.89,45.54 14.58,44.94 14.36,44.64Z'
    'M14.36,120.64 C22.44,117.51 41.10,114.59 64.51,111.77 C78.90,113.50 93.34,115.01 107.76,116.48 C126.84,118.43 145.93,120.29 165.00,122.32 C178.47,123.76 192.00,125.26 205.42,127.09 C214.69,128.36 229.60,130.43 238.20,133.25 C238.57,133.37 240.91,134.21 241.04,134.38 C241.11,134.46 241.42,135.06 241.64,135.36 C233.56,138.49 214.90,141.41 191.49,144.23 C177.10,142.50 162.66,140.99 148.24,139.52 C129.16,137.57 110.07,135.71 91.00,133.68 C77.53,132.24 64.00,130.74 50.58,128.91 C41.31,127.64 26.40,125.57 17.80,122.75 C17.43,122.63 15.09,121.79 14.96,121.62 C14.89,121.54 14.58,120.94 14.36,120.64Z'
    'M10.00,200.00 C10.00,195.56 32.94,191.58 64.51,187.77 C78.90,189.50 93.34,191.01 107.76,192.48 C126.84,194.43 145.93,196.29 165.00,198.32 C178.47,199.76 192.00,201.26 205.42,203.09 C214.69,204.36 229.60,206.43 238.20,209.25 C238.57,209.37 240.91,210.21 241.04,210.38 C241.11,210.46 241.42,211.06 241.64,211.36 C209.48,223.81 10.00,232.90 10.00,246.00Z'
)
$gradients = @'
  <defs>
    <linearGradient id="front" gradientUnits="userSpaceOnUse" x1="128" y1="10" x2="128" y2="246">
      <stop stop-color="#FFB51F"/>
      <stop offset="0.35" stop-color="#F44779"/>
      <stop offset="0.68" stop-color="#963CDA"/>
      <stop offset="1" stop-color="#1675ED"/>
    </linearGradient>
    <linearGradient id="reverse" gradientUnits="userSpaceOnUse" x1="128" y1="10" x2="128" y2="246">
      <stop stop-color="#A66B18"/>
      <stop offset="0.35" stop-color="#A62B54"/>
      <stop offset="0.68" stop-color="#632794"/>
      <stop offset="1" stop-color="#164D9E"/>
    </linearGradient>
    <linearGradient id="shade" gradientUnits="userSpaceOnUse" x1="10" y1="0" x2="246" y2="0">
      <stop stop-opacity="0"/>
      <stop offset="0.5" stop-opacity="0.3"/>
      <stop offset="1" stop-opacity="0"/>
    </linearGradient>
  </defs>
'@

foreach ($variant in @('color', 'black', 'white')) {
    $lines = @('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" fill="none">', '  <title>Helix</title>')
    if ($variant -eq 'color') {
        $lines += $gradients -split '\r?\n'
        # The inside of the ribbon is darkest where it passes furthest behind.
        foreach ($path in $reverse) {
            $lines += '  <path fill="url(#reverse)" d="{0}"/>' -f $path
            $lines += '  <path fill="url(#shade)" d="{0}"/>' -f $path
        }
        $frontFill = 'url(#front)'
    } else {
        $frontFill = if ($variant -eq 'black') { '#000000' } else { '#FFFFFF' }
        foreach ($path in $reverseWithGaps) {
            $lines += '  <path fill="{0}" d="{1}"/>' -f $frontFill, $path
        }
    }
    foreach ($path in $front) {
        $lines += '  <path fill="{0}" d="{1}"/>' -f $frontFill, $path
    }
    $lines += '</svg>'
    $svg = ($lines -join "`r`n") + "`r`n"
    $null = [xml]$svg
    $target = Join-Path $PSScriptRoot "helix-$variant.svg"
    if ($Check) {
        if (!(Test-Path -LiteralPath $target) -or [IO.File]::ReadAllText($target) -cne $svg) {
            throw "Icon differs from generator: $target"
        }
    } else {
        [IO.File]::WriteAllText($target, $svg, [Text.UTF8Encoding]::new($false))
    }
}
if ($Check) { Write-Output 'All three icons match the generator.'; return }

# The sample's app.ico (copied to the template by scripts/sync-template.ps1), drawn from the color version with GDI+.
# Not part of -Check: anti-aliasing may differ between Windows versions.
Add-Type -AssemblyName System.Drawing
# GDI+ writes PNGs about twice the size they need to be, and the icon is embedded in every app's executable. This encoder
# writes the same pixels with a filter chosen per row (the smallest sum of absolute bytes, as libpng does) and maximum
# deflate compression.
Add-Type -TypeDefinition @'
public static class HelixPng
{
    public static byte[] Encode(int width, int height, byte[] bgra)
    {
        int stride = width * 4;
        var raw = new byte[height * (stride + 1)];
        var row = new byte[stride];
        var previous = new byte[stride];
        var trial = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            for (int i = 0; i < stride; i += 4)
            {
                int source = y * stride + i;
                row[i] = bgra[source + 2]; row[i + 1] = bgra[source + 1]; row[i + 2] = bgra[source]; row[i + 3] = bgra[source + 3];
            }
            long best = long.MaxValue;
            for (int filter = 0; filter < 5; filter++)
            {
                long sum = 0;
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= 4 ? row[i - 4] : 0, up = previous[i], upLeft = i >= 4 ? previous[i - 4] : 0, prediction;
                    switch (filter)
                    {
                        case 0: prediction = 0; break;
                        case 1: prediction = left; break;
                        case 2: prediction = up; break;
                        case 3: prediction = (left + up) / 2; break;
                        default:
                            int p = left + up - upLeft, pa = System.Math.Abs(p - left), pb = System.Math.Abs(p - up), pc = System.Math.Abs(p - upLeft);
                            prediction = pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
                            break;
                    }
                    trial[i] = (byte)(row[i] - prediction);
                    sum += (sbyte)trial[i] < 0 ? -(sbyte)trial[i] : trial[i];
                }
                if (sum < best)
                {
                    best = sum;
                    raw[y * (stride + 1)] = (byte)filter;
                    System.Buffer.BlockCopy(trial, 0, raw, y * (stride + 1) + 1, stride);
                }
            }
            var swap = previous; previous = row; row = swap;
        }
        // zlib: a header, the deflate stream, and the Adler-32 of the uncompressed data.
        var zlib = new System.IO.MemoryStream();
        zlib.WriteByte(0x78); zlib.WriteByte(0xDA);
        using (var deflate = new System.IO.Compression.DeflateStream(zlib, System.IO.Compression.CompressionLevel.Optimal, true)) deflate.Write(raw, 0, raw.Length);
        uint a = 1, b = 0;
        foreach (var value in raw) { a = (a + value) % 65521; b = (b + a) % 65521; }
        WriteUInt32(zlib, (b << 16) | a);
        var png = new System.IO.MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var header = new System.IO.MemoryStream();
        WriteUInt32(header, (uint)width); WriteUInt32(header, (uint)height);
        header.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5); // 8 bits per channel, RGBA, deflate, adaptive filtering, no interlace
        Chunk(png, "IHDR", header.ToArray());
        Chunk(png, "IDAT", zlib.ToArray());
        Chunk(png, "IEND", new byte[0]);
        return png.ToArray();
    }
    static void WriteUInt32(System.IO.Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24)); stream.WriteByte((byte)(value >> 16)); stream.WriteByte((byte)(value >> 8)); stream.WriteByte((byte)value);
    }
    static void Chunk(System.IO.Stream png, string type, byte[] data)
    {
        WriteUInt32(png, (uint)data.Length);
        var typeAndData = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) typeAndData[i] = (byte)type[i];
        System.Buffer.BlockCopy(data, 0, typeAndData, 4, data.Length);
        png.Write(typeAndData, 0, typeAndData.Length);
        uint crc = 0xFFFFFFFF;
        foreach (var value in typeAndData)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        WriteUInt32(png, ~crc);
    }
}
'@
function ConvertTo-GraphicsPath([string]$path) {
    # Only the absolute M, L, C and Z commands used above.
    $graphicsPath = [Drawing.Drawing2D.GraphicsPath]::new()
    foreach ($command in [regex]::Matches($path, '([MLCZ])([^MLCZ]*)')) {
        $points = @(($command.Groups[2].Value.Trim() -split ' ') | Where-Object { $_ } | ForEach-Object { $x, $y = $_ -split ','; [Drawing.PointF]::new([float]$x, [float]$y) })
        switch ($command.Groups[1].Value) {
            'M' { $current = $points[0] }
            'L' { $graphicsPath.AddLine($current, $points[0]); $current = $points[0] }
            'C' { $graphicsPath.AddBezier($current, $points[0], $points[1], $points[2]); $current = $points[2] }
            'Z' { $graphicsPath.CloseFigure() }
        }
    }
    $graphicsPath
}
function New-Brush([Drawing.PointF]$start, [Drawing.PointF]$end, [Drawing.Color[]]$colors, [float[]]$positions) {
    # GDI+ tiles past the ends of a gradient where SVG pads, so stretch the line by a fifth each way and hold the end colors.
    $delta = [Drawing.PointF]::new(($end.X - $start.X) * 0.2, ($end.Y - $start.Y) * 0.2)
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.PointF]::new($start.X - $delta.X, $start.Y - $delta.Y), [Drawing.PointF]::new($end.X + $delta.X, $end.Y + $delta.Y), [Drawing.Color]::Black, [Drawing.Color]::Black)
    $blend = [Drawing.Drawing2D.ColorBlend]::new($colors.Count + 2)
    $blend.Colors = @($colors[0]) + $colors + @($colors[-1])
    $blend.Positions = @(-0.2) + $positions + @(1.2) | ForEach-Object { [float](($_ + 0.2) / 1.4) }
    $brush.InterpolationColors = $blend
    $brush
}
$top = [Drawing.PointF]::new(128, 10)
$bottom = [Drawing.PointF]::new(128, 246)
$stops = 0, 0.35, 0.68, 1
$frontBrush = New-Brush $top $bottom ('#FFB51F', '#F44779', '#963CDA', '#1675ED' | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }) $stops
$reverseBrush = New-Brush $top $bottom ('#A66B18', '#A62B54', '#632794', '#164D9E' | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }) $stops
$shadeBrush = New-Brush ([Drawing.PointF]::new(10, 0)) ([Drawing.PointF]::new(246, 0)) ([Drawing.Color]::FromArgb(0, 0, 0, 0), [Drawing.Color]::FromArgb(77, 0, 0, 0), [Drawing.Color]::FromArgb(0, 0, 0, 0)) (0, 0.5, 1)
$frontPaths = $front | ForEach-Object { ConvertTo-GraphicsPath $_ }
$reversePaths = $reverse | ForEach-Object { ConvertTo-GraphicsPath $_ }
$images = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $bitmap = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.ScaleTransform($size / 256, $size / 256)
    foreach ($path in $reversePaths) { $graphics.FillPath($reverseBrush, $path); $graphics.FillPath($shadeBrush, $path) }
    foreach ($path in $frontPaths) { $graphics.FillPath($frontBrush, $path) }
    $graphics.Dispose()
    $data = $bitmap.LockBits([Drawing.Rectangle]::new(0, 0, $size, $size), [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bgra = [byte[]]::new($size * $size * 4)
    for ($y = 0; $y -lt $size; $y++) { [Runtime.InteropServices.Marshal]::Copy([IntPtr]::Add($data.Scan0, $y * $data.Stride), $bgra, $y * $size * 4, $size * 4) }
    $bitmap.UnlockBits($data)
    $bitmap.Dispose()
    [pscustomobject]@{ Size = $size; Png = [HelixPng]::Encode($size, $size, $bgra) }
}
# The 128-pixel image is the NuGet packages' icon (Directory.Build.props), not part of the app icon.
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon.png'), ($images | Where-Object Size -eq 128).Png)
$images = @($images | Where-Object Size -ne 128)
# ICONDIR, a 16-byte ICONDIRENTRY per image (a width of 0 means 256), then the PNG images.
$ico = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($ico)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $writer.Write([byte]($image.Size % 256)); $writer.Write([byte]($image.Size % 256)); $writer.Write([uint16]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$image.Png.Length); $writer.Write([uint32]$offset)
    $offset += $image.Png.Length
}
foreach ($image in $images) { $writer.Write($image.Png) }
$writer.Flush()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '../../samples/HelloWorld/app.ico'), $ico.ToArray())
