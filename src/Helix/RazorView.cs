using System.Globalization;
using System.Text;

namespace Helix;

/// <summary>A statically constructed, SDK-compiled Razor view. No view discovery or service injection.</summary>
public abstract class RazorView
{
    private readonly StringBuilder output = new();
    private string body = "";
    private int attributeCount;
    private string attributeSuffix = "";

    public RazorView? Layout { get; set; }
    public abstract Task ExecuteAsync();

    public async Task<string> RenderAsync()
    {
        if (System.Reflection.Metadata.MetadataUpdater.IsSupported && HotReload.Latest(this) is { } edited) { edited.body = body; return await edited.RenderAsync(); }
        output.Clear();
        Layout = null;
        await ExecuteAsync();
        var html = output.ToString();
        if (Layout is null) return html;
        Layout.body = html;
        return await Layout.RenderAsync();
    }

    public void WriteLiteral(string? value) => output.Append(value);
    public void Write(object? value)
    {
        if (value is RawHtml raw) output.Append(raw.Value);
        else output.Append(Encode(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
    }
    public RawHtml RenderBody() => new(body);
    public static RawHtml Raw(string html) => new(html);
    public static async Task<RawHtml> RenderAsync(RazorView component) => new(await component.RenderAsync());

    /// <summary>Renders a view inside <c>&lt;tag data-region="name"&gt;</c>, which <c>DesktopWindow.RefreshAsync(name)</c> can
    /// re-render on its own. The factory runs again for each refresh, so it must read from state, not from values computed
    /// earlier in the page.</summary>
    public static async Task<RawHtml> Region(string name, Func<RazorView> view, string tag = "div")
    {
        CheckTag(tag);
        async Task<string> Render() => $"<{tag} data-region=\"{Encode(name)}\">{await view().RenderAsync()}</{tag}>";
        RenderContext.Current.Value?.Regions[name] = Render;
        return new(await Render());
    }

    /// <summary>A region that renders only the rows near the visible part of its scroll container. Every row must be
    /// <paramref name="rowHeight"/> CSS pixels tall. Use <c>tag: "tbody"</c> inside a table, with rows that render <c>&lt;tr&gt;</c>.</summary>
    public static async Task<RawHtml> VirtualList<T>(string name, IReadOnlyList<T> items, double rowHeight, Func<T, RazorView> row, string tag = "div")
    {
        CheckTag(tag);
        if (!(rowHeight > 0)) throw new ArgumentOutOfRangeException(nameof(rowHeight));
        async Task<string> Render()
        {
            var (first, count) = RenderContext.Current.Value?.Viewport(name) ?? (0, InitialRows);
            first = Math.Clamp(first, 0, Math.Max(0, items.Count - 1));
            count = Math.Clamp(count, 1, MaximumRows);
            var end = Math.Min(items.Count, first + count);
            var spacer = tag == "tbody" ? "tr" : "div";
            var html = new StringBuilder();
            html.Append(CultureInfo.InvariantCulture, $"<{tag} data-region=\"{Encode(name)}\" data-virtual-count=\"{items.Count}\" data-row-height=\"{rowHeight}\" data-first=\"{first}\" data-rendered=\"{end - first}\">");
            html.Append(CultureInfo.InvariantCulture, $"<{spacer} data-spacer=\"{first * rowHeight}\" aria-hidden=\"true\"></{spacer}>");
            for (var i = first; i < end; i++) html.Append(await row(items[i]).RenderAsync());
            html.Append(CultureInfo.InvariantCulture, $"<{spacer} data-spacer=\"{(items.Count - end) * rowHeight}\" aria-hidden=\"true\"></{spacer}>");
            return html.Append("</").Append(tag).Append('>').ToString();
        }
        RenderContext.Current.Value?.Regions[name] = Render;
        return new(await Render());
    }
    internal const int InitialRows = 60, MaximumRows = 1000;
    private static void CheckTag(string tag)
    {
        if (tag.Length == 0 || !tag.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new ArgumentException("Use a lowercase element name such as div, section or tbody.", nameof(tag));
    }

    // The regular Razor compiler calls these for dynamic HTML attributes. It passes the source offsets, which are unused here.
#pragma warning disable IDE0060
    public void BeginWriteAttribute(string name, string prefix, int prefixOffset, string suffix, int suffixOffset, int count)
    {
        attributeCount = count;
        attributeSuffix = suffix;
        attributePrefix = prefix;
        attributeName = name;
        attributeStarted = false;
    }
    private string attributePrefix = "", attributeName = "";
    private bool attributeStarted;
    public void WriteAttributeValue(string prefix, int prefixOffset, object? value, int valueOffset, int valueLength, bool literal)
    {
        if (attributeCount == 1 && !attributeName.StartsWith("data-", StringComparison.Ordinal))
        {
            if (value is null || value is false) return;
            if (value is true) value = attributeName;
        }
        if (!attributeStarted) { output.Append(attributePrefix); attributeStarted = true; }
        output.Append(prefix);
        if (literal) output.Append(value);
        else Write(value);
    }
#pragma warning restore IDE0060
    public void EndWriteAttribute() { if (attributeStarted) output.Append(attributeSuffix); }

    public static string Encode(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal).Replace("'", "&#39;", StringComparison.Ordinal);
}

/// <summary>Collects the regions a page render produced, and the viewports the page reported for its virtual lists.</summary>
internal sealed class RenderContext(Func<string, (int First, int Count)?> viewport)
{
    internal static readonly AsyncLocal<RenderContext?> Current = new();
    internal Dictionary<string, Func<Task<string>>> Regions { get; } = new(StringComparer.Ordinal);
    internal Func<string, (int First, int Count)?> Viewport { get; } = viewport;
}

/// <summary>Explicitly trusted markup, such as the output of another Razor view.</summary>
public readonly record struct RawHtml(string Value);
