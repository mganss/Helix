namespace Helix;

/// <summary>What a <see cref="RenderEffect"/> does to its element.</summary>
public enum RenderEffectKind
{
    /// <summary>Moves keyboard focus to the element (<see cref="RenderEffects.Focus"/>).</summary>
    Focus,
    /// <summary>Scrolls the element into view (<see cref="RenderEffects.ScrollIntoView"/>).</summary>
    ScrollIntoView,
    /// <summary>Scrolls the element to the end of its content (<see cref="RenderEffects.ScrollToEnd"/>).</summary>
    ScrollToEnd,
}

/// <summary>A browser operation on the element whose <c>id</c> is <paramref name="ElementId"/>, applied after a handler's render.</summary>
public readonly record struct RenderEffect(RenderEffectKind Kind, string ElementId);

/// <summary>Focus and scrolling applied after the current handler's render, so they see the elements it rendered.</summary>
public sealed class RenderEffects
{
    // The effects of the host callback running in this async flow, so overlapping callbacks keep their own.
    private static readonly AsyncLocal<Scope?> current = new();
    private readonly DesktopWindow window;
    internal RenderEffects(DesktopWindow window) => this.window = window;

    /// <summary>Moves keyboard focus to the element with this <c>id</c>.</summary>
    public void Focus(string elementId) => Add("Focus", elementId);
    /// <summary>Scrolls the element with this <c>id</c> into view, as little as needed.</summary>
    public void ScrollIntoView(string elementId) => Add("ScrollIntoView", elementId);
    /// <summary>Scrolls the element with this <c>id</c> to the end of its content, as a log or chat that follows new lines.</summary>
    public void ScrollToEnd(string elementId) => Add("ScrollToEnd", elementId);

    // Kinds are the bridge's names, which are RenderEffectKind's.
    private void Add(string kind, string elementId)
    {
        ArgumentException.ThrowIfNullOrEmpty(elementId);
        if (current.Value is not { } scope || scope.Window != window || !scope.TryAdd(kind, elementId))
            throw new InvalidOperationException("AfterRender works only while one of this window's handlers runs: On, MapAction and Bind handlers, " +
                "and window events (hotkeys, tray clicks and menus, LinkOpening, SecondInstance, ThemeChanged). Queue effects before the handler completes.");
    }

    internal static Scope Begin(DesktopWindow window) => current.Value = new Scope(window, current.Value);
    // For synchronous callers; an async method's changes end with the method.
    internal static void Restore(Scope scope) => current.Value = scope.Previous;

    // The effects of one host callback, as kind and element ID pairs (strings keep a value-type list out of every app).
    // Locked: a handler may queue from another thread while it runs.
    internal sealed class Scope(DesktopWindow window, Scope? previous)
    {
        private readonly Lock gate = new();
        private List<string>? effects = [];
        internal DesktopWindow Window => window;
        internal Scope? Previous => previous;
        internal bool TryAdd(string kind, string elementId) { lock (gate) { if (effects is null) return false; effects.Add(kind); effects.Add(elementId); return true; } }
        // Ends the scope, so later calls throw. Returns what was queued; empty when already closed.
        internal List<string> Close() { lock (gate) { var queued = effects ?? []; effects = null; return queued; } }
    }
}

public sealed partial class DesktopWindow
{
    private RenderEffects? afterRender;
    /// <summary>Queues focus and scrolling for after this handler's render: <c>window.AfterRender.Focus("search")</c>. Works inside
    /// On, MapAction and Bind handlers and window events; with <see cref="Refresh.None"/> the effects apply at once. Discarded when
    /// the handler fails or is cancelled. A missing element is reported as a <c>missing-element</c> diagnostic.</summary>
    public RenderEffects AfterRender => afterRender ??= new(this);

    // Window events (links, tray, hotkeys, theme, second instance, notifications) render what their handler changed, then apply
    // its effects. The task completes after that render; only test sessions wait for it.
    private Task RunEvent(Action handler)
    {
        var effects = RenderEffects.Begin(this);
        var completed = false;
        Task rendered;
        try { handler(); completed = true; }
        finally
        {
            RenderEffects.Restore(effects);
            if (!completed) effects.Close();
            rendered = RenderThenApply(effects);
        }
        return rendered;
    }
    private async Task RenderThenApply(RenderEffects.Scope effects)
    {
        try { await RequestRender(); ApplyEffects(effects); }
        catch (OperationCanceledException) when (Closed.IsCancellationRequested) { }
        catch (Exception e) { Report(e); }
        finally { effects.Close(); }
    }

    // Posted after the render the callback awaited. Messages arrive in order and the page reconciles renders synchronously,
    // so the effects see the new elements. A traced invocation's ID asks the page for its time. Returns how many were posted.
    private int ApplyEffects(RenderEffects.Scope scope, long traceId = 0, string? name = null)
    {
        var effects = scope.Close();
        if (effects.Count == 0) return 0;
        Post(w =>
        {
            w.WriteString("kind", "effects");
            w.WriteStartArray("effects");
            for (var i = 0; i < effects.Count; i += 2)
            {
                w.WriteStartObject(); w.WriteString("kind", effects[i]); w.WriteString("element", effects[i + 1]); w.WriteEndObject();
            }
            w.WriteEndArray();
            if (traceId != 0) w.WriteNumber("trace", traceId);
        });
        if (traceId != 0) AwaitPage(new HelixTraceEntry { Kind = TraceKind.Effects, Id = traceId, Name = name, Effects = effects.Count / 2 });
        return effects.Count / 2;
    }
}
