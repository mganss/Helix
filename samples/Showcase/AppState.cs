using Helix;

namespace Showcase;

/// <summary>One line of the activity log.</summary>
public sealed record LogEntry(DateTime Time, string Category, string Text);

/// <summary>A row of the virtual list.</summary>
public sealed record FileRow(int Id, string Name, string Kind, long Size, DateTime Modified);

/// <summary>Everything the views show. Handlers change it; views only read it.</summary>
public sealed class AppState
{
    public string Section { get; set; } = "inputs";
    public int PageRenders { get; set; }
    public List<LogEntry> Log { get; } = [];

    public void Write(string category, string text)
    {
        Log.Add(new(DateTime.Now, category, text));
        if (Log.Count > 200) Log.RemoveAt(0);
    }

    // Bindings and events
    public string Name { get; set; } = "Ada Lovelace";
    public bool Pro { get; set; } = true;
    public string Size { get; set; } = "m";
    public string Plan { get; set; } = "team";
    public string[] Tags { get; set; } = ["razor", "native"];
    public int Seats { get; set; } = 3;
    public double Volume { get; set; } = 40;
    public string Email { get; set; } = "";
    public string? EmailError { get; set; }
    public HelixEvent? PadEvent { get; set; }
    public HelixEvent? KeyEvent { get; set; }
    public string KeysText { get; set; } = "";
    public string BurstText { get; set; } = "";
    public int RawInputs { get; set; }
    public int DebouncedInputs { get; set; }
    public int ThrottledInputs { get; set; }
    public string Note { get; set; } = "";
    public List<string> Notes { get; } = [];

    public decimal Price => Seats * (Plan switch { "solo" => 0m, "team" => 8m, _ => 21m }) * (Pro ? 1.5m : 1m);

    // Actions
    public bool ImportRunning { get; set; }
    public double ImportProgress { get; set; }
    public string ImportStatus { get; set; } = "Idle";
    public bool Saving { get; set; }
    public int Saves { get; set; }
    public string QueryText { get; set; } = "";
    public string Query { get; set; } = "";
    public IReadOnlyList<string> Results { get; set; } = [];
    public int SearchesStarted;
    public int SearchesApplied { get; set; }
    public List<string> Chat { get; } = ["Welcome! Messages appear at the bottom, and the list scrolls to them."];

    // Rendering
    public int RegionRenders { get; set; }
    public DateTime PageStamp { get; set; } = DateTime.Now;
    public DateTime RegionStamp { get; set; } = DateTime.Now;
    public bool Live { get; set; }
    public string Filter { get; set; } = "";
    // Lazy: every view has a default AppState, which shouldn't build 100,000 rows.
    public List<FileRow> Rows => rows ??= CreateRows(100_000);
    List<FileRow>? rows;
    public IReadOnlyList<FileRow> FilteredRows { get; set; } = [];
    public bool DialogOpen { get; set; }
    public string DialogAnswer { get; set; } = "";
    public bool ShowBroken { get; set; }
    public List<string> Planets { get; } = ["Mercury", "Venus", "Earth", "Mars", "Jupiter"];

    // Window
    public string WindowTitle { get; set; } = "Helix Showcase";
    public bool Topmost { get; set; }
    public double Zoom { get; set; } = 1;
    public int OpenWindows { get; set; }
    public string? DialogResult { get; set; }

    // Desktop
    public bool HasTray { get; set; }
    public bool HasHotKey { get; set; }
    public int Badge { get; set; }
    public bool Pinned { get; set; }
    public string? LastPath { get; set; }

    // Files and data
    public List<string> Dropped { get; } = [];
    public string ClipText { get; set; } = "Copied from Helix ✓";
    public string? PastedText { get; set; }
    public string? PastedHtml { get; set; }
    public string[]? PastedFiles { get; set; }
    public byte[]? PastedImage { get; set; }
    public int PasteCount { get; set; }
    public string FindText { get; set; } = "file";
    public bool FindBar { get; set; }
    public FindStatus? Find { get; set; }

    // System
    public bool KeepAwake { get; set; }
    public bool Tracing { get; set; }
    public List<HelixTraceEntry> Traces { get; } = [];

    static List<FileRow> CreateRows(int count)
    {
        string[] words = ["alpha", "bravo", "cedar", "delta", "ember", "fjord", "garnet", "harbor", "indigo", "juniper", "kestrel", "lumen", "meadow", "nimbus", "orbit", "prism"];
        string[] kinds = ["Document", "Image", "Archive", "Spreadsheet", "Audio"];
        string[] extensions = [".md", ".png", ".zip", ".xlsx", ".flac"];
        var random = new Random(7);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local);
        var rows = new List<FileRow>(count);
        for (var i = 0; i < count; i++)
        {
            var kind = random.Next(kinds.Length);
            rows.Add(new(i + 1, $"{words[random.Next(words.Length)]}-{words[random.Next(words.Length)]}-{i + 1}{extensions[kind]}", kinds[kind],
                random.NextInt64(200, 900_000_000), start.AddMinutes(random.Next(0, 460_000))));
        }
        return rows;
    }
}
