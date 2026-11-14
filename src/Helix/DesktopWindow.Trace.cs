using System.Diagnostics;
using System.Text.Json;

namespace Helix;

public sealed partial class DesktopWindow
{
    /// <summary>Opt-in timings, on the UI thread: one entry per action and binding invocation, render and effects application,
    /// correlated by <see cref="HelixTraceEntry.RenderId"/>. Render and effects entries arrive once the page reports its own time.
    /// Without a subscriber nothing is measured or kept.</summary>
    public event Action<HelixTraceEntry>? Trace;
    // helix.startTrace() in the page (helix-probe's tracestart step) also sends entries to the page's bounded buffer, until it reloads.
    private bool pageTrace;
    private long traceIds;
    // Render and effects entries waiting for the page's time. Exists only while tracing, and holds a bounded number.
    // Keyed by render ID, or by the negated invocation ID for effects (a long key keeps generic instantiations out of AOT apps).
    private Dictionary<long, HelixTraceEntry>? awaitingPage;
    private bool Tracing => Trace is not null || pageTrace;
    // For tests: how many invocations were traced, and whether entries are held for the page.
    internal (long Invocations, bool Buffered) TraceState => (traceIds, awaitingPage is not null);

    // One invocation's timestamps, allocated only while tracing. Outcome stays Failed unless the invocation gets further.
    private sealed class InvocationTrace(TraceKind kind, string name, long id)
    {
        internal readonly TraceKind Kind = kind;
        internal readonly string Name = name;
        internal readonly long Id = id;
        internal readonly long Arrived = Stopwatch.GetTimestamp();
        internal long Started, Handled, Rendered;
        internal long? RenderId;
        internal int Effects;
        internal TraceOutcome Outcome = TraceOutcome.Failed;
        internal void Start() => Started = Stopwatch.GetTimestamp();
        internal void Handle() => Handled = Stopwatch.GetTimestamp();
        internal void Render(int id) { Rendered = Stopwatch.GetTimestamp(); RenderId = id == 0 ? null : id; }
    }
    private InvocationTrace? BeginTrace(TraceKind kind, string name) => Tracing ? new(kind, name, ++traceIds) : null;

    private void EndTrace(InvocationTrace trace)
    {
        var now = Stopwatch.GetTimestamp();
        var started = trace.Started == 0 ? trace.Arrived : trace.Started;
        var handled = trace.Handled == 0 ? now : trace.Handled;
        EmitTrace(new HelixTraceEntry
        {
            Kind = trace.Kind, Id = trace.Id, Name = trace.Name, Outcome = trace.Outcome, Effects = trace.Effects,
            QueueTime = Stopwatch.GetElapsedTime(trace.Arrived, started), HandlerTime = Stopwatch.GetElapsedTime(started, handled),
            RenderId = trace.RenderId, RenderWait = trace.RenderId is null ? default : Stopwatch.GetElapsedTime(handled, trace.Rendered),
        });
    }

    // A render or effects message was posted with "trace", so the page will report its time; headless there is no page.
    private void AwaitPage(HelixTraceEntry entry)
    {
        if (headless is not null) { EmitTrace(entry); return; }
        // A page that never reports (it reloaded, or broke) must not grow the buffer: report the oldest without page time.
        if (awaitingPage?.Count >= 256) FlushAwaitingPage();
        (awaitingPage ??= [])[entry.Kind == TraceKind.Render ? entry.Id : -entry.Id] = entry;
    }
    private void FlushAwaitingPage()
    {
        if (awaitingPage is null) return;
        HelixTraceEntry[] entries = [.. awaitingPage.Values];
        awaitingPage = null;
        foreach (var entry in entries) EmitTrace(entry);
    }
    // {start: true} from helix.startTrace(), or the page's time for a render ({render: id, time}) or effects ({effects: id, time}), in ms.
    private void PageTrace(JsonElement value)
    {
        if (value.TryGetProperty("start", out _)) { pageTrace = true; return; }
        var key = value.TryGetProperty("render", out var render) ? render.GetInt64() : -value.GetProperty("effects").GetInt64();
        if (awaitingPage is null || !awaitingPage.Remove(key, out var entry)) return;
        if (awaitingPage.Count == 0) awaitingPage = null; // Nothing stays allocated once tracing stops.
        EmitTrace(new HelixTraceEntry
        {
            Kind = entry.Kind, Id = entry.Id, Name = entry.Name, MarkupTime = entry.MarkupTime, Bytes = entry.Bytes, Effects = entry.Effects,
            PageTime = TimeSpan.FromMilliseconds(Math.Max(0, value.GetProperty("time").GetDouble())),
        });
    }

    private void EmitTrace(HelixTraceEntry entry)
    {
        if (Closed.IsCancellationRequested) return;
        try
        {
            Trace?.Invoke(entry);
            if (pageTrace) Post(w => { w.WriteString("kind", "trace"); w.WritePropertyName("entry"); WriteTrace(w, entry); });
        }
        catch (Exception e) { Report(e); }
    }
    // The page's copy, with durations in milliseconds and only the fields of the entry's kind.
    private static void WriteTrace(Utf8JsonWriter w, HelixTraceEntry e)
    {
        void Ms(string name, TimeSpan time) { w.WritePropertyName(name); w.WriteRawValue(HelixTraceEntry.Milliseconds(time, 3), skipInputValidation: true); }
        w.WriteStartObject();
        w.WriteString("kind", e.Kind switch { TraceKind.Action => "action", TraceKind.Binding => "binding", TraceKind.Render => "render", _ => "effects" });
        w.WriteNumber("id", e.Id); w.WriteString("name", e.Name);
        if (e.Kind is TraceKind.Action or TraceKind.Binding)
        {
            w.WriteString("outcome", HelixTraceEntry.OutcomeName(e.Outcome));
            Ms("queue", e.QueueTime); Ms("handler", e.HandlerTime);
            if (e.RenderId is { } render) { w.WriteNumber("render", render); Ms("renderWait", e.RenderWait); }
            w.WriteNumber("effects", e.Effects);
        }
        else
        {
            if (e.Kind == TraceKind.Render) { Ms("markup", e.MarkupTime); w.WriteNumber("bytes", e.Bytes); }
            else w.WriteNumber("effects", e.Effects);
            if (e.PageTime is { } page) Ms("page", page); else w.WriteNull("page");
        }
        w.WriteEndObject();
    }
}
