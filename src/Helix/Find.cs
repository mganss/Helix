namespace Helix;

/// <summary>How <see cref="DesktopWindow.FindAsync"/> matches text, and whether the browser's find bar shows.</summary>
public sealed record FindOptions
{
    /// <summary>Matches upper and lower case exactly.</summary>
    public bool CaseSensitive { get; init; }
    /// <summary>Matches whole words only.</summary>
    public bool WholeWord { get; init; }
    /// <summary>Shows the browser's find bar at the top right of the page, with the count, next and previous buttons and Escape to
    /// close; false keeps only the highlights, for an app's own search box.</summary>
    public bool ShowFindBar { get; init; } = true;
}

/// <summary>The current match of a find in page (1-based, 0 when there is none) and the number of matches.</summary>
public readonly record struct FindStatus(int Match, int Count);
