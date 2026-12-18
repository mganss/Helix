using System.Diagnostics;
using System.Runtime.InteropServices;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>Notifications. An app bundle uses the User Notifications framework, with buttons, text input and activation; an
/// executable outside a bundle, which that framework refuses, shows a plain notification through AppleScript instead.</summary>
internal static unsafe class MacNotifications
{
    private const string Framework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";
    private static nint center, categories;
    private static bool requested;
    private static WeakReference<DesktopWindow>? receiver;

    private static bool Bundled
    {
        get
        {
            LoadFrameworks();
            var pool = objc_autoreleasePoolPush();
            try { return Send(Send(Class("NSBundle"), "mainBundle"), "bundleIdentifier") != 0; }
            finally { objc_autoreleasePoolPop(pool); }
        }
    }

    internal static void Show(DesktopWindow window, string appName, Notification notification)
    {
        if (!Bundled) { ShowSimple(notification.Title, Body(notification)); return; }
        receiver = new WeakReference<DesktopWindow>(window);
        var pool = objc_autoreleasePoolPush();
        try { Post(notification, notification.Tag ?? Guid.NewGuid().ToString("N")); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    private static string Body(Notification notification) =>
        notification.Progress is { } progress ? notification.Text + "\n" + ProgressLine(progress) : notification.Text;
    // Notifications have no progress bar on macOS: it becomes a line of text.
    private static string ProgressLine(NotificationProgress progress) =>
        (progress.Title is { } title ? title + ": " : "") + progress.Status
        + (progress.ValueText is { } text ? " " + text : progress.Value is { } value ? " " + Math.Round(value * 100) + "%" : "");

    private static readonly Dictionary<string, Notification> shown = new(StringComparer.Ordinal);
    private static void Post(Notification notification, string identifier)
    {
        Start();
        var content = Autorelease(New("UNMutableNotificationContent"));
        Send(content, "setTitle:", Str(notification.Title));
        Send(content, "setBody:", Str(Body(notification)));
        Send(content, "setUserInfo:", Dictionary([Str("arguments")], [Str(notification.Arguments ?? "")]));
        if (!notification.Silent) Send(content, "setSound:", Send(Class("UNNotificationSound"), "defaultSound"));
        if (notification.Buttons.Count > 0 || notification.Input is not null) Send(content, "setCategoryIdentifier:", Str(Category(notification)));
        if (notification.Image is { } image && File.Exists(image))
        {
            // The framework moves an attachment's file into its store, so it gets a copy.
            var copy = Path.Combine(Path.GetTempPath(), "helix-" + Guid.NewGuid().ToString("N") + Path.GetExtension(image));
            File.Copy(image, copy);
            nint error = 0;
            var attachment = Send(Class("UNNotificationAttachment"), "attachmentWithIdentifier:URL:options:error:", Str("image"), FileUrl(copy), 0, (nint)(&error));
            if (attachment != 0) Send(content, "setAttachments:", Array([attachment]));
        }
        var request = Send(Class("UNNotificationRequest"), "requestWithIdentifier:content:trigger:", Str(identifier), content, 0);
        Send(center, "addNotificationRequest:withCompletionHandler:", request, 0);
        shown[identifier] = notification;
    }
    private static string Category(Notification notification)
    {
        var name = new global::System.Text.StringBuilder("helix");
        foreach (var button in notification.Buttons) name.Append('|').Append(button.Id).Append('=').Append(button.Text);
        if (notification.Input is { } input) name.Append("|input=").Append(input.Id);
        var actions = new List<nint>();
        if (notification.Input is { } field)
            actions.Add(Send(Class("UNTextInputNotificationAction"), "actionWithIdentifier:title:options:textInputButtonTitle:textInputPlaceholder:",
                Str("input:" + field.Id), Str("Reply"), 0, Str("Send"), Str(field.Placeholder)));
        foreach (var button in notification.Buttons)
            actions.Add(Send(Class("UNNotificationAction"), "actionWithIdentifier:title:options:", Str(button.Id), Str(button.Text), 4)); // UNNotificationActionOptionForeground
        var category = Send(Class("UNNotificationCategory"), "categoryWithIdentifier:actions:intentIdentifiers:options:", Str(name.ToString()), Array(actions.ToArray()), Array([]), 0);
        if (categories == 0) categories = New("NSMutableSet");
        Send(categories, "addObject:", category);
        Send(center, "setNotificationCategories:", categories);
        return name.ToString();
    }
    private static void Start()
    {
        if (center != 0) return;
        NativeLibrary.Load(Framework);
        var cls = DefineClass("HelixNotificationDelegate", "NSObject", ["UNUserNotificationCenterDelegate"],
            [
                ("userNotificationCenter:willPresentNotification:withCompletionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&WillPresent, "v@:@@@?"),
                ("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&Responded, "v@:@@@?"),
            ]);
        center = Retain(Send(Class("UNUserNotificationCenter"), "currentNotificationCenter"));
        Send(center, "setDelegate:", Send(cls, "new"));
        if (!requested)
        {
            requested = true;
            var block = Block((nint)(delegate* unmanaged<nint, byte, nint, void>)&Authorized, new object(), "v@?" + BoolType + "@");
            Send(center, "requestAuthorizationWithOptions:completionHandler:", 4 | 2 | 1, block); // alert, sound, badge
            ReleaseBlock(block);
        }
    }
    [UnmanagedCallersOnly] private static void Authorized(nint block, byte granted, nint error) { }
    // Shown while the app is in front too, as toasts are.
    [UnmanagedCallersOnly]
    private static void WillPresent(nint self, nint cmd, nint center, nint notification, nint completion) => Invoke(completion, (1 << 1) | (1 << 3) | (1 << 4)); // sound, list, banner
    [UnmanagedCallersOnly]
    private static void Responded(nint self, nint cmd, nint center, nint response, nint completion)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var action = String(Send(response, "actionIdentifier")) ?? "";
            var info = Send(Send(Send(Send(response, "notification"), "request"), "content"), "userInfo");
            var arguments = String(Send(info, "objectForKey:", Str("arguments"))) ?? "";
            var input = new Dictionary<string, string>(StringComparer.Ordinal);
            string? button = null;
            if (action.StartsWith("input:", StringComparison.Ordinal)) input[action[6..]] = String(Send(response, "userText")) ?? "";
            else if (action is not ("com.apple.UNNotificationDefaultActionIdentifier" or "com.apple.UNNotificationDismissActionIdentifier")) button = action;
            if (action != "com.apple.UNNotificationDismissActionIdentifier" && receiver?.TryGetTarget(out var window) == true)
                window.OnNotificationActivated(new NotificationActivatedEventArgs(arguments, button, input));
        }
        catch { }
        finally { objc_autoreleasePoolPop(pool); Invoke(completion, 0); }
    }

    internal static bool Update(string tag, NotificationProgress progress)
    {
        if (!Bundled || !shown.TryGetValue(tag, out var notification)) return false;
        var pool = objc_autoreleasePoolPush();
        try { Post(notification with { Progress = progress, Silent = true }, tag); return true; }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal static void Remove(string tag)
    {
        shown.Remove(tag);
        if (!Bundled) return;
        Start();
        var pool = objc_autoreleasePoolPush();
        Send(center, "removeDeliveredNotificationsWithIdentifiers:", Array([Str(tag)]));
        objc_autoreleasePoolPop(pool);
    }
    internal static void Clear()
    {
        shown.Clear();
        if (!Bundled) return;
        Start();
        Send(center, "removeAllDeliveredNotifications");
    }

    /// <summary>A plain notification through AppleScript, which macOS shows for any process.</summary>
    internal static void ShowSimple(string title, string text)
    {
        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var start = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add($"display notification {Quote(text)} with title {Quote(title)}");
        using var process = Process.Start(start);
    }
}
