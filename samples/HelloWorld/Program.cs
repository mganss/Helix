using Helix;

namespace HelloWorld;

public sealed class AppState
{
    public string Name { get; set; } = "world";
    public int Count { get; set; }
    public bool Shout { get; set; }
    public bool Busy { get; set; }
    public List<string> Recent { get; } = [];
    /// <summary>The system draws the title bar (--system-frame); otherwise the page draws its own.</summary>
    public bool SystemFrame { get; init; }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args) => App.CreateWindow(new AppState { SystemFrame = args.Contains("--system-frame") }).Run();
}

/// <summary>Builds the window and its handlers. Tests call this too, with HelixTestSession instead of Run.</summary>
public static class App
{
    public static DesktopWindow CreateWindow(AppState state)
    {
        var window = new DesktopWindow(new WindowOptions
        {
            Title = "Helix · Hello, world",
            BackgroundColor = 0xFF11151C,
            SystemFrame = state.SystemFrame,
            EmbeddedAssets = typeof(App).Assembly // assets/app.css
        }, () => new Views.Main { State = state }.RenderAsync());

        window.Bind("name", (string value) => state.Name = value);
        window.Bind("shout", (bool value) => state.Shout = value);
        window.On("greet", _ =>
        {
            if (state.Name.Length == 0) return;
            state.Recent.Remove(state.Name);
            state.Recent.Insert(0, state.Name);
            if (state.Recent.Count > 5) state.Recent.RemoveAt(5);
        });
        window.On("pick", e => state.Name = e["name"]);           // on:click with data-value-name
        window.On("forget", e => state.Recent.Remove(e["name"]));  // on:contextmenu
        window.On("clear", _ => state.Name = "");                  // on:keydown.escape
        window.On("increment", async (e, token) =>
        {
            state.Busy = true;
            try
            {
                await window.RefreshAsync();    // Show progress while the action runs.
                await Task.Delay(1000, token);  // Real async work resumes on the window thread.
                state.Count++;
            }
            finally { state.Busy = false; }     // The Stop button (formaction="cancel/increment") cancels the token.
        });
        return window;
    }
}
