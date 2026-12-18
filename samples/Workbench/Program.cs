using Helix;

namespace Workbench;

internal static class Program
{
    [STAThread]
    private static void Main() => App.CreateWindow().Run();
}

internal sealed class Document(string path, string language, string text)
{
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Language { get; } = language;
    public string Text { get; set; } = text;
    public string SavedText { get; set; } = text;
    public bool Dirty => Text != SavedText;
}

internal sealed class Workspace
{
    public List<Document> Documents { get; } =
    [
        new("src/Program.cs", "C#", """
            using Helix;
            using Northstar.Views;

            namespace Northstar;

            // A little space for your next big idea.
            internal static class Program
            {
                [STAThread]
                private static void Main()
                {
                    var state = new AppState
                    {
                        Project = "Northstar",
                        Message = "Hello, possibilities."
                    };

                    var window = new DesktopWindow(new WindowOptions
                    {
                        Title = "Northstar",
                        Width = 1100,
                        Height = 720,
                        BackgroundColor = 0xFF171B20,
                        EmbeddedAssets = typeof(Program).Assembly
                    }, () => new Main { State = state }.RenderAsync());

                    window.On("explore", _ => state.Count++);
                    window.Run();
                }
            }
            """ + "\n"),
        new("src/Views/Main.cshtml", "Razor", """
            @inherits Helix.RazorView
            @functions {
                public AppState State { get; init; } = new();
            }

            <main class="welcome">
                <span class="eyebrow">NORTHSTAR / YOUR WORKSPACE</span>
                <h1>@State.Message</h1>
                <p>Good things start with a little curiosity.</p>

                <button on:click="explore">
                    Explore something new
                </button>
            </main>
            """ + "\n"),
        new("src/AppState.cs", "C#", """
            namespace Northstar;

            internal sealed class AppState
            {
                public string Project { get; init; } = "Northstar";
                public string Message { get; set; } = "Hello, possibilities.";
                public int Count { get; set; }
            }
            """ + "\n"),
        new("assets/app.css", "CSS", """
            :root {
                color-scheme: dark;
                font-family: 'Segoe UI', sans-serif;
                background: #171b20;
                color: #dce4ec;
            }

            .welcome {
                max-width: 720px;
                margin: 80px auto;
                padding: 32px;
            }

            h1 { font-size: 48px; font-weight: 500; }
            .eyebrow { color: #8dd8bf; letter-spacing: .12em; }
            """ + "\n"),
        new("Northstar.csproj", "XML", """
            <Project Sdk="Microsoft.NET.Sdk.Razor">
              <PropertyGroup>
                <OutputType>WinExe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <PublishAot>true</PublishAot>
                <HelixEmbeddedAssets>assets</HelixEmbeddedAssets>
              </PropertyGroup>
            </Project>
            """ + "\n"),
        new("README.md", "Markdown", $"""
            # Northstar

            A small space for your next big idea.

            ## Getting started

            Open Program.cs, make a change, and save with {Desktop.KeyLabel("ctrl+s")}.
            Use {Desktop.KeyLabel("ctrl+p")} to jump between the bundled documents.
            Use {Desktop.KeyLabel("ctrl+shift+p")} to explore the command palette.

            ## About this workspace

            This is an interactive Helix workbench sample.
            Documents and saved snapshots live in memory only.
            The terminal demonstrates a few commands; it is not a shell.
            The right sidebar contains local workspace notes, not an AI service.
            """ + "\n")
    ];
    public List<string> OpenPaths { get; } = ["src/Program.cs", "src/Views/Main.cshtml", "assets/app.css"];
    public string? ActivePath { get; set; } = "src/Program.cs";
    public Document? Active => Documents.Find(d => d.Path == ActivePath);
    public HashSet<string> Collapsed { get; } = [];
    public bool Sidebar { get; set; } = true;
    public bool Notes { get; set; } = true;
    public bool Panel { get; set; } = true;
    public string View { get; set; } = "explorer";
    public string PanelTab { get; set; } = "terminal";
    public string Query { get; set; } = "";
    public string? Palette { get; set; }
    public string PaletteQuery { get; set; } = "";
    public string Status { get; set; } = "Workspace ready";
    public List<string> Terminal { get; } = ["Helix Workbench · local demo terminal", "Type help for the available commands.", ""];
    public List<string> NotesList { get; } = ["Keep the first version small.", "Make room for a little curiosity."];
    public IEnumerable<Document> Matches => Documents.Where(d => Query.Length > 0 &&
        (d.Text.Contains(Query, StringComparison.OrdinalIgnoreCase) || d.Path.Contains(Query, StringComparison.OrdinalIgnoreCase)));
    public void Open(string path)
    {
        if (!Documents.Exists(d => d.Path == path)) return;
        if (!OpenPaths.Contains(path)) OpenPaths.Add(path);
        ActivePath = path;
        Palette = null;
    }
    public void Close(string path)
    {
        OpenPaths.Remove(path);
        if (ActivePath == path) ActivePath = OpenPaths.LastOrDefault();
        Status = "Closed tab · edits stay in this session";
    }
    public void Save()
    {
        if (Active is not { } doc) return;
        doc.SavedText = doc.Text;
        Status = $"Saved {doc.Name} · session only";
    }
    public void RunDemo()
    {
        Panel = true;
        PanelTab = "output";
        Status = "Demo completed";
    }
    public void Command(string command)
    {
        Terminal.Add($"northstar > {command}");
        var result = command.Trim().ToLowerInvariant() switch
        {
            "help" => "help  ·  ls  ·  clear  ·  dotnet run (demo)",
            // ConvertAll, not LINQ Select: Select over a reference type brings the runtime type loader (about 100 KB) into the app.
            "ls" => string.Join("   ", Documents.ConvertAll(d => d.Name)),
            "dotnet run" => "[demo] Hello, possibilities. No process was started.",
            "clear" => "",
            "" => "",
            _ => "Demo terminal: use help to see the supported commands."
        };
        if (command.Trim().Equals("clear", StringComparison.OrdinalIgnoreCase)) Terminal.Clear();
        else if (result.Length > 0) Terminal.Add(result);
        if (Terminal.Count > 80) Terminal.RemoveRange(0, Terminal.Count - 80);
    }
}

internal static class App
{
    public static DesktopWindow CreateWindow()
    {
        var state = new Workspace();
        var window = new DesktopWindow(new WindowOptions
        {
            Title = "Helix Workbench · Northstar",
            Width = 1440, Height = 940, MinimumWidth = 800, MinimumHeight = 560,
            BackgroundColor = 0xFF15191E,
            EmbeddedAssets = typeof(App).Assembly
        }, () => new Views.Main { State = state }.RenderAsync());
        // Closing the palette returns focus to the editor; the terminal follows its newest line whenever it is shown.
        void FocusEditor() { if (state.Active is not null) window.AfterRender.Focus("code-editor"); }
        void ShowTerminalEnd() { if (state.Panel && state.PanelTab == "terminal") window.AfterRender.ScrollToEnd("terminal-body"); }
        window.On("open", e => { var fromPalette = state.Palette is not null; state.Open(e["path"]); if (fromPalette) FocusEditor(); });
        window.On("close", e => state.Close(e["path"]));
        window.On("closeActive", _ => { if (state.ActivePath is { } path) state.Close(path); });
        window.On("folder", e => { if (!state.Collapsed.Add(e["path"])) state.Collapsed.Remove(e["path"]); });
        window.On("edit", e => { if (state.Documents.Find(d => d.Path == e["path"]) is { } doc) doc.Text = e["text"]; });
        window.On("save", _ => state.Save());
        window.On("run", _ => state.RunDemo());
        window.On("sidebar", _ => state.Sidebar = !state.Sidebar);
        window.On("notes", _ => state.Notes = !state.Notes);
        window.On("panel", _ => { state.Panel = !state.Panel; ShowTerminalEnd(); });
        window.On("view", e => { state.View = e["view"]; state.Sidebar = true; });
        window.On("panelTab", e => { state.PanelTab = e["tab"]; ShowTerminalEnd(); });
        window.Bind("search", (string value) => state.Query = value);
        window.Bind("paletteQuery", (string value) => state.PaletteQuery = value);
        window.On("palette", e =>
        {
            state.Palette = e["mode"] == "commands" || e.Shift ? "commands" : "files";
            state.PaletteQuery = "";
            window.AfterRender.Focus("palette-query");
        });
        window.On("dismiss", _ =>
        {
            if (state.Palette is null) return;
            state.Palette = null;
            FocusEditor();
        });
        window.On("choose", e =>
        {
            state.Palette = null;
            switch (e["command"])
            {
                case "save": state.Save(); break;
                case "panel": state.Panel = !state.Panel; ShowTerminalEnd(); break;
                case "sidebar": state.Sidebar = !state.Sidebar; break;
                case "notes": state.Notes = !state.Notes; break;
                case "run": state.RunDemo(); break;
            }
            FocusEditor();
        });
        window.On("terminal", e => { state.Command(e["command"]); ShowTerminalEnd(); });
        window.On("clearTerminal", _ => state.Terminal.Clear());
        window.On("addNote", e => { if (!string.IsNullOrWhiteSpace(e["note"])) state.NotesList.Add(e["note"].Trim()); });
        return window;
    }
}
