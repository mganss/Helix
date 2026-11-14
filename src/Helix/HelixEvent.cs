using System.Text.Json;

namespace Helix;

/// <summary>What triggered an action: an <c>on:</c> attribute or a form submit.</summary>
/// <remarks><see cref="Values"/> holds the element's <c>data-value-*</c> attributes (<c>data-value-row-id</c> → <c>rowId</c>),
/// or a submitted form's fields.</remarks>
public sealed class HelixEvent
{
    private static readonly Dictionary<string, string> Empty = new(StringComparer.Ordinal);

    internal HelixEvent(JsonElement values, JsonElement detail)
    {
        if (values.ValueKind == JsonValueKind.Object)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in values.EnumerateObject())
            {
                // Several fields with one name (checkbox groups, multi-selects) arrive as an array: the first is the value.
                if (property.Value.ValueKind == JsonValueKind.Array)
                {
                    string[] all = [.. property.Value.EnumerateArray().Select(Text)];
                    (multiple ??= new(StringComparer.Ordinal))[property.Name] = all;
                    map[property.Name] = all.Length > 0 ? all[0] : "";
                }
                else map[property.Name] = Text(property.Value);
            }
            Values = map;
        }
        else Values = Empty;
        if (detail.ValueKind != JsonValueKind.Object) return;
        Type = String(detail, "type") ?? "";
        Key = String(detail, "key");
        Code = String(detail, "code");
        Value = String(detail, "value");
        Checked = detail.TryGetProperty("checked", out var check) && check.ValueKind is JsonValueKind.True or JsonValueKind.False ? check.GetBoolean() : null;
        Open = detail.TryGetProperty("open", out var open) && open.ValueKind is JsonValueKind.True or JsonValueKind.False ? open.GetBoolean() : null;
        Hook = String(detail, "hook");
        if (detail.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            Files = [.. files.EnumerateArray().Select(file => file.GetString() ?? "").Where(path => path.Length > 0)];
        Ctrl = Bool(detail, "ctrl"); Shift = Bool(detail, "shift"); Alt = Bool(detail, "alt"); Meta = Bool(detail, "meta");
        Button = (int)Number(detail, "button");
        ClientX = Number(detail, "clientX"); ClientY = Number(detail, "clientY");
        ScreenX = Number(detail, "screenX"); ScreenY = Number(detail, "screenY");
    }

    /// <summary>The DOM event name: click, dblclick, contextmenu, keydown, input, focus, blur, submit, ...</summary>
    public string Type { get; } = "";
    public IReadOnlyDictionary<string, string> Values { get; }
    /// <summary>A value by name, or an empty string when absent. For several fields with one name, the first.</summary>
    public string this[string name] => Values.TryGetValue(name, out var value) ? value : "";
    /// <summary>Every value submitted under the name: checked boxes of a group, options of a multi-select. Empty when absent.</summary>
    public IReadOnlyList<string> GetAll(string name) =>
        multiple?.TryGetValue(name, out var all) == true ? all : Values.TryGetValue(name, out var one) ? [one] : [];
    private readonly Dictionary<string, string[]>? multiple;
    /// <summary>The value of the field that carries the attribute or raised the event, if any.</summary>
    public string? Value { get; }
    public bool? Checked { get; }
    /// <summary>For toggle, close and cancel events: whether the details, popover or dialog is open now.</summary>
    public bool? Open { get; }
    /// <summary>Full paths of files dropped on an <c>on:drop</c> element, chosen in a submitted form's file inputs, or chosen in the
    /// <c>&lt;input type="file"&gt;</c> that raised the event.</summary>
    public IReadOnlyList<string> Files { get; } = [];
    /// <summary>The hook that sent the event (<c>Type == "hook"</c>), from <c>ctx.send</c> or <c>ctx.invoke</c>.</summary>
    public string? Hook { get; }
    public string? Key { get; }
    public string? Code { get; }
    public bool Ctrl { get; }
    public bool Shift { get; }
    public bool Alt { get; }
    public bool Meta { get; }
    public int Button { get; }
    /// <summary>Pointer position in CSS pixels, relative to the page and to the screen.</summary>
    public double ClientX { get; }
    public double ClientY { get; }
    public double ScreenX { get; }
    public double ScreenY { get; }

    private static string Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => e.GetRawText()
    };
    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    private static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}
