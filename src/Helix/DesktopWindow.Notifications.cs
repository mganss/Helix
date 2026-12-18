using Helix.Interop;

namespace Helix;

// Toast notifications: shown, updated and removed by tag, and clicked while the app runs or after it exited.
public sealed partial class DesktopWindow
{
    /// <summary>The user clicked one of the app's notifications or one of its buttons. Raised on the UI thread of the window that
    /// later launches reach (see <see cref="SingleInstance"/>); the page renders after the handler. Call <see cref="Activate"/> to
    /// bring the window forward. When the app is not running, Windows starts it with <see cref="WindowOptions.NotificationLaunchArgument"/> (<c>-ToastActivated</c>) and the
    /// event is raised once its window runs.</summary>
    public event Action<NotificationActivatedEventArgs>? NotificationActivated;

    /// <summary>Shows a Windows notification (toast). The first one registers the app with Windows under
    /// <see cref="WindowOptions.AppId"/>, with <see cref="WindowOptions.Title"/> as its name and the window's icon, and makes a
    /// click start the app after it exited; an uninstaller removes that with <see cref="Notifications.Unregister"/>. On Linux the
    /// desktop's notification service shows it; clicks reach the window while the app runs.</summary>
    public void ShowNotification(Notification notification)
    {
        var xml = ToastXml.Build(notification);
        if (headless is not null) { headless.ShowNotification(notification); return; }
        if (OperatingSystem.IsLinux()) { Interop.Linux.LinuxNotifications.Show(this, options.Title, notification); return; }
        if (OperatingSystem.IsMacOS()) { Interop.Mac.MacNotifications.Show(this, options.Title, notification); return; }
        var id = ToastNative.ModelId(options.AppId);
        ToastNative.Register(id, options.AppId, options.Title, options.IconPath, options.NotificationLaunchArgument);
        if (!ToastActivator.Started(id)) OnHost(_ => ToastActivator.Start(id));
        ToastNative.Show(id, notification, xml);
    }
    /// <summary>Changes the progress bar of the notification with this tag. Returns false when it is no longer shown.</summary>
    public bool UpdateNotification(string tag, NotificationProgress progress)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        ArgumentNullException.ThrowIfNull(progress);
        _ = ToastXml.ProgressValues(progress).ToList(); // Validates before anything changes.
        return headless?.UpdateNotification(tag, progress) ?? (OperatingSystem.IsLinux() ? Interop.Linux.LinuxNotifications.Update(tag, progress) : OperatingSystem.IsMacOS() ? Interop.Mac.MacNotifications.Update(tag, progress)
            : ToastNative.Update(ToastNative.ModelId(options.AppId), tag, progress));
    }
    /// <summary>Removes the notification with this tag from the screen and the notification center.</summary>
    public void RemoveNotification(string tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (headless is not null) headless.RemoveNotification(tag);
        else if (OperatingSystem.IsLinux()) Interop.Linux.LinuxNotifications.Remove(tag);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacNotifications.Remove(tag);
        else ToastNative.Remove(ToastNative.ModelId(options.AppId), tag);
    }
    /// <summary>Removes all of the app's notifications from the screen and the notification center.</summary>
    public void ClearNotifications()
    {
        if (headless is not null) headless.ClearNotifications();
        else if (OperatingSystem.IsLinux()) Interop.Linux.LinuxNotifications.Clear();
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacNotifications.Clear();
        else ToastNative.Clear(ToastNative.ModelId(options.AppId));
    }

    internal void OnNotificationActivated(NotificationActivatedEventArgs args) => Enqueue(_ => RunEvent(() => NotificationActivated?.Invoke(args)), null);
    internal Task ActivateNotificationForTest(NotificationActivatedEventArgs args)
    {
        try { return RunEvent(() => NotificationActivated?.Invoke(args)); }
        catch (Exception e) { Report(e); return Task.CompletedTask; }
    }

    // A click after the app exited starts it, and Windows then waits for the activator; an app that showed notifications
    // before has one registered. The class object belongs to this UI thread and is revoked when its loop ends.
    private void StartNotifications(string modelId)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { if (ToastNative.HasActivator(modelId)) ToastActivator.Start(modelId); }
        catch (Exception e) { Report(e); }
    }
}
