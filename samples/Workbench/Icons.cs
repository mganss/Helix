namespace Workbench;

internal static class Icons
{
    public static string Svg(string name)
    {
        var icon = name switch
        {
            "branch" => "source-control",
            "run" => "play",
            "grid" => "extensions",
            "settings" => "settings-gear",
            "panel" => "layout-panel",
            "sidebar" => "layout-sidebar-left",
            "notes" => "notebook",
            "arrow" => "arrow-right",
            _ => name
        };
        return $"<svg class='codicon' data-codicon='{icon}' viewBox='0 0 24 24' aria-hidden='true' focusable='false'><use href='/codicons.svg#{icon}' width='100%' height='100%'/></svg>";
    }

    public static string Document(string language) => Svg(language switch
    {
        "C#" => "symbol-namespace",
        "CSS" => "symbol-color",
        "Markdown" => "markdown",
        _ => "file-code"
    });
}
