namespace Helix;

/// <summary>What triggered an action: an <c>on:</c> attribute or a form submit.</summary>
/// <remarks><see cref="Values"/> holds the element's <c>data-value-*</c> attributes (<c>data-value-row-id</c> → <c>rowId</c>),
/// or a submitted form's fields.</remarks>
public sealed class HelixEvent
{
    private static readonly Dictionary<string, string> Empty = new(StringComparer.Ordinal);

    internal HelixEvent(JsonValue values, JsonValue? detail)
    {
        if (values.Kind == JsonKind.Object)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in values.Properties)
            {
                // Several fields with one name (checkbox groups, multi-selects) arrive as an array: the first is the value.
                if (value.Kind == JsonKind.Array)
                {
                    var all = value.Texts();
                    (multiple ??= new(StringComparer.Ordinal))[name] = all;
                    map[name] = all.Length > 0 ? all[0] : "";
                }
                else map[name] = value.Text();
            }
            Values = map;
        }
        else Values = Empty;
        if (detail is not { Kind: JsonKind.Object }) return;
        Type = String(detail, "type") ?? "";
        Key = String(detail, "key");
        Code = String(detail, "code");
        Value = String(detail, "value");
        Checked = detail["checked"] is { Kind: JsonKind.True or JsonKind.False } check ? check.GetBoolean() : null;
        Open = detail["open"] is { Kind: JsonKind.True or JsonKind.False } open ? open.GetBoolean() : null;
        Hook = String(detail, "hook");
        if (detail["files"] is { Kind: JsonKind.Array } files)
        {
            var paths = new List<string>();
            foreach (var file in files.Items) if (file.GetString() is { Length: > 0 } path) paths.Add(path);
            Files = paths;
        }
        Ctrl = Bool(detail, "ctrl"); Shift = Bool(detail, "shift"); Alt = Bool(detail, "alt"); Meta = Bool(detail, "meta");
        Button = (int)Number(detail, "button");
        ClientX = Number(detail, "clientX"); ClientY = Number(detail, "clientY");
        ScreenX = Number(detail, "screenX"); ScreenY = Number(detail, "screenY");
    }

    /// <summary>The DOM event name: click, dblclick, contextmenu, keydown, input, focus, blur, submit, ...</summary>
    public string Type { get; } = "";
    /// <summary>The element's <c>data-value-*</c> attributes or the submitted form's fields, by name; for several fields with one name, the first.</summary>
    public IReadOnlyDictionary<string, string> Values { get; }
    /// <summary>A value by name, or an empty string when absent. For several fields with one name, the first.</summary>
    public string this[string name] => Values.TryGetValue(name, out var value) ? value : "";
    /// <summary>Every value submitted under the name: checked boxes of a group, options of a multi-select. Empty when absent.</summary>
    public IReadOnlyList<string> GetAll(string name) =>
        multiple?.TryGetValue(name, out var all) == true ? all : Values.TryGetValue(name, out var one) ? [one] : [];
    private readonly Dictionary<string, string[]>? multiple;
    /// <summary>The value of the field that carries the attribute or raised the event, if any.</summary>
    public string? Value { get; }
    /// <summary>Whether the checkbox or radio button that raised the event is checked; null for other elements.</summary>
    public bool? Checked { get; }
    /// <summary>For toggle, close and cancel events: whether the details, popover or dialog is open now.</summary>
    public bool? Open { get; }
    /// <summary>Full paths of files dropped on an <c>on:drop</c> element, chosen in a submitted form's file inputs, or chosen in the
    /// <c>&lt;input type="file"&gt;</c> that raised the event.</summary>
    public IReadOnlyList<string> Files { get; } = [];
    /// <summary>The hook that sent the event (<c>Type == "hook"</c>), from <c>ctx.send</c> or <c>ctx.invoke</c>.</summary>
    public string? Hook { get; }
    /// <summary>For keyboard events: the DOM <c>key</c>, the character or key name such as <c>"a"</c> or <c>"Enter"</c>.</summary>
    public string? Key { get; }
    /// <summary>For keyboard events: the DOM <c>code</c>, the physical key such as <c>"KeyA"</c>, whatever the layout.</summary>
    public string? Code { get; }
    /// <summary>Ctrl was held; on macOS ⌘ (Command), as in menus, hotkeys and the page's <c>.ctrl</c> filter.</summary>
    public bool Ctrl { get; }
    /// <summary>Shift was held.</summary>
    public bool Shift { get; }
    /// <summary>Alt was held; on macOS ⌥ (Option).</summary>
    public bool Alt { get; }
    /// <summary>The Windows key (Super on Linux) was held; on macOS ⌃ (Control).</summary>
    public bool Meta { get; }
    /// <summary>For mouse events: the DOM <c>button</c>, 0 for the main button, 1 the middle and 2 the secondary one.</summary>
    public int Button { get; }
    /// <summary>Pointer position in CSS pixels, relative to the page and to the screen.</summary>
    public double ClientX { get; }
    /// <summary>The pointer's vertical position in CSS pixels, relative to the page's viewport.</summary>
    public double ClientY { get; }
    /// <summary>The pointer's horizontal position in CSS pixels, relative to the screen.</summary>
    public double ScreenX { get; }
    /// <summary>The pointer's vertical position in CSS pixels, relative to the screen.</summary>
    public double ScreenY { get; }

    private static string? String(JsonValue e, string name) => e[name] is { Kind: JsonKind.String } value ? value.GetString() : null;
    private static bool Bool(JsonValue e, string name) => e[name] is { Kind: JsonKind.True };
    private static double Number(JsonValue e, string name) => e[name] is { Kind: JsonKind.Number } value ? value.GetDouble() : 0;
}
