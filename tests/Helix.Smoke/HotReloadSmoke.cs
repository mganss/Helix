using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Helix.Probe;

namespace Helix.Smoke;

// Runs `dotnet watch` on the HelloWorld sample and edits its views, a handler and its stylesheet in place. Each edit must reach
// the running app without a restart, keeping what was typed. The files are restored afterwards, also when a check fails.
internal static class HotReloadSmoke
{
    public static async Task<int> RunAsync(string project)
    {
        var directory = Path.GetFullPath(project);
        string[] files = ["Main.cshtml", "Shell.cshtml", "Counter.cshtml", "Program.cs", "assets/app.css"];
        var originals = files.ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(directory, f)));
        var output = new List<string>();
        var port = FreePort();
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in (string[])["watch", "--project", directory, "--non-interactive"]) start.ArgumentList.Add(argument);
        start.Environment["HELIX_DEBUG_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["DOTNET_WATCH_SUPPRESS_EMOJIS"] = "1";
        using var watch = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet watch.");
        watch.OutputDataReceived += (_, e) => { if (e.Data is { } line) lock (output) output.Add(line); };
        watch.ErrorDataReceived += (_, e) => { if (e.Data is { } line) lock (output) output.Add(line); };
        watch.BeginOutputReadLine();
        watch.BeginErrorReadLine();
        HelixProbe? app = null;
        try
        {
            app = await HelixProbe.AttachAsync(watch, port, TimeSpan.FromMinutes(3));
            await WaitForOutput(output, "Waiting for changes");
            await app.EvalAsync("window.hotMark = 1");
            await app.FillAsync("#name", "Ada");
            await app.PressAsync("Enter");
            await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.querySelectorAll('.recent li').length", "\"Hello, Ada.|1\"");
            const string kept = "[window.hotMark, document.getElementById('name').value, document.activeElement.id].join()";

            // A markup edit renders at once; the field keeps its text and focus.
            Edit(directory, "Main.cshtml", "built with Razor and WebView2.</p>", "built with Razor and WebView2. Edit one.</p>");
            await app.WaitForAsync("document.querySelector('main p').textContent.endsWith('Edit one.')", "true", Wait);
            await Expect(app, kept, "\"1,Ada,name\"");
            // A second edit of the same view, then the layout, then a child view whose properties are copied over.
            Edit(directory, "Main.cshtml", "Edit one.</p>", "Edit two.</p>");
            await app.WaitForAsync("document.querySelector('main p').textContent.endsWith('Edit two.')", "true", Wait);
            Edit(directory, "Shell.cshtml", "HELIX / HELLO WORLD", "HELIX / EDITED LAYOUT");
            await app.WaitForAsync("document.querySelector('.brand').textContent", "\"HELIX / EDITED LAYOUT\"", Wait);
            Edit(directory, "Counter.cshtml", " native C# callbacks", " edited child");
            await app.WaitForAsync("document.querySelector('#counter span').textContent", "\" edited child\"", Wait);
            await app.ClickAsync("#increment");
            await app.WaitForAsync("document.querySelector('#counter strong').textContent + document.querySelector('#counter span').textContent", "\"1 edited child\"", Wait);
            // A handler edit applies to the next event.
            Edit(directory, "Program.cs", "window.On(\"clear\", _ => state.Name = \"\");", "window.On(\"clear\", _ => state.Name = \"cleared\");");
            await WaitForOutput(output, "changes applied", count: 5);
            await app.ClickAsync("#name");
            await app.PressAsync("Escape");
            await app.WaitForAsync("document.querySelector('h1').textContent", "\"Hello, cleared.\"", Wait);
            await app.FillAsync("#name", "Ada");
            // A stylesheet edit is swapped in without a rebuild or a page reload, and a later render keeps it.
            Append(directory, "assets/app.css", "\r\n:root { --hot-probe: 7; }\r\n");
            await app.WaitForAsync("getComputedStyle(document.documentElement).getPropertyValue('--hot-probe')", "\"7\"", Wait);
            await Expect(app, kept + " + '|' + document.querySelector('link[rel=stylesheet]').getAttribute('href')", "\"1,Ada,name|/app.css?helix-v=1\"");
            await app.ClickAsync("#shout");
            await app.WaitForAsync("document.querySelector('h1').textContent", "\"HELLO, ADA!\"");
            await Expect(app, "document.querySelectorAll('link[rel=stylesheet]').length + '|' + document.querySelector('link[rel=stylesheet]').getAttribute('href') + '|' + getComputedStyle(document.documentElement).getPropertyValue('--hot-probe')",
                "\"1|/app.css?helix-v=1|7\"");

            Restore(directory, originals);
            await app.WaitForAsync("[document.querySelector('main p').textContent, document.querySelector('.brand').textContent, document.querySelector('#counter span').textContent, getComputedStyle(document.documentElement).getPropertyValue('--hot-probe')].join('|')",
                "\"A small desktop window, built with Razor and WebView2.|HELIX / HELLO WORLD| native C# callbacks|\"", Wait);
            await Expect(app, "window.hotMark", "1");
            lock (output)
                if (output.FirstOrDefault(line => line.Contains("restart", StringComparison.OrdinalIgnoreCase) && !line.Contains("Ctrl+R", StringComparison.Ordinal)) is { } restart)
                    throw new InvalidOperationException("dotnet watch restarted the app: " + restart);
            if (await app.DiagnosticsAsync() is [_, ..] diagnostics) throw new InvalidOperationException("The app reported diagnostics: " + string.Join("; ", diagnostics));
            Console.WriteLine("PASS: dotnet watch applies view, repeated view, layout, child view, handler and stylesheet edits to the running app without a restart or page reload, keeping typed text, focus and state");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine("FAIL: " + e.Message);
            lock (output) foreach (var line in output.TakeLast(40)) Console.WriteLine("  watch: " + line);
            foreach (var line in app?.Console ?? []) Console.WriteLine("  page: " + line);
            return 1;
        }
        finally
        {
            Restore(directory, originals);
            if (app is not null) await app.DisposeAsync();
            try { watch.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static async Task Expect(HelixProbe app, string expression, string expected)
    {
        var actual = await app.EvalAsync(expression);
        if (actual != expected) throw new InvalidOperationException($"Expected {expression} to be {expected}, was {actual}.");
    }
    private static async Task WaitForOutput(List<string> output, string text, int count = 1)
    {
        for (var i = 0; i < 600; i++)
        {
            lock (output) if (output.Count(line => line.Contains(text, StringComparison.OrdinalIgnoreCase)) >= count) return;
            await Task.Delay(100);
        }
        throw new TimeoutException($"dotnet watch did not print '{text}'.");
    }
    private static void Edit(string directory, string file, string old, string replacement)
    {
        var path = Path.Combine(directory, file);
        var text = File.ReadAllText(path);
        if (!text.Contains(old, StringComparison.Ordinal)) throw new InvalidOperationException($"{file} does not contain '{old}'.");
        File.WriteAllText(path, text.Replace(old, replacement, StringComparison.Ordinal));
    }
    private static void Append(string directory, string file, string text) => File.AppendAllText(Path.Combine(directory, file), text);
    private static void Restore(string directory, Dictionary<string, byte[]> originals)
    {
        foreach (var (file, content) in originals)
        {
            var path = Path.Combine(directory, file);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) File.WriteAllBytes(path, content);
        }
    }
    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }
}
