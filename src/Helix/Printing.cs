namespace Helix;

/// <summary>How <see cref="DesktopWindow.PrintAsync"/> and <see cref="DesktopWindow.PrintToPdfAsync"/> lay out the page.
/// Unset options keep the browser's defaults: portrait, no backgrounds, no header or footer, all pages, one copy.</summary>
public sealed record PrintOptions
{
    /// <summary>Prints across the long edge of the paper.</summary>
    public bool Landscape { get; init; }
    /// <summary>Prints background colors and images, which browsers leave out by default.</summary>
    public bool Backgrounds { get; init; }
    /// <summary>Adds the page title and date at the top of each page and page numbers at the bottom.</summary>
    public bool HeaderAndFooter { get; init; }
    /// <summary>The pages to print, such as <c>"1-3, 5"</c>; null prints all of them.</summary>
    public string? Pages { get; init; }
    /// <summary>The printer's name, as Windows lists it; null uses the default printer. Ignored by PDF output.</summary>
    public string? Printer { get; init; }
    /// <summary>The number of copies, from 1 to 999. Ignored by PDF output.</summary>
    public int Copies { get; init; } = 1;
}
