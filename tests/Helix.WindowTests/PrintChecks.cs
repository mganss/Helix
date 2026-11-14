using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Helix.WindowTests;

// PDF output read back from the file, printing to a printer that does not exist, and the print dialogs, which WebView2 shows as
// an edge://print/ DevTools target, in a child window with a DevTools port.
internal static partial class PrintChecks
{
    private const string Probe = "Helix print probe 4711", Squeezed = "Helixprintprobe4711";
    // Prints only these two pages, whatever the test page shows.
    private const string Page = "<style id=\"print-style\">@media print { body > :not(#print-pages) { display: none !important; } }</style>"
        + "<div id=\"print-pages\"><p style=\"background: #ff0000\">" + Probe + "</p><p style=\"break-before: page\">Second page</p></div>";

    private static readonly int port = FreePort();
    private static readonly TaskCompletionSource<DesktopWindow> opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // A window opens on its owner's UI thread, so from an action.
    internal static void Register(DesktopWindow window) => window.On("print-window", _ =>
    {
        var child = new DesktopWindow(new WindowOptions { Title = "Helix print", AppId = DesktopChecks.AppId, Width = 420, Height = 300, RemoteDebuggingPort = port },
            () => Task.FromResult("<!doctype html><title>Helix print</title><p>" + Probe + "</p>"));
        child.Open(window);
        opened.TrySetResult(child);
    }, refresh: Refresh.None);

    internal static async Task Run(DesktopWindow window, Func<string, Task> script)
    {
        var folder = Path.Combine(Path.GetTempPath(), "helix-print-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        try
        {
            await script($"document.body.insertAdjacentHTML('beforeend', {JsonSerializer.Serialize(Page)})");
            var plain = Path.Combine(folder, "plain.pdf");
            await window.PrintToPdfAsync(plain);
            var pdf = Read(plain);
            Require(pdf.Pages == 2 && pdf.Portrait, $"Default PDF: expected 2 portrait pages, got {pdf.Pages} ({pdf.Box}).");
            Require(pdf.Text.Contains(Squeezed), "Default PDF does not contain the page's text.");
            Require(!pdf.Red, "Default PDF printed a background.");
            Require(!pdf.Text.Contains("Helixwindowtests"), "Default PDF has a header.");

            var options = Path.Combine(folder, "options.pdf");
            File.WriteAllText(options, "replaced");
            await window.PrintToPdfAsync(options, new() { Landscape = true, Backgrounds = true, HeaderAndFooter = true, Pages = "1" });
            pdf = Read(options);
            Require(pdf.Pages == 1 && !pdf.Portrait, $"Options PDF: expected 1 landscape page, got {pdf.Pages} ({pdf.Box}).");
            Require(pdf.Text.Contains(Squeezed) && pdf.Red, "Options PDF lacks the text or its background.");
            Require(pdf.Text.Contains("Helixwindowtests") && !pdf.Text.Contains("helix.local"), "Options PDF: expected the title in the header and no address.");

            await Throws<IOException>(() => window.PrintToPdfAsync(Path.Combine(folder, "missing", "x.pdf")), "a PDF in a missing folder");
            await Throws<InvalidOperationException>(() => window.PrintAsync(new() { Printer = "Helix no such printer" }), "an unknown printer");
            await Throws<ArgumentOutOfRangeException>(() => window.PrintAsync(new() { Copies = 0 }), "zero copies");
        }
        finally
        {
            await script("document.getElementById('print-style')?.remove(); document.getElementById('print-pages')?.remove()");
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
        await script("helix.invoke('print-window')");
        await Dialogs(await opened.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private static async Task Dialogs(DesktopWindow child)
    {
        try
        {
            await child.Ready.WaitAsync(TimeSpan.FromSeconds(20));
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            await child.ShowPrintDialogAsync();
            await Cancel(http, "ShowPrintDialogAsync");
            Require(await child.ExecuteScriptAsync("1") == "1", "The page does not run script after the print dialog closed.");
            // The page's own window.print() opens the same dialog and blocks the page's script until it closes.
            await child.ExecuteScriptAsync("window.printed = false; setTimeout(() => { window.print(); window.printed = true; })");
            await Cancel(http, "window.print()");
            for (var i = 0; i < 50 && await child.ExecuteScriptAsync("window.printed") != "true"; i++) await Task.Delay(100);
            Require(await child.ExecuteScriptAsync("window.printed") == "true", "window.print() did not return after the dialog closed.");
        }
        finally { await child.CloseAsync(); await child.Completion.WaitAsync(TimeSpan.FromSeconds(10)); }
    }

    // Waits for the print preview target, clicks its Cancel button, and waits for it to go away.
    private static async Task Cancel(HttpClient http, string what)
    {
        string? socket = null;
        for (var i = 0; i < 100 && (socket = await PrintTarget(http)) is null; i++) await Task.Delay(100);
        Require(socket is not null, what + " did not open the print dialog.");
        using var client = new ClientWebSocket();
        await client.ConnectAsync(new Uri(socket!), CancellationToken.None);
        // The preview's Cancel button (Edge's, or Chromium's), inside nested shadow roots. It renders once the preview has loaded, so retry until it closes.
        const string click = "(function find(root) { for (const e of root.querySelectorAll('*')) { if (e.matches('fluent-button.cancel, cr-button.cancel-button')) { e.click(); return true; } "
            + "if (e.shadowRoot && find(e.shadowRoot)) return true; } return false; })(document)";
        for (var i = 0; i < 100 && await PrintTarget(http) is not null; i++)
        {
            var command = Encoding.UTF8.GetBytes($"{{\"id\":{i + 1},\"method\":\"Runtime.evaluate\",\"params\":{{\"expression\":{JsonSerializer.Serialize(click)}}}}}");
            if (client.State == WebSocketState.Open) try { await client.SendAsync(command, WebSocketMessageType.Text, true, CancellationToken.None); } catch (WebSocketException) { }
            await Task.Delay(200);
        }
        Require(await PrintTarget(http) is null, what + ": the print dialog did not close from its Cancel button.");
    }
    private static async Task<string?> PrintTarget(HttpClient http)
    {
        using var targets = JsonDocument.Parse(await http.GetStringAsync("json/list"));
        return targets.RootElement.EnumerateArray().Where(t => t.GetProperty("url").GetString() == "edge://print/")
            .Select(t => t.GetProperty("webSocketDebuggerUrl").GetString()).FirstOrDefault();
    }

    // What the checks need from a Skia PDF: the page count and first media box, whether anything is filled pure red, and the
    // text, decoded through the fonts' ToUnicode maps. Glyph IDs differ between fonts, so each font's map decodes its own runs.
    private static (int Pages, string Box, bool Portrait, bool Red, string Text) Read(string path)
    {
        var data = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var objects = new Dictionary<int, (string Head, string Stream)>();
        foreach (Match match in PdfObject().Matches(data))
        {
            var body = match.Groups["body"].Value;
            var start = body.IndexOf("stream", StringComparison.Ordinal);
            var stream = "";
            if (start >= 0 && body.IndexOf("endstream", start, StringComparison.Ordinal) is var end and > 0)
            {
                var raw = body[(start + 6)..end].TrimStart('\r').TrimStart('\n').TrimEnd('\n', '\r');
                stream = body[..start].Contains("/FlateDecode") ? Inflate(raw) : raw;
                body = body[..start];
            }
            objects[int.Parse(match.Groups["id"].Value)] = (body, stream);
        }
        var box = MediaBox().Match(data);
        int width = (int)double.Parse(box.Groups["w"].Value), height = (int)double.Parse(box.Groups["h"].Value);
        var text = new StringBuilder();
        var red = false;
        foreach (var page in objects.Values.Where(o => PageType().IsMatch(o.Head)))
        {
            var fonts = FontEntry().Matches(page.Head).ToDictionary(m => m.Groups["name"].Value, m => Map(objects, int.Parse(m.Groups["id"].Value)));
            foreach (Match content in ContentsRef().Matches(page.Head))
            {
                var stream = objects[int.Parse(content.Groups["id"].Value)].Stream;
                red |= stream.Contains("1 0 0 rg");
                var font = new Dictionary<int, string>();
                foreach (Match op in TextOperator().Matches(stream))
                {
                    if (op.Groups["font"].Success) { font = fonts.GetValueOrDefault(op.Groups["font"].Value) ?? []; continue; }
                    foreach (Match glyphs in HexString().Matches(op.Groups["run"].Value))
                        for (var i = 0; i + 4 <= glyphs.Groups[1].Value.Length; i += 4)
                            text.Append(font.GetValueOrDefault(Convert.ToInt32(glyphs.Groups[1].Value.Substring(i, 4), 16), "?"));
                }
                text.Append('\n');
            }
        }
        // Skia may place a space by moving the pen instead of drawing a space glyph.
        return (objects.Values.Count(o => PageType().IsMatch(o.Head)), $"{width}x{height}", height > width, red, Regex.Replace(text.ToString(), @"\s+", ""));
    }
    private static Dictionary<int, string> Map(Dictionary<int, (string Head, string Stream)> objects, int font)
    {
        var map = new Dictionary<int, string>();
        if (ToUnicodeRef().Match(objects[font].Head) is not { Success: true } reference) return map;
        var cmap = objects[int.Parse(reference.Groups["id"].Value)].Stream;
        foreach (Match entry in Section("bfchar").Matches(cmap).SelectMany(section => BfChar().Matches(section.Value)))
            map[Convert.ToInt32(entry.Groups["from"].Value, 16)] = char.ConvertFromUtf32(Convert.ToInt32(entry.Groups["to"].Value, 16));
        foreach (Match entry in Section("bfrange").Matches(cmap).SelectMany(section => BfRange().Matches(section.Value)))
            for (int code = Convert.ToInt32(entry.Groups["from"].Value, 16), last = Convert.ToInt32(entry.Groups["last"].Value, 16), to = Convert.ToInt32(entry.Groups["to"].Value, 16); code <= last; code++, to++)
                map[code] = char.ConvertFromUtf32(to);
        return map;
    }
    private static string Inflate(string raw)
    {
        using var input = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(raw)), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static async Task Throws<T>(Func<Task> call, string what) where T : Exception
    {
        try { await call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Printing {what} did not throw {typeof(T).Name}.");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; } finally { listener.Stop(); }
    }

    [GeneratedRegex(@"(?<id>\d+) 0 obj(?<body>[\s\S]*?)endobj")] private static partial Regex PdfObject();
    [GeneratedRegex(@"/MediaBox\s*\[\s*0 0 (?<w>[\d.]+) (?<h>[\d.]+)\s*\]")] private static partial Regex MediaBox();
    [GeneratedRegex(@"/Type\s*/Page\b")] private static partial Regex PageType();
    [GeneratedRegex(@"/(?<name>F\d+) (?<id>\d+) 0 R")] private static partial Regex FontEntry();
    [GeneratedRegex(@"/Contents (?<id>\d+) 0 R")] private static partial Regex ContentsRef();
    [GeneratedRegex(@"/ToUnicode (?<id>\d+) 0 R")] private static partial Regex ToUnicodeRef();
    [GeneratedRegex(@"/(?<font>F\d+) [\d.]+ Tf|(?<run><[0-9A-Fa-f]*>|\[[^\]]*\])\s*T[jJ]")] private static partial Regex TextOperator();
    [GeneratedRegex(@"<([0-9A-Fa-f]*)>")] private static partial Regex HexString();
    private static Regex Section(string name) => new($@"begin{name}[\s\S]*?end{name}");
    [GeneratedRegex(@"<(?<from>[0-9A-Fa-f]{4})>\s*<(?<to>[0-9A-Fa-f]{4,8})>")] private static partial Regex BfChar();
    [GeneratedRegex(@"<(?<from>[0-9A-Fa-f]{4})>\s*<(?<last>[0-9A-Fa-f]{4})>\s*<(?<to>[0-9A-Fa-f]{4,8})>")] private static partial Regex BfRange();
}
