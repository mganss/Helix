using System.Globalization;
using System.Text;
using Helix.Interop;

namespace Helix;

/// <summary>A Windows notification (toast) for <see cref="DesktopWindow.ShowNotification"/>. Helix writes and escapes its XML.</summary>
public sealed record Notification(string Title, string Text)
{
    /// <summary>Names the notification: showing another with the same tag replaces it, and <see cref="DesktopWindow.UpdateNotification"/>
    /// and <see cref="DesktopWindow.RemoveNotification"/> find it by its tag. Up to 64 characters.</summary>
    public string? Tag { get; init; }
    /// <summary>Returned as <see cref="NotificationActivatedEventArgs.Arguments"/> when the notification or one of its buttons is clicked.</summary>
    public string? Arguments { get; init; }
    /// <summary>A PNG or JPEG file shown instead of the app's icon.</summary>
    public string? Image { get; init; }
    /// <summary>Up to five buttons, in order.</summary>
    public IReadOnlyList<NotificationButton> Buttons { get; init; } = [];
    /// <summary>A text box above the buttons. What the user typed arrives in <see cref="NotificationActivatedEventArgs.Input"/>.</summary>
    public NotificationInput? Input { get; init; }
    /// <summary>A progress bar; change it with <see cref="DesktopWindow.UpdateNotification"/>, which needs a <see cref="Tag"/>.</summary>
    public NotificationProgress? Progress { get; init; }
    /// <summary>Shows the notification without a sound.</summary>
    public bool Silent { get; init; }
    /// <summary>Removes the notification from the notification center after this time.</summary>
    public TimeSpan? ExpiresAfter { get; init; }
    // For tests: straight to the notification center, without a popup on the user's screen.
    internal bool SuppressPopup { get; init; }
}

/// <summary>A notification button. <see cref="Id"/> is returned as <see cref="NotificationActivatedEventArgs.ButtonId"/>.</summary>
public sealed record NotificationButton(string Id, string Text);

/// <summary>A notification text box. <see cref="Id"/> is its key in <see cref="NotificationActivatedEventArgs.Input"/>.</summary>
public sealed record NotificationInput(string Id, string Placeholder);

/// <summary>A notification progress bar. <see cref="Value"/> runs from 0 to 1; null shows activity without an amount.</summary>
public sealed record NotificationProgress(double? Value, string Status)
{
    /// <summary>A line above the bar, such as the file being downloaded.</summary>
    public string? Title { get; init; }
    /// <summary>Shown instead of the percentage, such as <c>"3 of 10 files"</c>.</summary>
    public string? ValueText { get; init; }
}

/// <summary>The argument of <see cref="DesktopWindow.NotificationActivated"/>: which notification or button was clicked.</summary>
/// <param name="arguments">The notification's arguments.</param>
/// <param name="buttonId">The clicked button's id, or null.</param>
/// <param name="input">What the user typed, by text box id.</param>
public sealed class NotificationActivatedEventArgs(string arguments, string? buttonId, IReadOnlyDictionary<string, string> input)
{
    /// <summary>The notification's <see cref="Notification.Arguments"/>, or "" when it had none.</summary>
    public string Arguments { get; } = arguments;
    /// <summary>The clicked button's id; null when the notification itself was clicked.</summary>
    public string? ButtonId { get; } = buttonId;
    /// <summary>What the user typed into the notification's text box, by its id.</summary>
    public IReadOnlyDictionary<string, string> Input { get; } = input;
}

/// <summary>App-wide notification registration, apart from any window.</summary>
public static class Notifications
{
    /// <summary>Removes the app's notifications and what showing them registered with Windows: its name and icon, and the
    /// activator that starts the app when a notification is clicked after it exited. For uninstallers; pass the
    /// <see cref="WindowOptions.AppId"/> the app uses.</summary>
    public static void Unregister(string? appId = null)
    {
        if (OperatingSystem.IsWindows()) ToastNative.Unregister(appId); // Linux and macOS register nothing for notifications.
    }
}

// The toast XML. Arguments carry the button id beside the app's own arguments, percent-encoded so neither can split the other.
internal static class ToastXml
{
    internal const string Group = "helix";

    internal static string Build(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(notification.Title, nameof(notification.Title));
        ArgumentNullException.ThrowIfNull(notification.Text, nameof(notification.Text));
        if (notification.Tag is { Length: 0 or > 64 }) throw new ArgumentException("A notification tag has 1 to 64 characters.", nameof(notification));
        if (notification.Buttons.Count > 5) throw new ArgumentException("A notification has at most five buttons.", nameof(notification));
        if (notification.Buttons.Any(b => string.IsNullOrEmpty(b.Id) || b.Text is null)) throw new ArgumentException("Notification buttons need an id and text.", nameof(notification));
        if (notification.Input is { } box && (string.IsNullOrEmpty(box.Id) || box.Placeholder is null)) throw new ArgumentException("A notification text box needs an id.", nameof(notification));
        if (notification.Progress is { } bar && (bar.Status is null || bar.Value is < 0 or > 1 || bar.Value is double.NaN))
            throw new ArgumentException("A notification progress value runs from 0 to 1, and it needs a status.", nameof(notification));
        if (notification.ExpiresAfter is { } expiry && expiry <= TimeSpan.Zero) throw new ArgumentException("ExpiresAfter must be positive.", nameof(notification));

        var xml = new StringBuilder("<toast launch=\"");
        Append(xml, EncodeArguments(notification.Arguments, null));
        xml.Append("\"><visual><binding template=\"ToastGeneric\"><text>");
        Append(xml, notification.Title);
        xml.Append("</text><text>");
        Append(xml, notification.Text);
        xml.Append("</text>");
        if (notification.Image is { } image)
        {
            xml.Append("<image placement=\"appLogoOverride\" src=\"");
            Append(xml, new Uri(Path.GetFullPath(image)).AbsoluteUri);
            xml.Append("\"/>");
        }
        if (notification.Progress is { } progress)
        {
            // Bound to NotificationData values, so UpdateNotification can change them in place.
            xml.Append("<progress");
            if (progress.Title is not null) xml.Append(" title=\"{progressTitle}\"");
            xml.Append(" value=\"{progressValue}\"");
            if (progress.ValueText is not null) xml.Append(" valueStringOverride=\"{progressValueString}\"");
            xml.Append(" status=\"{progressStatus}\"/>");
        }
        xml.Append("</binding></visual>");
        if (notification.Input is not null || notification.Buttons.Count > 0)
        {
            xml.Append("<actions>");
            if (notification.Input is { } input)
            {
                xml.Append("<input id=\"");
                Append(xml, input.Id);
                xml.Append("\" type=\"text\" placeHolderContent=\"");
                Append(xml, input.Placeholder);
                xml.Append("\"/>");
            }
            foreach (var button in notification.Buttons)
            {
                xml.Append("<action content=\"");
                Append(xml, button.Text);
                xml.Append("\" arguments=\"");
                Append(xml, EncodeArguments(notification.Arguments, button.Id));
                xml.Append("\" activationType=\"foreground\"/>");
            }
            xml.Append("</actions>");
        }
        if (notification.Silent) xml.Append("<audio silent=\"true\"/>");
        return xml.Append("</toast>").ToString();
    }

    // The values bound by Build's progress element.
    internal static IEnumerable<(string Key, string Value)> ProgressValues(NotificationProgress progress)
    {
        if (progress.Value is < 0 or > 1 || progress.Value is double.NaN) throw new ArgumentOutOfRangeException(nameof(progress), "A notification progress value runs from 0 to 1.");
        ArgumentNullException.ThrowIfNull(progress.Status, nameof(progress.Status));
        yield return ("progressValue", progress.Value is { } value ? value.ToString("0.####", CultureInfo.InvariantCulture) : "indeterminate");
        yield return ("progressStatus", progress.Status);
        yield return ("progressTitle", progress.Title ?? "");
        yield return ("progressValueString", progress.ValueText ?? "");
    }

    internal static string EncodeArguments(string? arguments, string? buttonId) =>
        (buttonId is null ? "" : "b=" + Uri.EscapeDataString(buttonId) + "&") + "a=" + Uri.EscapeDataString(arguments ?? "");
    // Arguments Helix did not encode (an older toast, another tool's) arrive whole.
    internal static (string Arguments, string? ButtonId) DecodeArguments(string invoked)
    {
        string? arguments = null, button = null;
        foreach (var part in invoked.Split('&'))
        {
            if (part.StartsWith("a=", StringComparison.Ordinal) && arguments is null) arguments = Uri.UnescapeDataString(part[2..]);
            else if (part.StartsWith("b=", StringComparison.Ordinal) && button is null && arguments is null) button = Uri.UnescapeDataString(part[2..]);
            else return (invoked, null);
        }
        return arguments is null ? (invoked, null) : (arguments, button);
    }

    // Escapes markup characters and drops what XML 1.0 cannot contain (control characters, unpaired surrogates).
    private static void Append(StringBuilder xml, string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '&': xml.Append("&amp;"); break;
                case '<': xml.Append("&lt;"); break;
                case '>': xml.Append("&gt;"); break;
                case '"': xml.Append("&quot;"); break;
                case '\'': xml.Append("&apos;"); break;
                case '\t' or '\n' or '\r': xml.Append(c); break;
                case < ' ' or '￾' or '￿': break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) xml.Append(c).Append(text[++i]);
                    else if (!char.IsSurrogate(c)) xml.Append(c);
                    break;
            }
        }
    }
}
