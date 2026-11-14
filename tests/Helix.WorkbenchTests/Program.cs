using Helix.Probe;

if (args.Length != 1) { Console.WriteLine("Usage: Helix.WorkbenchTests <Workbench.exe>"); return 2; }
await using var app = await HelixProbe.LaunchAsync(args[0]);
try
{
    await app.WaitForAsync("!!document.querySelector('#code-editor')", "true");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith('using Helix;')", "true");
    await app.WaitForAsync("document.querySelectorAll('.syntax-keyword').length > 5", "true");
    await app.WaitForAsync("[...document.querySelectorAll('svg.codicon')].filter(e => e.getBoundingClientRect().width > 0).every(e => e.getBBox().width > 0 && e.getBBox().height > 0)", "true");
    await app.WaitForAsync("document.fonts.size", "0");
    await BorderChecks.RunAsync(app);
    await app.ClickAsync("[aria-label='Maximize or restore']");
    await app.WaitForAsync("document.documentElement.dataset.windowState", "\"maximized\"");
    await app.WaitForAsync("document.querySelector('.restore-icon svg').getBoundingClientRect().width > 0 && document.querySelector('.maximize-icon svg').getBoundingClientRect().width === 0", "true");
    await app.ClickAsync("[aria-label='Maximize or restore']");
    await app.WaitForAsync("document.documentElement.dataset.windowState", "\"normal\"");
    await app.ClickAsync(".activity[data-value-view='about']");
    await app.WaitForAsync("!!document.querySelector('.sidebar a[href=\"https://github.com/microsoft/vscode-codicons\"]')", "true");
    await app.ClickAsync(".activity[data-value-view='explorer']");
    await app.WaitForAsync("!!document.querySelector('.file-tree')", "true");
    await File.WriteAllBytesAsync("artifacts/workbench.png", await app.ScreenshotAsync());

    await app.ClickAsync("#file-menu-button");
    await app.WaitForAsync("document.querySelector('#file-menu').matches(':popover-open') && document.querySelector('#file-menu-button').getAttribute('aria-expanded') === 'true'", "true");
    await File.WriteAllBytesAsync("artifacts/workbench-menu.png", await app.ScreenshotAsync());
    await app.PressAsync("ArrowDown");
    await app.WaitForAsync("document.activeElement.textContent.includes('Save in session')", "true");
    await app.PressAsync("Escape");
    await app.WaitForAsync("!document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.ClickAsync("#file-menu-button");
    await app.WaitForAsync("document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.ClickAsync(".breadcrumbs");
    await app.WaitForAsync("!document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.PressAsync("f", 1);
    await app.WaitForAsync("document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.WaitForAsync("document.activeElement.getAttribute('role')", "\"menuitem\"");
    await app.PressAsync("Home");
    await app.PressAsync("Enter");
    await app.WaitForAsync("document.activeElement.id", "\"palette-query\"");
    await app.PressAsync("Escape");
    await app.WaitForAsync("!document.querySelector('[data-palette]')", "true");
    await app.WaitForAsync("document.activeElement.id", "\"code-editor\"");
    await app.ClickAsync("#file-menu-button");
    await app.WaitForAsync("document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.ClickAsync("#file-menu button:nth-of-type(3)");
    await app.WaitForAsync("!document.querySelector('.tab [data-value-path=\"src/Program.cs\"]')", "true");
    await app.ClickAsync(".file[data-value-path='src/Program.cs']");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith('using Helix;')", "true");

    await app.ClickAsync(".tab [data-value-path='src/Views/Main.cshtml']");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith('@inherits')", "true");
    await app.ClickAsync(".file[data-value-path='src/Program.cs']");
    await app.WaitForAsync("document.querySelector('#document-surface').dataset.document", "\"src/Program.cs\"");
    await app.FillAsync("#code-editor", "// <hello>\nusing Helix;");
    await app.WaitForAsync("!!document.querySelector('.tab.selected .dirty-dot')", "true");
    await app.WaitForAsync("!document.querySelector('.highlight hello') && document.querySelector('.highlight').textContent.includes('<hello>')", "true");
    await app.ClickAsync("#file-menu-button");
    await app.WaitForAsync("document.querySelector('#file-menu').matches(':popover-open')", "true");
    await app.ClickAsync("#file-menu button:nth-of-type(2)");
    await app.WaitForAsync("!document.querySelector('.tab.selected .dirty-dot')", "true");
    await app.WaitForAsync("document.querySelector('.status-message').textContent.includes('session only')", "true");
    await app.ClickAsync(".file[data-value-path='src/AppState.cs']");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith('namespace Northstar;')", "true");
    await app.ClickAsync(".file[data-value-path='src/Program.cs']");
    await app.WaitForAsync("document.querySelector('#code-editor').value", "\"// <hello>\\nusing Helix;\"");

    await app.PressAsync("p", 2);
    await app.WaitForAsync("document.activeElement.id", "\"palette-query\"");
    await app.FillAsync("#palette-query", "README");
    await app.WaitForAsync("document.querySelectorAll('.palette-result').length", "1");
    await app.PressAsync("ArrowDown");
    await app.PressAsync("Enter");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith('# Northstar')", "true");
    await app.WaitForAsync("document.activeElement.id", "\"code-editor\"");

    await app.ClickAsync(".activity[data-value-view='search']");
    await app.WaitForAsync("!!document.querySelector('#search')", "true");
    await app.FillAsync("#search", "Message");
    await app.WaitForAsync("document.querySelectorAll('.search-result').length", "2");
    await app.FillAsync("#search", "no-such-text-123");
    await app.WaitForAsync("document.querySelector('.sidebar').textContent.includes('No matches found.')", "true");
    await app.ClickAsync(".activity[data-value-view='explorer']");
    await app.WaitForAsync("!!document.querySelector('.file-tree')", "true");

    await app.FillAsync("#terminal-command", "help");
    await app.PressAsync("Enter");
    await app.WaitForAsync("document.querySelector('.terminal-body pre').textContent.includes('dotnet run (demo)')", "true");
    await app.WaitForAsync("document.querySelector('#terminal-command').value", "\"\"");
    for (var i = 1; i <= 12; i++)
    {
        await app.FillAsync("#terminal-command", "ls");
        await app.PressAsync("Enter");
        await app.WaitForAsync("document.querySelector('.terminal-body pre').textContent.split('northstar > ls').length + '|' + document.querySelector('#terminal-command').value", $"\"{i + 1}|\"");
    }
    await app.WaitForAsync("document.querySelector('#terminal-body').scrollHeight > document.querySelector('#terminal-body').clientHeight && (t => t.scrollTop + t.clientHeight >= t.scrollHeight - 1)(document.querySelector('#terminal-body'))", "true");
    await app.FillAsync("#note", "Check the narrow layout.");
    await app.ClickAsync(".note-form button");
    await app.WaitForAsync("document.querySelector('.note-list').textContent.includes('Check the narrow layout.')", "true");
    await app.WaitForAsync("document.querySelector('#note').value", "\"\"");

    await app.PressAsync("p", 10);
    await app.WaitForAsync("!!document.querySelector('[aria-label=\"Command palette\"]')", "true");
    await app.FillAsync("#palette-query", "Toggle bottom");
    await app.WaitForAsync("document.querySelectorAll('.palette-result').length", "1");
    await app.PressAsync("Enter");
    await app.WaitForAsync("!document.querySelector('.bottom-panel')", "true");
    await app.PressAsync("j", 2);
    await app.WaitForAsync("!!document.querySelector('.bottom-panel')", "true");
    await app.WaitForAsync("document.querySelector('#terminal-body').scrollHeight > document.querySelector('#terminal-body').clientHeight && (t => t.scrollTop + t.clientHeight >= t.scrollHeight - 1)(document.querySelector('#terminal-body'))", "true");
    await app.ClickAsync(".run-button");
    await app.WaitForAsync("document.querySelector('.output').textContent.includes('Hello, possibilities.')", "true");

    // Closing the last tab and reopening must mount a new editor hook.
    while (await app.EvalAsync("document.querySelectorAll('.close-tab').length > 0") == "true")
    {
        var before = await app.EvalAsync("document.querySelectorAll('.close-tab').length");
        await app.ClickAsync(".close-tab");
        await app.WaitForAsync("document.querySelectorAll('.close-tab').length", (int.Parse(before) - 1).ToString());
    }
    await app.WaitForAsync("!!document.querySelector('#editor-welcome')", "true");
    await app.ClickAsync("#file-menu-button");
    await app.WaitForAsync("document.querySelectorAll('#file-menu button')[1].disabled", "true");
    await app.PressAsync("Escape");
    await app.ClickAsync(".file[data-value-path='assets/app.css']");
    await app.WaitForAsync("document.querySelector('#code-editor').value.startsWith(':root')", "true");

    await BorderChecks.SetViewportAsync(app, 900, 640);
    await app.WaitForAsync("document.documentElement.scrollWidth <= innerWidth && document.documentElement.scrollHeight <= innerHeight", "true");
    await app.WaitForAsync("document.querySelector('.center').getBoundingClientRect().width > 400", "true");
    await File.WriteAllBytesAsync("artifacts/workbench-narrow.png", await app.ScreenshotAsync());
    await app.ClickAsync("[aria-label='Toggle Explorer']");
    await app.WaitForAsync("!document.querySelector('.sidebar')", "true");
    await app.ClickAsync("[aria-label='Toggle workspace notes']");
    await app.WaitForAsync("!document.querySelector('.notes')", "true");
    if (app.Console.Any(line => line.StartsWith("exception:", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal)))
        throw new InvalidOperationException(string.Join("\n", app.Console));
    if (await app.DiagnosticsAsync() is [_, ..] diagnostics) throw new InvalidOperationException("Workbench reported diagnostics: " + string.Join("; ", diagnostics));
    Console.WriteLine("PASS: Workbench native resize border pixels, File dropdown, editing, session save, tabs, search, palettes and editor focus, terminal and its scrolling, notes, demo output, empty editor, narrow layout, and no diagnostics");
    return 0;
}
catch (Exception e)
{
    await File.WriteAllBytesAsync("artifacts/workbench-failure.png", await app.ScreenshotAsync());
    Console.WriteLine("FAIL: " + e.Message);
    Console.WriteLine(await app.EvalAsync("JSON.stringify({viewport:[innerWidth,innerHeight],document:[document.documentElement.scrollWidth,document.documentElement.scrollHeight],body:[document.body.scrollWidth,document.body.scrollHeight],overflow:[...document.querySelectorAll('body *')].filter(e=>{const r=e.getBoundingClientRect();return r.right>innerWidth+1||r.bottom>innerHeight+1;}).slice(0,12).map(e=>[e.className,e.getBoundingClientRect().toJSON()])})"));
    foreach (var line in app.Console) Console.WriteLine(line);
    return 1;
}
