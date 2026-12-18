using System.Runtime.InteropServices;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>The macOS desktop: appearance, power and session notifications, idle time, sleep assertions and the Dock tile.</summary>
internal static unsafe partial class MacDesktop
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [LibraryImport(IOKit)] private static partial nint IOPSCopyPowerSourcesInfo();
    [LibraryImport(IOKit)] private static partial nint IOPSGetProvidingPowerSourceType(nint snapshot);
    [LibraryImport(IOKit)] private static partial nint IOPSNotificationCreateRunLoopSource(delegate* unmanaged<nint, void> callback, nint context);
    [LibraryImport(IOKit)] private static partial int IOPMAssertionCreateWithName(nint type, uint level, nint name, uint* id);
    [LibraryImport(IOKit)] private static partial int IOPMAssertionRelease(uint id);
    [LibraryImport(CoreGraphics)] private static partial double CGEventSourceSecondsSinceLastEventType(int state, uint type);
    [LibraryImport(ObjC.CoreFoundation)] internal static partial void CFRelease(nint value);
    [LibraryImport(ObjC.CoreFoundation)] internal static partial nint CFRunLoopGetMain();
    [LibraryImport(ObjC.CoreFoundation)] internal static partial void CFRunLoopAddSource(nint loop, nint source, nint mode);

    /// <summary>The theme now: dark when the system appearance is Dark (also under Auto), the accent colour and Increase Contrast.</summary>
    internal static SystemTheme ReadTheme()
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            var style = String(Send(Send(Class("NSUserDefaults"), "standardUserDefaults"), "stringForKey:", Str("AppleInterfaceStyle")));
            var accent = "#007AFF";
            var color = Send(Send(Class("NSColor"), "controlAccentColor"), "colorUsingColorSpace:", Send(Class("NSColorSpace"), "sRGBColorSpace"));
            if (color != 0)
            {
                static int Channel(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 255);
                accent = $"#{Channel(Double(color, "redComponent")):X2}{Channel(Double(color, "greenComponent")):X2}{Channel(Double(color, "blueComponent")):X2}";
            }
            var contrast = Bool(Send(Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldIncreaseContrast");
            return new SystemTheme(style == "Dark", accent, contrast);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    internal static bool Subscribed { get; private set; }
    /// <summary>Observes the system's notifications once, for every window: appearance, accent and contrast, sleep and wake,
    /// screen lock, power off and the power source.</summary>
    internal static void Subscribe()
    {
        if (Subscribed) return;
        var observer = CocoaHost.AppDelegate;
        var selector = Sel("helixSystem:");
        var distributed = Send(Class("NSDistributedNotificationCenter"), "defaultCenter");
        foreach (var name in (ReadOnlySpan<string>)["AppleInterfaceThemeChangedNotification", "com.apple.screenIsLocked", "com.apple.screenIsUnlocked"])
            Send(distributed, "addObserver:selector:name:object:", observer, selector, Str(name), 0);
        var workspace = Send(Send(Class("NSWorkspace"), "sharedWorkspace"), "notificationCenter");
        foreach (var name in (ReadOnlySpan<string>)["NSWorkspaceWillSleepNotification", "NSWorkspaceDidWakeNotification", "NSWorkspaceWillPowerOffNotification",
            "NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification"])
            Send(workspace, "addObserver:selector:name:object:", observer, selector, Constant(AppKit, name), 0);
        Send(Send(Class("NSNotificationCenter"), "defaultCenter"), "addObserver:selector:name:object:", observer, selector, Constant(AppKit, "NSSystemColorsDidChangeNotification"), 0);
        var source = IOPSNotificationCreateRunLoopSource(&PowerSourceChanged, 0);
        if (source != 0) CFRunLoopAddSource(CFRunLoopGetMain(), source, Constant(ObjC.CoreFoundation, "kCFRunLoopCommonModes"));
        Subscribed = true;
    }
    internal static void Notified(string name)
    {
        switch (name)
        {
            case "AppleInterfaceThemeChangedNotification" or "NSSystemColorsDidChangeNotification" or "NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification":
                // AppKit updates its own appearance after the distributed notification: read the theme once it has.
                CocoaHost.Later(() => CocoaHost.RaiseAll(events => events.SettingsChanged()));
                break;
            case "NSWorkspaceWillSleepNotification": CocoaHost.RaiseAll(events => events.Power(PowerSignal.Suspend)); break;
            case "NSWorkspaceDidWakeNotification": CocoaHost.RaiseAll(events => events.Power(PowerSignal.Resume)); break;
            case "com.apple.screenIsLocked": CocoaHost.RaiseAll(events => events.Session(SessionChange.Lock)); break;
            case "com.apple.screenIsUnlocked": CocoaHost.RaiseAll(events => events.Session(SessionChange.Unlock)); break;
            case "NSWorkspaceWillPowerOffNotification":
                foreach (var host in CocoaHost.All()) host.EndSession(SessionEndReason.Shutdown);
                break;
        }
    }
    [UnmanagedCallersOnly]
    private static void PowerSourceChanged(nint context)
    {
        var pool = objc_autoreleasePoolPush();
        try { CocoaHost.RaiseAll(events => events.Power(PowerSignal.StatusChanged)); } catch { } finally { objc_autoreleasePoolPop(pool); }
    }

    internal static TimeSpan IdleTime
    {
        get
        {
            var seconds = CGEventSourceSecondsSinceLastEventType(1, uint.MaxValue); // kCGEventSourceStateHIDSystemState, kCGAnyInputEventType
            return double.IsFinite(seconds) && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        }
    }
    internal static bool OnBattery
    {
        get
        {
            LoadFrameworks();
            var snapshot = IOPSCopyPowerSourcesInfo();
            if (snapshot == 0) return false;
            try { return String(IOPSGetProvidingPowerSourceType(snapshot)) == "Battery Power"; }
            finally { CFRelease(snapshot); }
        }
    }

    /// <summary>An IOKit power assertion, which pmset -g assertions lists with its reason.</summary>
    internal sealed class SleepInhibitor : IDisposable
    {
        private uint system, display;
        internal SleepInhibitor(string reason, bool keepDisplayOn)
        {
            LoadFrameworks();
            var pool = objc_autoreleasePoolPush();
            try
            {
                uint id;
                if (IOPMAssertionCreateWithName(Str("PreventUserIdleSystemSleep"), 255, Str(reason), &id) == 0) system = id; // kIOPMAssertionLevelOn
                if (keepDisplayOn && IOPMAssertionCreateWithName(Str("PreventUserIdleDisplaySleep"), 255, Str(reason), &id) == 0) display = id;
            }
            finally { objc_autoreleasePoolPop(pool); }
            if (system == 0) throw new InvalidOperationException("macOS refused the power assertion.");
        }
        public void Dispose()
        {
            if (system != 0) { IOPMAssertionRelease(system); system = 0; }
            if (display != 0) { IOPMAssertionRelease(display); display = 0; }
        }
    }

    // The Dock tile: a badge label, and progress as a bar drawn over the application icon.
    internal static bool DockBadge(int count)
    {
        var pool = objc_autoreleasePoolPush();
        Send(Send(Send(Class("NSApplication"), "sharedApplication"), "dockTile"), "setBadgeLabel:", count == 0 ? 0 : Str(count > 99 ? "99+" : count.ToString(global::System.Globalization.CultureInfo.InvariantCulture)));
        objc_autoreleasePoolPop(pool);
        return true;
    }
    private static nint progressView, progressBar;
    internal static void DockProgress(ProgressState state, double? value)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var tile = Send(Send(Class("NSApplication"), "sharedApplication"), "dockTile");
            if (value is null)
            {
                if (progressView != 0) { Send(tile, "setContentView:", 0); Release(progressView); progressView = progressBar = 0; Send(tile, "display"); }
                return;
            }
            if (progressView == 0)
            {
                var size = Size(tile, "size");
                progressView = Send(Send(Class("NSImageView"), "alloc"), "initWithFrame:", new CGRect(0, 0, size.Width, size.Height));
                Send(progressView, "setImage:", Send(Send(Class("NSApplication"), "sharedApplication"), "applicationIconImage"));
                progressBar = Autorelease(Send(Send(Class("NSProgressIndicator"), "alloc"), "initWithFrame:", new CGRect(size.Width * 0.1, size.Height * 0.08, size.Width * 0.8, 16)));
                Send(progressBar, "setStyle:", 0); // NSProgressIndicatorStyleBar
                Send(progressBar, "setMinValue:", 0.0);
                Send(progressBar, "setMaxValue:", 1.0);
                Send(progressView, "addSubview:", progressBar);
                Send(tile, "setContentView:", progressView);
            }
            var indeterminate = state == ProgressState.Indeterminate;
            Send(progressBar, "setIndeterminate:", B(indeterminate));
            if (!indeterminate) Send(progressBar, "setDoubleValue:", Math.Clamp(value.Value, 0, 1));
            // Paused and error bars are graphite where the control still offers tinting; AppKit has no warning or error bar.
            if (Responds(progressBar, "setControlTint:")) Send(progressBar, "setControlTint:", state == ProgressState.Normal ? 1 : 7); // NSBlueControlTint, NSGraphiteControlTint
            Send(tile, "display");
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
}
