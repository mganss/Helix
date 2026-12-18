namespace Helix;

/// <summary>How serious a <see cref="HelixDiagnostic"/> is: an error fails when used, a warning probably misbehaves.</summary>
public enum DiagnosticSeverity
{
    /// <summary>Probably misbehaves.</summary>
    Warning,
    /// <summary>Fails when used.</summary>
    Error,
}

/// <summary>A wiring mistake in markup or registrations, reported through <see cref="DesktopWindow.Diagnostic"/>.</summary>
public sealed class HelixDiagnostic(string code, DiagnosticSeverity severity, string message)
{
    /// <summary>Stable code: unknown-action, unknown-event, unknown-modifier, unknown-region, unknown-hook, not-draggable, duplicate-id, duplicate-key or missing-element.</summary>
    public string Code { get; } = code;
    /// <summary>Whether the mistake fails or probably misbehaves.</summary>
    public DiagnosticSeverity Severity { get; } = severity;
    /// <summary>What is wrong and where, for people to read; the wording may change.</summary>
    public string Message { get; } = message;
    /// <summary>The action name involved, if any.</summary>
    public string? Action { get; init; }
    /// <summary>The region name involved, if any.</summary>
    public string? Region { get; init; }
    /// <summary>The <c>id</c> of the element involved, if it has one.</summary>
    public string? ElementId { get; init; }

    /// <summary>The severity, code and message on one line: <c>warning unknown-action: ...</c>.</summary>
    public override string ToString() => $"{(Severity == DiagnosticSeverity.Error ? "error" : "warning")} {Code}: {Message}";

    // One report per mistake: per action or region where the diagnostic names one, else per message. Bridge.js uses the same key.
    internal string Key => Code + "\n" + (Action is null && Region is null ? Message : Action + "\n" + Region);
}
