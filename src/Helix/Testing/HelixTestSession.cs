using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Helix.Testing;

/// <summary>Runs a <see cref="DesktopWindow"/>'s bindings, actions, rendering and signals without a native window, so views and
/// handlers can be tested in an ordinary test project. Each call waits until the action and its render have finished.
/// Continuations run on the calling thread, in order. Native features (dialogs, menus, tray, window state) are not available;
/// notifications, print requests, drags and find in page are recorded in <see cref="Notifications"/>, <see cref="Prints"/>,
/// <see cref="Drags"/> and <see cref="Finds"/> instead.</summary>
/// <example><code>
/// var session = HelixTestSession.Start(App.CreateWindow(state));
/// session.Bind("name", "Ada");
/// session.Invoke("greet");
/// Assert.Contains("Hello, Ada.", session.Html);
/// </code></example>
public sealed partial class HelixTestSession
{
    private readonly DesktopWindow window;
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];
    private readonly Dictionary<long, string?> replies = [];
    private readonly Dictionary<string, JsonElement> signals = new(StringComparer.Ordinal);
    private readonly List<Exception> errors = [];
    private readonly List<HelixDiagnostic> diagnostics = [];
    private readonly List<RenderEffect> effects = [];
    private readonly List<Notification> notifications = [];
    private readonly List<PrintRequest> prints = [];
    private readonly List<DragRequest> drags = [];
    private readonly List<FindRequest> finds = [];
    private readonly Context context;
    private long next;
    private bool stale;
    private string html;

    private HelixTestSession(DesktopWindow window)
    {
        this.window = window;
        context = new Context(this);
        window.UnhandledException += errors.Add;
        window.Diagnostic += diagnostics.Add;
        html = "";
        html = OnContext(() => window.StartHeadless(this));
        Send("ready", "", "null", null);
        OnContext(() => { Audit(html); return 0; });
    }

    /// <summary>Starts the window's page in a test session. Register bindings and actions on the window first.</summary>
    public static HelixTestSession Start(DesktopWindow window) => new(window);

    /// <summary>The page as last rendered. After region-only updates, the whole page is rendered again on read.</summary>
    public string Html
    {
        get
        {
            if (stale) { html = OnContext(() => Wait(window.RenderPageForTestAsync())); stale = false; }
            return html;
        }
    }
    /// <summary>The latest value of each signal set with <see cref="DesktopWindow.Signal(string, double)"/>.</summary>
    public IReadOnlyDictionary<string, JsonElement> Signals => signals;
    /// <summary>Exceptions reported by the window (also raised through its UnhandledException event).</summary>
    public IReadOnlyList<Exception> Errors => errors;
    /// <summary>Wiring mistakes the window reported: unknown actions in rendered markup (<c>on:</c>, form <c>action</c>,
    /// <c>formaction</c>), unknown actions invoked, and unknown regions. The page's other checks need a real window.</summary>
    public IReadOnlyList<HelixDiagnostic> Diagnostics => diagnostics;
    /// <summary>Effects queued with <see cref="DesktopWindow.AfterRender"/>, in the order the page would apply them. Recorded only:
    /// there is no DOM to focus or scroll, and a missing element is not detected.</summary>
    public IReadOnlyList<RenderEffect> Effects => effects;
    /// <summary>Notifications the window showed and has not removed, oldest first. A tag replaces the earlier notification, as in
    /// Windows, and <see cref="DesktopWindow.UpdateNotification"/> changes the recorded progress.</summary>
    public IReadOnlyList<Notification> Notifications => notifications;
    /// <summary>Print dialogs, printing and PDF output the window asked for, oldest first. Nothing is printed and no file is written.</summary>
    public IReadOnlyList<PrintRequest> Prints => prints;
    /// <summary>Drags the window started with <see cref="DesktopWindow.StartDragAsync"/>, oldest first.</summary>
    public IReadOnlyList<DragRequest> Drags => drags;
    /// <summary>What a drop target does with the next drags, as far as they allow it; <see cref="DragEffect.None"/> by default.</summary>
    public DragEffect DragResult { get; set; }
    /// <summary>Searches, steps and stops the window asked for with <see cref="DesktopWindow.FindAsync"/>, <see cref="DesktopWindow.FindNext"/>,
    /// <see cref="DesktopWindow.FindPrevious"/> and <see cref="DesktopWindow.StopFind"/>, oldest first. The page is not searched.</summary>
    public IReadOnlyList<FindRequest> Finds => finds;
    /// <summary>The match count the next <see cref="DesktopWindow.FindAsync"/> calls return; 0 by default.</summary>
    public int FindMatches { get; set; }

    /// <summary>Types a value into a bound field, as the page would send it: committed, whatever the binding's update mode.</summary>
    public void Bind(string name, string value) => Send("bind", name, JsonSerializer.Serialize(value, HelixTestJson.Default.String), null);
    /// <summary>Checks or unchecks a bound checkbox, as the page would send it.</summary>
    public void Bind(string name, bool value) => Send("bind", name, value ? "true" : "false", null);
    /// <summary>Sets a bound number field or slider, as the page would send it.</summary>
    public void Bind(string name, double value) => Send("bind", name, value.ToString("R", System.Globalization.CultureInfo.InvariantCulture), null);
    /// <summary>Selects options of a bound <c>&lt;select multiple&gt;</c>.</summary>
    public void Bind(string name, string[] values) =>
        Send("bind", name, "[" + string.Join(",", values.Select(v => JsonSerializer.Serialize(v, HelixTestJson.Default.String))) + "]", null);

    /// <summary>Triggers an action as an <c>on:</c> attribute would, with data attributes, event type and optional field state.</summary>
    public void Invoke(string action, IReadOnlyDictionary<string, string>? values = null, string type = "click",
        string? value = null, bool? isChecked = null) =>
        Send("invoke", action, Values(values), EventDetail(type, value, isChecked));
    /// <summary>Triggers an action like <see cref="Invoke"/> but returns at once, so a test can overlap invocations (a second
    /// search before the first finishes). Later calls and <see cref="WaitUntil"/> run it on; a failure lands in <see cref="Errors"/>.</summary>
    public void BeginInvoke(string action, IReadOnlyDictionary<string, string>? values = null, string type = "click",
        string? value = null, bool? isChecked = null) =>
        Dispatch("invoke", action, Values(values), EventDetail(type, value, isChecked));
    /// <summary>Submits a form whose action (or a button's formaction) is <paramref name="action"/>, with its fields.</summary>
    public void Submit(string action, IReadOnlyDictionary<string, string>? fields = null) =>
        Send("invoke", action, Values(fields), "{\"type\":\"submit\"}");

    /// <summary>Clicks a notification, or with <paramref name="buttonId"/> one of its buttons, with text typed into its text box,
    /// and waits for the render after <see cref="DesktopWindow.NotificationActivated"/>.</summary>
    public void ActivateNotification(Notification notification, string? buttonId = null, IReadOnlyDictionary<string, string>? input = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (buttonId is not null && !notification.Buttons.Any(b => b.Id == buttonId))
            throw new ArgumentException($"The notification has no button '{buttonId}'.", nameof(buttonId));
        var args = new NotificationActivatedEventArgs(notification.Arguments ?? "", buttonId, new Dictionary<string, string>(input ?? new Dictionary<string, string>(), StringComparer.Ordinal));
        var rendered = OnContext(() => window.ActivateNotificationForTest(args));
        Pump(() => rendered.IsCompleted, TimeSpan.FromSeconds(30), "the render after a notification click");
    }

    /// <summary>Raises <see cref="DesktopWindow.PowerChanged"/> and waits for the render after it.</summary>
    public void ChangePower(PowerChange change) => RunEvent(() => window.ChangePowerForTest(change), "the render after a power change");
    /// <summary>Raises <see cref="DesktopWindow.SessionChanged"/> and waits for the render after it.</summary>
    public void ChangeSession(SessionChange change) => RunEvent(() => window.ChangeSessionForTest(change), "the render after a session change");
    /// <summary>Raises <see cref="DesktopWindow.FindChanged"/>, as a step through the matches would, and waits for the render after it.</summary>
    public void ChangeFind(FindStatus status) => RunEvent(() => window.ChangeFindForTest(status), "the render after a find change");
    /// <summary>Chooses an entry of <see cref="DesktopWindow.Menu"/>, as a click or its shortcut would, and waits for the render after
    /// <see cref="DesktopWindow.MenuItemClicked"/>. Throws when the bar has no such enabled entry.</summary>
    public void ChooseMenuItem(string id)
    {
        static bool Enabled(IReadOnlyList<MenuItem>? items, string id) =>
            items is not null && items.Any(item => item.Enabled && (item.Items is { } children ? Enabled(children, id) : !item.IsSeparator && item.Id == id));
        if (!Enabled(window.Menu, id)) throw new ArgumentException($"The menu bar has no enabled entry '{id}'.", nameof(id));
        RunEvent(() => window.ChooseMenuItemForTest(id), "the render after a menu choice");
    }
    /// <summary>Raises <see cref="DesktopWindow.SessionEnding"/>, then <see cref="DesktopWindow.Closing"/>, and closes the window, as
    /// logoff and shutdown do.</summary>
    public void EndSession(SessionEndReason reason = SessionEndReason.Shutdown) => OnContext(() => { window.EndSessionForTest(reason); return 0; });
    private void RunEvent(Func<Task> raise, string what)
    {
        var rendered = OnContext(raise);
        Pump(() => rendered.IsCompleted, TimeSpan.FromSeconds(30), what);
    }

    /// <summary>Runs queued continuations until <paramref name="condition"/> holds, for work that finishes after a call returns
    /// (a background task that calls RefreshAsync or Signal, for example).</summary>
    public void WaitUntil(Func<bool> condition, TimeSpan? timeout = null) => Pump(condition, timeout ?? TimeSpan.FromSeconds(10), "the condition");

    private static string EventDetail(string type, string? value, bool? isChecked)
    {
        var detail = new JsonOutput();
        detail.WriteStartObject();
        detail.WriteString("type", type);
        if (value is not null) detail.WriteString("value", value);
        if (isChecked is bool check) detail.WriteBoolean("checked", check);
        detail.WriteEndObject();
        return detail.ToString();
    }

    private static string Values(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0) return "{}";
        var json = new StringBuilder("{");
        foreach (var (key, value) in values)
        {
            if (json.Length > 1) json.Append(',');
            json.Append(JsonSerializer.Serialize(key, HelixTestJson.Default.String)).Append(':').Append(JsonSerializer.Serialize(value, HelixTestJson.Default.String));
        }
        return json.Append('}').ToString();
    }

    private void Send(string kind, string name, string value, string? detail)
    {
        var id = Dispatch(kind, name, value, detail);
        Pump(() => replies.ContainsKey(id), TimeSpan.FromSeconds(30), kind + " " + name);
        if (replies[id] is { } error) throw new InvalidOperationException($"{kind} '{name}' failed: {error}", errors.LastOrDefault());
    }

    private long Dispatch(string kind, string name, string value, string? detail)
    {
        var id = ++next;
        var message = $"{{\"id\":{id},\"kind\":\"{kind}\",\"name\":{JsonSerializer.Serialize(name, HelixTestJson.Default.String)},\"value\":{value}" + (detail is null ? "}" : $",\"event\":{detail}}}");
        OnContext(() => { window.Accept(message); return 0; });
        return id;
    }

    private void Pump(Func<bool> done, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        OnContext(() =>
        {
            while (!done())
            {
                if (queue.TryTake(out var item, 20, CancellationToken.None)) item.Callback(item.State); // Times out instead: the deadline ends the wait.
                else if (DateTime.UtcNow > deadline) throw new TimeoutException($"Timed out waiting for {what}.");
            }
            // Let work that the reply released (continuations after the render) finish too.
            while (queue.TryTake(out var item)) item.Callback(item.State);
            return 0;
        });
    }
    private T Wait<T>(Task<T> task)
    {
        Pump(() => task.IsCompleted, TimeSpan.FromSeconds(30), "a render");
        return task.GetAwaiter().GetResult();
    }
    internal T OnContext<T>(Func<T> action)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try { return action(); } finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    internal void Post(SendOrPostCallback callback, object? state) => queue.Add((callback, state), CancellationToken.None);
    internal void ShowNotification(Notification notification)
    {
        if (notification.Tag is { } tag) notifications.RemoveAll(n => n.Tag == tag);
        notifications.Add(notification);
    }
    internal bool UpdateNotification(string tag, NotificationProgress progress)
    {
        var index = notifications.FindIndex(n => n.Tag == tag);
        if (index < 0) return false;
        notifications[index] = notifications[index] with { Progress = progress };
        return true;
    }
    internal void RemoveNotification(string tag) => notifications.RemoveAll(n => n.Tag == tag);
    internal void ClearNotifications() => notifications.Clear();
    internal void Print(PrintRequest request) => prints.Add(request);
    internal void Drag(DragRequest request) => drags.Add(request);
    internal void Find(FindRequest request) => finds.Add(request);
    // Messages the window would send to the page.
    internal void Receive(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        switch (root.GetProperty("kind").GetString())
        {
            case "render": html = root.GetProperty("html").GetString() ?? ""; stale = false; Audit(html); break;
            case "region": stale = true; Audit(root.GetProperty("html").GetString() ?? ""); break;
            case "reply":
                replies[root.GetProperty("id").GetInt64()] = root.TryGetProperty("error", out var error) ? error.GetString() : null;
                break;
            case "signals":
                foreach (var signal in root.GetProperty("values").EnumerateObject()) signals[signal.Name] = signal.Value.Clone();
                break;
            case "effects":
                foreach (var effect in root.GetProperty("effects").EnumerateArray())
                    effects.Add(new(effect.GetProperty("kind").GetString() switch { "Focus" => RenderEffectKind.Focus, "ScrollIntoView" => RenderEffectKind.ScrollIntoView, _ => RenderEffectKind.ScrollToEnd },
                        effect.GetProperty("element").GetString() ?? ""));
                break;
        }
    }

    // The bridge's unknown-action check, on markup instead of the DOM.
    private void Audit(string markup)
    {
        foreach (Match tag in Tags().Matches(markup))
        {
            var element = tag.Groups["tag"].Value.ToLowerInvariant();
            foreach (Match attribute in Attributes().Matches(tag.Groups["attributes"].Value))
            {
                var name = attribute.Groups["name"].Value.ToLowerInvariant();
                if ((name == "action" && element != "form") || (name == "formaction" && element is not ("button" or "input"))) continue;
                var action = System.Net.WebUtility.HtmlDecode(attribute.Groups["value"].Value);
                if (action.Length > 0 && !window.IsKnownAction(action)) window.Diagnose(DesktopWindow.UnknownAction(action));
            }
        }
    }
    [GeneratedRegex("""<(?<tag>[a-zA-Z][\w-]*)(?<attributes>(?:[^>"']|"[^"]*"|'[^']*')*)>""")]
    private static partial Regex Tags();
    [GeneratedRegex("""\s(?<name>on:[^\s=/>]+|action|formaction)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'>]+))""", RegexOptions.IgnoreCase)]
    private static partial Regex Attributes();

    private sealed class Context(HelixTestSession session) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => session.Post(d, state);
        public override SynchronizationContext CreateCopy() => this;
    }
}

/// <summary>A print request recorded by <see cref="HelixTestSession.Prints"/>. <see cref="Path"/> is the full path of a PDF.</summary>
public sealed record PrintRequest(PrintKind Kind, string? Path, PrintOptions? Options);

/// <summary>Which print method a <see cref="PrintRequest"/> records.</summary>
public enum PrintKind
{
    /// <summary><see cref="DesktopWindow.ShowPrintDialogAsync"/>: the print dialog with a preview.</summary>
    Dialog,
    /// <summary><see cref="DesktopWindow.ShowPrintDialogAsync"/> with <c>system: true</c>: the system's print dialog.</summary>
    SystemDialog,
    /// <summary><see cref="DesktopWindow.PrintAsync"/>: printing without a dialog.</summary>
    Printer,
    /// <summary><see cref="DesktopWindow.PrintToPdfAsync"/>: saving a PDF file.</summary>
    Pdf,
}

/// <summary>A drag recorded by <see cref="HelixTestSession.Drags"/>: the files' full paths and the effects the window allowed.</summary>
public sealed record DragRequest(IReadOnlyList<string> Paths, DragEffect Allowed);

/// <summary>A find in page request recorded by <see cref="HelixTestSession.Finds"/>; <see cref="Text"/> and <see cref="Options"/>
/// are set for <see cref="FindKind.Find"/> only.</summary>
public sealed record FindRequest(FindKind Kind, string? Text, FindOptions? Options);

/// <summary>Which find in page method a <see cref="FindRequest"/> records.</summary>
public enum FindKind
{
    /// <summary><see cref="DesktopWindow.FindAsync"/>: a new search.</summary>
    Find,
    /// <summary><see cref="DesktopWindow.FindNext"/>: the next match.</summary>
    Next,
    /// <summary><see cref="DesktopWindow.FindPrevious"/>: the previous match.</summary>
    Previous,
    /// <summary><see cref="DesktopWindow.StopFind"/>: the search ended.</summary>
    Stop,
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class HelixTestJson : System.Text.Json.Serialization.JsonSerializerContext;
