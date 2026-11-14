using System.Runtime.InteropServices;
using Helix.Interop;

namespace Helix.WindowTests;

// Toasts through Windows: the notification center's history, the app's registration, and clicks through the registered
// COM activator, called as Windows calls it. Toasts skip the popup, so nothing appears on screen.
internal static class NotificationChecks
{
    private static readonly List<NotificationActivatedEventArgs> clicks = [];
    private static readonly nint CurrentUser = unchecked((int)0x80000001);

    // The app that is not running: its activator starts this executable with this argument, which runs RunActivated. Not the
    // default -ToastActivated, so the checks cover WindowOptions.NotificationLaunchArgument.
    internal const string LaunchArgument = "--toast-activated";
    private const string ActivatedAppId = "Helix.WindowTests.Activated";
    private static readonly string ActivatedFile = Path.Combine(AppContext.BaseDirectory, "notification-activated.txt");

    internal static void Register(DesktopWindow window) => window.NotificationActivated += e => { lock (clicks) clicks.Add(e); };

    internal static async Task Run(DesktopWindow window, ProbeState state)
    {
        var step = "start";
        var appId = DesktopChecks.AppId;
        var id = ToastNative.ModelId(appId);
        var clsid = ToastNative.Clsid(id).ToString("B");
        try
        {
            Notifications.Unregister(appId); // What a failed earlier run left.

            step = "A notification with every option is in the notification center";
            var image = Path.Combine(AppContext.BaseDirectory, "notification-image.png");
            File.WriteAllBytes(image, ToastNative.Png(2, 2, [0xFF0078D4, 0xFF0078D4, 0xFF0078D4, 0xFF0078D4]));
            var full = new Notification("Helix <check> & \"quotes\"", "first") // The escaping must survive Windows' XML parser.
            {
                Tag = "check", Arguments = "show&it=1", Image = image, SuppressPopup = true,
                Buttons = [new("update", "Update"), new("later", "Later")], Input = new("reply", "Type a reply"),
                Progress = new(0.25, "Working") { Title = "Download", ValueText = "1 of 4" }, Silent = true, ExpiresAfter = TimeSpan.FromHours(1),
            };
            window.ShowNotification(full);
            await Until(() => Tags(id) == "check", "The shown notification in the history");

            step = "Registration";
            if (Read(@"Software\Classes\AppUserModelId\" + id, "DisplayName") != "Helix window tests") throw new InvalidOperationException("DisplayName is not the window title.");
            // This executable has no icon, so Windows shows its default one.
            if (Read(@"Software\Classes\AppUserModelId\" + id, "IconUri") is { } none) throw new InvalidOperationException($"An executable without an icon got IconUri {none}.");
            if (Read(@"Software\Classes\AppUserModelId\" + id, "CustomActivator") != clsid) throw new InvalidOperationException("CustomActivator is not the activator's CLSID.");
            if (Read($@"Software\Classes\CLSID\{clsid}\LocalServer32", "") != $"\"{Environment.ProcessPath}\" {LaunchArgument}")
                throw new InvalidOperationException("LocalServer32 does not start this executable with " + LaunchArgument + ".");

            step = "A tag replaces the earlier notification";
            window.ShowNotification(full with { Text = "replaced" });
            window.ShowNotification(new("Helix other", "plain") { Tag = "other", SuppressPopup = true });
            await Until(() => Tags(id) == "check,other", $"Two notifications, one per tag (have {Tags(id)})");

            step = "Progress updates in place";
            if (!window.UpdateNotification("check", new(0.75, "Almost") { Title = "Download", ValueText = "3 of 4" })) throw new InvalidOperationException("Update did not find the tag.");
            if (window.UpdateNotification("missing", new(null, "Waiting"))) throw new InvalidOperationException("Update claimed to find a missing tag.");

            step = "Remove and clear";
            window.RemoveNotification("check");
            await Until(() => Tags(id) == "other", $"Only the other notification left (have {Tags(id)})");
            window.ClearNotifications();
            await Until(() => Tags(id) == "", $"An empty history (have {Tags(id)})");

            step = "A click reaches NotificationActivated through the activator";
            var renders = state.Renders;
            await Task.Run(() => Click(id, ToastXml.EncodeArguments("show&it=1", "update"), ("reply", "hello there")));
            await Until(() => { lock (clicks) return clicks.Count == 1; }, "NotificationActivated");
            var click = clicks[0];
            if (click is not { Arguments: "show&it=1", ButtonId: "update" } || click.Input.GetValueOrDefault("reply") != "hello there")
                throw new InvalidOperationException($"Activated with '{click.Arguments}', button '{click.ButtonId}', input '{string.Join(",", click.Input)}'.");
            await Until(() => state.Renders > renders, "A render after the click");
            await Task.Run(() => Click(id, "not-from-helix"));
            await Until(() => { lock (clicks) return clicks.Count == 2; }, "A second NotificationActivated");
            if (clicks[1] is not { Arguments: "not-from-helix", ButtonId: null, Input.Count: 0 }) throw new InvalidOperationException("Unencoded arguments did not arrive whole.");

            step = "A click after the app exited starts it and reaches NotificationActivated";
            var activated = ToastNative.ModelId(ActivatedAppId);
            File.WriteAllText(ActivatedFile, "waiting"); // Tells the started executable to run RunActivated, not the manual app.
            ToastNative.Register(activated, ActivatedAppId, "Helix activated", null, LaunchArgument);
            try
            {
                // COM starts the executable and waits until its window has registered the activator, then delivers the click.
                await Task.Run(() => Click(activated, ToastXml.EncodeArguments("after exit", "open"), ("reply", "later")));
                string? delivered = null;
                for (var i = 0; i < 200 && delivered != "after exit|open|later"; i++)
                {
                    await Task.Delay(50);
                    try { delivered = File.ReadAllText(ActivatedFile); } catch (IOException) { }
                }
                if (delivered != "after exit|open|later") throw new InvalidOperationException($"The started app's page shows '{delivered}'.");
            }
            finally { Notifications.Unregister(ActivatedAppId); File.Delete(ActivatedFile); }

            step = "Unregister removes the registration";
            Notifications.Unregister(appId);
            if (Read(@"Software\Classes\AppUserModelId\" + id, "DisplayName") is not null || Read($@"Software\Classes\CLSID\{clsid}\LocalServer32", "") is not null)
                throw new InvalidOperationException("Registry keys are left.");

            step = "The header icon from an .ico file and from an executable";
            var ico = Path.Combine(AppContext.BaseDirectory, "notification-icon.ico");
            File.WriteAllBytes(ico, DesktopChecks.IconFile((16, 0xFFFF0000), (64, 0xFF0078D4)));
            var png = Path.Combine(AppContext.BaseDirectory, "notification-icon.png");
            if (!ToastNative.WriteIcon(ico, null, png)) throw new InvalidOperationException("No icon from the .ico file.");
            var (width, center) = PngCenter(File.ReadAllBytes(png));
            if (width != 64 || center != 0xFF0078D4) throw new InvalidOperationException($"The .ico file's 64-pixel image became {width} pixels, centre {center:X8}.");
            if (!ToastNative.WriteIcon(null, Path.Combine(Environment.SystemDirectory, "notepad.exe"), png) || PngCenter(File.ReadAllBytes(png)) is not (64, var opaque) || opaque >> 24 == 0)
                throw new InvalidOperationException("No 64-pixel icon from notepad.exe.");
            if (ToastNative.WriteIcon(null, Environment.ProcessPath, png)) throw new InvalidOperationException("An executable without an icon gave one.");
            File.Delete(image); File.Delete(ico); File.Delete(png);
        }
        catch (Exception e)
        {
            try { Notifications.Unregister(appId); } catch { }
            throw new InvalidOperationException($"Notification step '{step}': {e.Message}", e);
        }
    }

    // The width and centre pixel (0xAARRGGBB) of a PNG from ToastNative.Png: one stored deflate block for up to 127 pixels.
    private static (int Width, uint Center) PngCenter(byte[] png)
    {
        var width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        var row = width * 4 + 1;
        var at = 8 + 25 + 8 + 2 + 5 + width / 2 * row + 1 + width / 2 * 4; // Signature, IHDR chunk, IDAT length and type, zlib header, block header.
        return (width, (uint)png[at + 3] << 24 | (uint)png[at] << 16 | (uint)png[at + 1] << 8 | png[at + 2]);
    }

    internal static bool Expecting => File.Exists(ActivatedFile);
    /// <summary>The app Windows starts for a click after it exited: a hidden window that shows what it received, then writes
    /// what its page shows (or the first error) and closes.</summary>
    internal static int RunActivated()
    {
        string received = "", error = "";
        var window = new DesktopWindow(new WindowOptions
            {
                Title = "Helix activated", AppId = ActivatedAppId, ShowOnStart = false, NotificationLaunchArgument = LaunchArgument,
                UserDataDirectory = Path.Combine(AppContext.BaseDirectory, "activated-profile"),
            },
            () => Task.FromResult($"<!doctype html><html><body>{received}</body></html>"));
        window.UnhandledException += e => { if (error.Length == 0) error = e.Message; };
        window.NotificationActivated += e =>
        {
            received = $"{e.Arguments}|{e.ButtonId}|{e.Input.GetValueOrDefault("reply")}";
            // The click arrives as soon as the activator is registered, before the page is ready; the render after the handler
            // must still reach the page.
            _ = Task.Run(async () =>
            {
                var shown = "";
                try
                {
                    await window.Ready;
                    for (var i = 0; i < 100 && shown != received && error.Length == 0; i++)
                    {
                        await Task.Delay(50);
                        using var text = System.Text.Json.JsonDocument.Parse(await window.ExecuteScriptAsync("document.body.textContent"));
                        shown = text.RootElement.GetString() ?? "";
                    }
                }
                catch (Exception failure) { if (error.Length == 0) error = failure.Message; }
                File.WriteAllText(ActivatedFile, error.Length > 0 ? "error: " + error : shown);
                await window.CloseAsync();
            });
        };
        _ = Task.Delay(TimeSpan.FromSeconds(60)).ContinueWith(_ => window.CloseAsync()); // Ends even if no click arrives.
        window.Run();
        return 0;
    }

    private static string Tags(string id) => string.Join(",", ToastNative.ShownTags(id).Order(StringComparer.Ordinal));

    // As Windows does: create the app's activator class out of process (here, from an MTA thread) and call Activate.
    private static unsafe void Click(string id, string arguments, params (string Key, string Value)[] input)
    {
        if (CoInitializeEx(0, 0) < 0) throw new InvalidOperationException("COM is not available on the test thread.");
        nint callback = 0;
        var strings = new List<nint>();
        try
        {
            var created = Win32.CoCreateInstance(ToastNative.Clsid(id), 0, 4, WindowsAbi.NotificationActivationCallback.Iid, out callback); // CLSCTX_LOCAL_SERVER
            if (created < 0) throw new InvalidOperationException($"Creating the activator failed (HRESULT 0x{created:X8}).");
            var data = stackalloc Win32.UserInputData[Math.Max(1, input.Length)];
            for (var i = 0; i < input.Length; i++)
            {
                data[i] = new Win32.UserInputData { Key = (char*)Marshal.StringToCoTaskMemUni(input[i].Key), Value = (char*)Marshal.StringToCoTaskMemUni(input[i].Value) };
                strings.Add((nint)data[i].Key); strings.Add((nint)data[i].Value);
            }
            int activated;
            fixed (char* model = id, invoked = arguments)
                activated = ((delegate* unmanaged[Stdcall]<nint, char*, char*, Win32.UserInputData*, uint, int>)Com.Method(callback, WindowsAbi.NotificationActivationCallback.Activate))(
                    callback, model, invoked, data, (uint)input.Length);
            if (activated < 0) throw new InvalidOperationException($"Activate failed (HRESULT 0x{activated:X8}).");
        }
        finally
        {
            foreach (var text in strings) Marshal.FreeCoTaskMem(text);
            Com.Release(ref callback);
            CoUninitialize();
        }
    }

    private static unsafe string? Read(string key, string name)
    {
        var buffer = new char[1024];
        var size = (uint)buffer.Length * 2;
        fixed (char* data = buffer)
            return RegGetValue(CurrentUser, key, name, 0x2, 0, data, ref size) == 0 ? new string(data, 0, (int)size / 2 - 1) : null; // RRF_RT_REG_SZ
    }
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not happen.");
    }
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("advapi32.dll", EntryPoint = "RegGetValueW", CharSet = CharSet.Unicode)]
    private static extern unsafe int RegGetValue(nint key, string subKey, string value, uint flags, nint type, char* data, ref uint size);
}
