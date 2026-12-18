using System.Text.Json;
using Helix;

namespace Showcase;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Later launches, and helix-showcase: links while the app runs, reach the first window's SecondInstance event.
        if (!SingleInstance.Claim(args: args)) return;
        var state = new AppState();
        if (args.Length > 0) state.Write("system", "Started with " + string.Join(" ", args));
        App.CreateWindow(state).Run();
    }
}

/// <summary>Builds the main window and registers every binding and handler. Tests can call it with HelixTestSession.</summary>
public static partial class App
{
    public const string Protocol = "helix-showcase";

    public static DesktopWindow CreateWindow(AppState state)
    {
        state.FilteredRows = state.Rows;
        var window = new DesktopWindow(new WindowOptions
        {
            Title = state.WindowTitle,
            Width = 1320,
            Height = 860,
            MinimumWidth = 1040,
            MinimumHeight = 640,
            BackgroundColor = 0xFFF4F6F9,
            DarkBackgroundColor = 0xFF101318,
            PlacementKey = "main",
            EmbeddedAssets = typeof(App).Assembly,
        }, () =>
        {
            state.PageRenders++;
            state.PageStamp = DateTime.Now;
            return new Views.Main { State = state }.RenderAsync();
        });

        RegisterShell(window, state);
        RegisterInputs(window, state);
        RegisterActions(window, state);
        RegisterRendering(window, state);
        RegisterWindows(window, state);
        RegisterDesktop(window, state);
        RegisterFiles(window, state);
        RegisterSystem(window, state);
        StartTicker(window, state);
        return window;
    }

    static void RegisterShell(DesktopWindow window, AppState state)
    {
        var features = JsonSerializer.SerializeToUtf8Bytes(Features.All, ShowcaseJson.Default.DictionaryStringFeature);
        window.MapResources("api/", path => path == "features.json" ? ResourceResponse.Bytes(features, "application/json") : null);
        window.MapResources("avatar/", path => ResourceResponse.Text(Avatar.Svg(Path.GetFileNameWithoutExtension(path)), "image/svg+xml"));

        window.On("nav", e =>
        {
            state.Section = Sections.Get(e["section"]).Id;
            window.AfterRender.ScrollIntoView("content-top");
        });
        window.On("clearLog", _ => state.Log.Clear(), refresh: "log");
        window.On("openFind", _ =>
        {
            state.Section = "files";
            window.AfterRender.Focus("find-text");
        });

        // Window events render the page after their handlers, so these entries show at once.
        window.UnhandledException += ex => { state.Write("error", ex.Message); _ = window.RefreshAsync("log"); };
        window.Diagnostic += d => { state.Write("diagnostic", $"{d.Code}: {d.Message}"); _ = window.RefreshAsync("log"); };
        window.LinkOpening += e => state.Write("shell", "Opening " + e.Uri);
        window.ThemeChanged += theme => state.Write("system", $"Theme changed: {theme.Name}, accent {theme.AccentColor}");
        window.SecondInstance += args =>
        {
            state.Write("system", args.Length == 0 ? "A second copy started and handed over" : "Second instance: " + string.Join(" ", args));
            if (window.State == WindowState.Minimized) window.Restore();
        };
        window.PowerChanged += change => state.Write("power", "Power: " + change);
        window.SessionChanged += change => state.Write("power", "Session: " + change);
        window.SessionEnding += reason => state.Write("power", "Session ending: " + reason);
        window.NotificationActivated += e =>
        {
            var reply = e.Input.GetValueOrDefault("reply");
            state.Write("toast", $"Toast clicked: button {e.ButtonId ?? "(the toast)"}{(string.IsNullOrEmpty(reply) ? "" : $", reply “{reply}”")}");
            window.Activate();
        };
        window.FindChanged += status => state.Find = status;
    }

    static void RegisterInputs(DesktopWindow window, AppState state)
    {
        window.Bind("name", (string v) => state.Name = v);
        window.Bind("plan", (string v) => state.Plan = v);
        window.Bind("seats", (int v) => state.Seats = Math.Clamp(v, 1, 500));
        window.Bind("size", (string v) => state.Size = v);
        window.Bind("pro", (bool v) => state.Pro = v);
        window.Bind("tags", (string[] v) => state.Tags = v);

        // Many values a second while dragging: update the model and a signal, but don't render.
        window.Signal("volume", state.Volume);
        window.Signal("volumeLevel", state.Volume / 100);
        window.Bind("volume", (double v) =>
        {
            state.Volume = v;
            window.Signal("volume", v);
            window.Signal("volumeLevel", v / 100);
        }, refresh: Refresh.None);
        window.On("volumeCommitted", _ => state.Write("event", $"Volume committed at {state.Volume:0}"), refresh: "log");

        window.Bind("email", (string v) =>
        {
            state.Email = v.Trim();
            state.EmailError = state.Email.Length == 0 || IsEmail(state.Email) ? null : "That doesn’t look like an email address.";
        }, update: BindingUpdate.Change);

        window.On("pad", e => state.PadEvent = e);
        window.Bind("keys", (string v) => state.KeysText = v, refresh: Refresh.None);   // renders keep the typed text
        window.On("key", e => state.KeyEvent = e);
        window.On("addNote", e =>
        {
            if (string.IsNullOrWhiteSpace(e.Value)) return;
            state.Notes.Insert(0, e.Value.Trim());
            if (state.Notes.Count > 3) state.Notes.RemoveAt(3);
        });

        window.Bind("burst", (string v) => state.BurstText = v, refresh: Refresh.None);
        // These regions exist only on their own section, so the handlers refresh them by name instead of with refresh:
        // (a refresh: region that the page doesn't show is reported as a diagnostic).
        void Count(string name, Action change) => window.On(name, e => { change(); _ = window.RefreshAsync("counters"); }, refresh: Refresh.None);
        Count("inputRaw", () => state.RawInputs++);
        Count("inputThrottled", () => state.ThrottledInputs++);
        Count("inputDebounced", () => state.DebouncedInputs++);
        Count("resetCounters", () => state.RawInputs = state.ThrottledInputs = state.DebouncedInputs = 0);
    }

    static bool IsEmail(string text)
    {
        var at = text.IndexOf('@');
        return at > 0 && at == text.LastIndexOf('@') && text.IndexOf('.', at) > at + 1 && !text.EndsWith('.') && !text.Contains(' ');
    }

    static void RegisterActions(DesktopWindow window, AppState state)
    {
        window.On("import", async (e, token) =>
        {
            state.ImportRunning = true;
            state.ImportProgress = 0;
            state.ImportStatus = "Starting…";
            try
            {
                await window.RefreshAsync("job");
                for (var i = 1; i <= 40; i++)
                {
                    await Task.Delay(110, token);
                    state.ImportProgress = i / 40.0;
                    state.ImportStatus = $"Importing file {i} of 40";
                    window.SetProgress(state.ImportProgress);
                    await window.RefreshAsync("job");
                }
                state.ImportStatus = "Imported 40 files";
                state.Write("action", "Import finished");
            }
            catch (OperationCanceledException)
            {
                state.ImportStatus = $"Stopped at {state.ImportProgress * 100:0}%";
                state.Write("action", "Import stopped");
            }
            finally
            {
                state.ImportRunning = false;
                window.SetProgress(null);
            }
        });

        window.On("save", async (e, token) =>
        {
            state.Saving = true;
            try
            {
                await window.RefreshAsync();
                await Task.Delay(1500, token);
                state.Saves++;
                state.Write("action", $"Draft saved (save {state.Saves})");
            }
            finally { state.Saving = false; }
        }, concurrency: ActionConcurrency.IgnoreWhileRunning);

        var names = state.Rows.Select(r => r.Name).ToArray();
        window.Bind("query", (string v) => state.QueryText = v, refresh: Refresh.None);
        window.OnLatest("search",
            async (e, token) =>
            {
                Interlocked.Increment(ref state.SearchesStarted);
                var query = (e.Value ?? "").Trim();
                await Task.Delay(Random.Shared.Next(50, 600), token);   // a slow service
                var results = query.Length == 0 ? [] : await Task.Run(() =>
                    names.Where(n => n.Contains(query, StringComparison.OrdinalIgnoreCase)).Take(10).ToArray(), token);
                return (Query: query, Results: results);
            },
            result =>
            {
                state.Query = result.Query;
                state.Results = result.Results;
                state.SearchesApplied++;
            });

        window.On("send", e =>
        {
            var text = e["message"].Trim();
            if (text.Length == 0) return;
            state.Chat.Add(text);
            window.AfterRender.ScrollToEnd("chat-list");
            window.AfterRender.Focus("message");
        });
        window.On("chatTop", _ => window.AfterRender.ScrollIntoView("chat-0"));
        window.On("fail", _ => throw new InvalidOperationException("The “fail” handler threw this on purpose."));
    }

    static void RegisterRendering(DesktopWindow window, AppState state)
    {
        window.On("stampPage", _ => { });
        window.On("stampRegion", e =>
        {
            state.RegionRenders++;
            state.RegionStamp = DateTime.Now;
            _ = window.RefreshAsync("stamp");
        }, refresh: Refresh.None);
        window.Bind("live", (bool v) => state.Live = v);
        window.Bind("filter", (string v) =>
        {
            state.Filter = v;
            var filter = v.Trim();
            state.FilteredRows = filter.Length == 0 ? state.Rows
                : state.Rows.Where(r => r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || r.Kind.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        });
        window.On("shuffle", _ => Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(state.Planets)));
        window.On("detailsToggled", e => state.Write("event", e.Open == true ? "Details opened" : "Details closed"));
        window.On("openDialog", _ => state.DialogOpen = true);
        window.On("dialogClosed", _ => state.DialogOpen = false);
        window.On("answerDialog", e =>
        {
            state.DialogAnswer = e["answer"];
            state.DialogOpen = false;
        });
        window.Bind("broken", (bool v) => state.ShowBroken = v);
    }

    // Signals from a background thread: the page applies the newest value at most once per frame, without rendering.
    static void StartTicker(DesktopWindow window, AppState state) => _ = Task.Run(async () =>
    {
        try
        {
            await window.Ready;
            var t = 0.0;
            while (!window.Closed.IsCancellationRequested)
            {
                window.Signal("clock", DateTime.Now.ToString("HH:mm:ss.f"));
                var bounds = window.Bounds;
                window.Signal("bounds", $"{bounds.Width} × {bounds.Height} at {bounds.X}, {bounds.Y}");
                window.Signal("idle", $"{Desktop.IdleTime.TotalSeconds:0.0} s");
                if (state.Live)
                {
                    t += 0.05;
                    var level = Math.Clamp(0.5 + 0.28 * Math.Sin(t * 1.7) + 0.16 * Math.Sin(t * 5.3) + (Random.Shared.NextDouble() - 0.5) * 0.08, 0, 1);
                    window.Signal("cpu", level);
                    window.Signal("cpuText", $"{level * 100:0}%");
                    window.Signal("cpuPercent", Math.Round(level * 100));
                    window.Signal("cpuHot", level > 0.8);
                }
                await Task.Delay(50, window.Closed);
            }
        }
        catch (OperationCanceledException) { }
    }, window.Closed);
}
