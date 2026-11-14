using System.Globalization;

namespace Helix;

/// <summary>What a <see cref="HelixTraceEntry"/> measures.</summary>
public enum TraceKind { Action, Binding, Render, Effects }

/// <summary>How a traced action or binding invocation ended.</summary>
public enum TraceOutcome { Completed, Ignored, Superseded, Cancelled, Failed }

/// <summary>Timings of one action or binding invocation, render or effects application, from <see cref="DesktopWindow.Trace"/>.
/// Each duration is measured within one process: host and page clocks are never compared.</summary>
public sealed class HelixTraceEntry
{
    public TraceKind Kind { get; init; }
    /// <summary>Action, Binding and Effects: the invocation's ID. Render: the render's ID, which invocations name in <see cref="RenderId"/>.</summary>
    public long Id { get; init; }
    /// <summary>The action or binding name; for a render, its region, or null for the page.</summary>
    public string? Name { get; init; }
    /// <summary>Action: time spent waiting behind earlier invocations of the same action.</summary>
    public TimeSpan QueueTime { get; init; }
    /// <summary>Action and Binding: the handler, including its awaits.</summary>
    public TimeSpan HandlerTime { get; init; }
    /// <summary>Action and Binding: from the handler's end until its render was posted, including any render in flight it waited behind.</summary>
    public TimeSpan RenderWait { get; init; }
    /// <summary>Action and Binding: the render that showed the handler's changes; null when nothing rendered.</summary>
    public long? RenderId { get; init; }
    /// <summary>Render: generating the markup in C#.</summary>
    public TimeSpan MarkupTime { get; init; }
    /// <summary>Render: the message sent to the page, in UTF-8 bytes.</summary>
    public int Bytes { get; init; }
    /// <summary>Render: parsing, reconciling and after-render work (hooks, signals) in the page, not layout or paint.
    /// Effects: applying them. Null in a headless session.</summary>
    public TimeSpan? PageTime { get; init; }
    /// <summary>Action and Binding: effects queued with <see cref="DesktopWindow.AfterRender"/>. Effects: effects applied.</summary>
    public int Effects { get; init; }
    /// <summary>Action and Binding: how the invocation ended.</summary>
    public TraceOutcome Outcome { get; init; }

    public override string ToString()
    {
        var name = Name is null ? "" : " " + Name;
        return Kind switch
        {
            TraceKind.Render => $"render{name} #{Id}: markup {Ms(MarkupTime)}, {Bytes} bytes" + (PageTime is { } page ? $", page {Ms(page)}" : ""),
            TraceKind.Effects => $"effects{name} #{Id}: {Effects}" + (PageTime is { } page ? $", page {Ms(page)}" : ""),
            _ => $"{(Kind == TraceKind.Action ? "action" : "binding")}{name} #{Id}: {OutcomeName(Outcome)}, queue {Ms(QueueTime)}, handler {Ms(HandlerTime)}"
                + (RenderId is { } render ? $", render wait {Ms(RenderWait)} (render #{render})" : "") + (Effects > 0 ? $", {Effects} effects" : ""),
        };
    }
    // Not Enum.ToString, which needs enum metadata under Native AOT.
    internal static string OutcomeName(TraceOutcome outcome) => outcome switch
    {
        TraceOutcome.Completed => "completed", TraceOutcome.Ignored => "ignored", TraceOutcome.Superseded => "superseded",
        TraceOutcome.Cancelled => "cancelled", _ => "failed",
    };
    internal static string Ms(TimeSpan time) => Milliseconds(time, 1) + " ms";
    // Integer formatting only: double and custom number formats would add tens of KB to every Native AOT app.
    internal static string Milliseconds(TimeSpan time, int decimals)
    {
        var scale = decimals == 1 ? 10 : 1000;
        var per = TimeSpan.TicksPerMillisecond / scale;
        var units = (Math.Max(0, time.Ticks) + per / 2) / per;
        return (units / scale).ToString(CultureInfo.InvariantCulture) + "." + (units % scale).ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0');
    }
}
