using MicroJson;

namespace Helix;

internal enum JsonKind : byte { Null, False, True, Number, String, Array, Object }

/// <summary>A JSON value from the page, read with MicroJson's pull reader. Not System.Text.Json's JsonDocument: with its writer
/// and encoders that adds well over 100 KB to every Native AOT app. JsonElement appears only in the public overloads that take
/// one, so only apps that call them link System.Text.Json.</summary>
internal sealed class JsonValue
{
    internal static readonly JsonValue Null = new(JsonKind.Null), True = new(JsonKind.True), False = new(JsonKind.False);
    private readonly double number;
    private readonly string? text;
    private readonly JsonValue[]? items;
    private readonly KeyValuePair<string, JsonValue>[]? properties;

    private JsonValue(JsonKind kind, double number = 0, string? text = null, JsonValue[]? items = null, KeyValuePair<string, JsonValue>[]? properties = null)
    {
        Kind = kind; this.number = number; this.text = text; this.items = items; this.properties = properties;
    }
    internal JsonKind Kind { get; }
    internal static JsonValue String(string? value) => value is null ? Null : new(JsonKind.String, text: value);
    internal static JsonValue Number(double value) => new(JsonKind.Number, number: value);
    internal static JsonValue Boolean(bool value) => value ? True : False;
    internal static JsonValue Array(JsonValue[] items) => new(JsonKind.Array, items: items);
    internal static JsonValue Object(KeyValuePair<string, JsonValue>[] properties) => new(JsonKind.Object, properties: properties);

    /// <summary>Parses one JSON value; MicroJson's <see cref="ParserException"/> for anything else.</summary>
    internal static JsonValue Parse(string json, int maxDepth = 64)
    {
        var reader = new JsonReader(json) { MaxDepth = maxDepth };
        var value = Read(reader);
        reader.ReadEndOfInput();
        return value;
    }
    private static JsonValue Read(JsonReader reader)
    {
        switch (reader.Peek())
        {
            case JsonTokenType.String: return new(JsonKind.String, text: reader.ReadString());
            case JsonTokenType.Number: return Number(reader.ReadNumber<double>());
            case JsonTokenType.True or JsonTokenType.False: return reader.ReadBoolean() ? True : False;
            case JsonTokenType.Null: reader.TryReadNull(); return Null;
            case JsonTokenType.StartArray:
            {
                var list = new List<JsonValue>();
                reader.ReadStartArray();
                while (reader.TryReadNextItem()) list.Add(Read(reader));
                return Array([.. list]);
            }
            case JsonTokenType.StartObject:
            {
                var list = new List<KeyValuePair<string, JsonValue>>();
                reader.ReadStartObject();
                while (reader.TryReadPropertyName(out var name)) list.Add(new(name, Read(reader)));
                return Object([.. list]);
            }
            default: throw reader.CreateException("unexpected token");
        }
    }

    /// <summary>A property of an object, or null when absent or not an object. With duplicate names the last wins, as in the page.</summary>
    internal JsonValue? this[string name]
    {
        get
        {
            if (properties is null) return null;
            for (var i = properties.Length - 1; i >= 0; i--) if (properties[i].Key == name) return properties[i].Value;
            return null;
        }
    }
    internal JsonValue Get(string name) => this[name] ?? throw new KeyNotFoundException($"The message has no '{name}'.");
    internal IReadOnlyList<JsonValue> Items => items ?? [];
    internal IReadOnlyList<KeyValuePair<string, JsonValue>> Properties => properties ?? [];
    /// <summary>An array's items as text. A loop, not LINQ: Select over a sequence of a reference type is a generic virtual call
    /// in shared code, which brings the runtime type loader (over 100 KB) into the app.</summary>
    internal string[] Texts()
    {
        var texts = new string[Items.Count];
        for (var i = 0; i < texts.Length; i++) texts[i] = items![i].Text();
        return texts;
    }

    /// <summary>The string, or null for JSON null.</summary>
    internal string? GetString() => Kind switch
    {
        JsonKind.String => text,
        JsonKind.Null => null,
        _ => throw new InvalidOperationException("The value is not a string."),
    };
    internal double GetDouble() => Kind == JsonKind.Number ? number : throw new InvalidOperationException("The value is not a number.");
    internal long GetInt64() => GetDouble() is var value && value == Math.Floor(value) && value is >= long.MinValue and < long.MaxValue
        ? (long)value : throw new InvalidOperationException("The value is not a whole number.");
    internal int GetInt32() => GetInt64() is >= int.MinValue and <= int.MaxValue and var value ? (int)value : throw new InvalidOperationException("The value is not an int.");
    internal bool GetBoolean() => Kind switch
    {
        JsonKind.True => true,
        JsonKind.False => false,
        _ => throw new InvalidOperationException("The value is not a boolean."),
    };
    /// <summary>A form value as text: strings as they are, null as empty, anything else as its JSON.</summary>
    internal string Text() => Kind switch
    {
        JsonKind.String => text!,
        JsonKind.Null => "",
        JsonKind.True => "true",
        JsonKind.False => "false",
        _ => ToJson(),
    };
    internal string ToJson()
    {
        var writer = new JsonOutput();
        writer.WriteValue(this);
        return writer.ToString();
    }
    /// <summary>A JSON string literal, which is also a JavaScript one.</summary>
    internal static string Quote(string value)
    {
        var writer = new JsonOutput();
        writer.WriteStringValue(value);
        return writer.ToString();
    }

    internal void WriteTo(JsonWriter writer)
    {
        switch (Kind)
        {
            case JsonKind.Null: writer.WriteNull(); break;
            case JsonKind.True or JsonKind.False: writer.WriteBoolean(Kind == JsonKind.True); break;
            case JsonKind.String: writer.WriteString(text); break;
            case JsonKind.Number: JsonOutput.WriteNumber(writer, number); break;
            case JsonKind.Array:
                writer.WriteStartArray();
                foreach (var item in items!) item.WriteTo(writer);
                writer.WriteEndArray();
                break;
            default:
                writer.WriteStartObject();
                foreach (var (name, value) in properties!) { writer.WritePropertyName(name); value.WriteTo(writer); }
                writer.WriteEndObject();
                break;
        }
    }
}

/// <summary>Writes the messages to the page with MicroJson's writer, with property-name overloads like Utf8JsonWriter's.</summary>
internal sealed class JsonOutput
{
    private readonly JsonWriter writer = new();
    internal void WriteStartObject() => writer.WriteStartObject();
    internal void WriteStartObject(string name) { writer.WritePropertyName(name); writer.WriteStartObject(); }
    internal void WriteEndObject() => writer.WriteEndObject();
    internal void WriteStartArray(string name) { writer.WritePropertyName(name); writer.WriteStartArray(); }
    internal void WriteEndArray() => writer.WriteEndArray();
    internal void WritePropertyName(string name) => writer.WritePropertyName(name);
    internal void WriteString(string name, string? value) { writer.WritePropertyName(name); writer.WriteString(value); }
    internal void WriteNumber(string name, long value) { writer.WritePropertyName(name); writer.WriteNumber(value); }
    internal void WriteNumber(string name, double value) { writer.WritePropertyName(name); WriteNumber(writer, value); }
    internal void WriteBoolean(string name, bool value) { writer.WritePropertyName(name); writer.WriteBoolean(value); }
    internal void WriteNull(string name) { writer.WritePropertyName(name); writer.WriteNull(); }
    internal void WriteStringValue(string? value) => writer.WriteString(value);
    /// <summary>A value, or null when absent.</summary>
    internal void WriteValue(JsonValue? value) { if (value is null) writer.WriteNull(); else value.WriteTo(writer); }
    public override string ToString() => writer.ToString();

    // Whole numbers, nearly all of them, take the integer formatter.
    internal static void WriteNumber(JsonWriter writer, double value)
    {
        if (value == Math.Floor(value) && Math.Abs(value) <= 9007199254740992) writer.WriteNumber((long)value);
        else writer.WriteNumber(value);
    }
}
