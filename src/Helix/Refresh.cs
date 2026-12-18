namespace Helix;

/// <summary>What renders after a handler: the page (<c>null</c>, the default), one region by name, or <see cref="None"/>.</summary>
public readonly struct Refresh
{
    private Refresh(string? region, bool none) { Region = region; IsNone = none; }
    /// <summary>Renders nothing; call <see cref="DesktopWindow.RefreshAsync()"/> or set a signal to show changes.</summary>
    public static Refresh None => new(null, true);
    /// <summary>The region to render, or <c>null</c> for the page (or nothing, with <see cref="IsNone"/>).</summary>
    public string? Region { get; }
    /// <summary>Whether this is <see cref="None"/>.</summary>
    public bool IsNone { get; }
    /// <summary>Renders the region named <paramref name="region"/>, or the page for <c>null</c>.</summary>
    public static implicit operator Refresh(string? region) => new(region, false);
    /// <summary><c>"None"</c>, the region's name, or <c>"page"</c>.</summary>
    public override string ToString() => IsNone ? "None" : Region ?? "page";
}
