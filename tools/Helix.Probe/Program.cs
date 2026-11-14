using Helix.Probe;

// helix-probe <app.exe> [--arg value]... <step>...
// Steps run in order; any failure prints FAIL and exits with 1. The app is closed at the end unless --keep is given.
//   eval <expression>                 print the value as JSON
//   wait <expression> <json>          poll until the value equals the JSON (10 s)
//   click <selector>                  real mouse click on the element's center
//   rightclick <selector>             right click
//   dblclick <selector>               double click
//   type <selector> <text>            focus, caret to the end, and type
//   fill <selector> <text>            replace the field's text by typing
//   press <key>                       Enter, Escape, Tab, ArrowDown, a letter... (prefix ctrl+ / shift+ / alt+)
//   screenshot <file.png>             save what the page shows
//   sleep <milliseconds>
//   console                           print console output and page exceptions so far
//   diagnostics                       print wiring mistakes found so far (unknown actions, regions, hooks, ...)
//   tracestart                        start recording timings of actions, bindings, renders and effects
//   trace                             print the timings recorded so far, one JSON object per line (latest 500)
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        helix-probe <app.exe> [--arg value]... [--keep] <step>...
        Steps: eval EXPR | wait EXPR JSON | click SEL | rightclick SEL | dblclick SEL | type SEL TEXT | fill SEL TEXT | press KEY
               screenshot FILE.png | sleep MS | console | diagnostics | tracestart | trace
        Example: helix-probe bin/MyApp.exe fill "#name" Ada click "button[type=submit]" wait "document.querySelector('h1').textContent" "\"Hello, Ada.\"" screenshot out.png
        """);
    return args.Length == 0 ? 1 : 0;
}

var appArguments = new List<string>();
var steps = new Queue<string>();
var keep = false;
for (var i = 1; i < args.Length; i++)
{
    if (args[i] == "--arg" && i + 1 < args.Length) appArguments.Add(args[++i]);
    else if (args[i] == "--keep") keep = true;
    else steps.Enqueue(args[i]);
}

HelixProbe? probe = null;
try
{
    probe = await HelixProbe.LaunchAsync(args[0], appArguments);
    while (steps.Count > 0)
    {
        var step = steps.Dequeue();
        string Next() => steps.Count > 0 ? steps.Dequeue() : throw new ArgumentException($"'{step}' needs more arguments.");
        switch (step)
        {
            case "eval": Console.WriteLine(await probe.EvalAsync(Next())); break;
            case "wait": await probe.WaitForAsync(Next(), Next()); break;
            case "click": await probe.ClickAsync(Next()); break;
            case "rightclick": await probe.ClickAsync(Next(), "right"); break;
            case "dblclick": await probe.ClickAsync(Next(), clickCount: 2); break;
            case "type": await probe.TypeAsync(Next(), Next()); break;
            case "fill": await probe.FillAsync(Next(), Next()); break;
            case "press":
                var parts = Next().Split('+');
                var modifiers = parts[..^1].Sum(m => m.ToLowerInvariant() switch { "alt" => 1, "ctrl" => 2, "meta" => 4, "shift" => 8, _ => throw new ArgumentException("Unknown modifier " + m) });
                await probe.PressAsync(parts[^1], modifiers);
                break;
            case "screenshot": var file = Next(); await File.WriteAllBytesAsync(file, await probe.ScreenshotAsync()); Console.WriteLine("Saved " + Path.GetFullPath(file)); break;
            case "sleep": await Task.Delay(int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture)); break;
            case "console": foreach (var line in probe.Console) Console.WriteLine(line); break;
            case "diagnostics": foreach (var line in await probe.DiagnosticsAsync()) Console.WriteLine(line); break;
            case "tracestart": await probe.StartTraceAsync(); break;
            case "trace": foreach (var line in await probe.TraceAsync()) Console.WriteLine(line); break;
            default: throw new ArgumentException("Unknown step " + step);
        }
    }
    Console.WriteLine("PASS");
    return 0;
}
catch (Exception e) when (e is not OutOfMemoryException)
{
    Console.WriteLine("FAIL: " + e.Message);
    if (probe is not null) foreach (var line in probe.Console) Console.WriteLine("  " + line);
    return 1;
}
finally
{
    if (probe is not null)
    {
        if (keep) Console.WriteLine($"Left running: process {probe.Process.Id}");
        else await probe.DisposeAsync();
    }
}
