namespace Helix;

/// <summary>When a bound field sends its value. Text bindings never send unfinished IME composition.</summary>
public enum BindingUpdate
{
    /// <summary>On every edit (the default).</summary>
    Input,
    /// <summary>When the field commits its value: on blur, Enter, a checkbox or select change, and before its form submits.</summary>
    Change,
}
