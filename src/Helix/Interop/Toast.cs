using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WindowsAbi;

namespace Helix.Interop;

// Toast notifications through WinRT's ABI. An unpackaged app gets its identity from HKCU\Software\Classes\AppUserModelId\<id>
// (name, icon and COM activator), as the Windows App SDK does, so no Start menu shortcut is needed.
internal static unsafe class ToastNative
{
    private const string Manager = "Windows.UI.Notifications.ToastNotificationManager";
    private static readonly nint CurrentUser = unchecked((int)0x80000001);
    private static readonly HashSet<string> registered = new(StringComparer.OrdinalIgnoreCase);
    private static int sequence;

    /// <summary>The app user model ID: the resolved AppId without spaces, which Windows does not allow in one.</summary>
    internal static string ModelId(string? appId)
    {
        var id = AppIdentity.Resolve(appId).Replace(" ", "", StringComparison.Ordinal);
        return id.Length == 0 ? "Helix" : id.Length > 128 ? id[..128] : id;
    }

    /// <summary>The activator's CLSID: a version 8 (custom) UUID from two FNV-1a hashes of the model ID, so it is stable per app.</summary>
    internal static Guid Clsid(string modelId)
    {
        var name = "Helix.ToastActivator/" + modelId.ToUpperInvariant();
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, Hash(name, 0xCBF29CE484222325));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], Hash(name, 0x84222325CBF29CE4));
        bytes[7] = (byte)(bytes[7] & 0x0F | 0x80); // Version 8, in the high nibble of Data3 (little-endian in a Guid).
        bytes[8] = (byte)(bytes[8] & 0x3F | 0x80); // RFC 9562 variant.
        return new Guid(bytes);

        static ulong Hash(string text, ulong hash)
        {
            foreach (var c in text) { hash = (hash ^ (byte)c) * 0x100000001B3; hash = (hash ^ (byte)(c >> 8)) * 0x100000001B3; }
            return hash;
        }
    }

    private static string ModelKey(string modelId) => @"Software\Classes\AppUserModelId\" + modelId;
    private static string ServerKey(string modelId) => @"Software\Classes\CLSID\" + Clsid(modelId).ToString("B") + @"\LocalServer32";
    internal static string IconFile(string? appId) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.Resolve(appId), "notification-icon.png");

    /// <summary>Writes the app's name, icon and activator for Windows, once per process. Windows starts the executable with
    /// <paramref name="launchArgument"/> when a notification is clicked after the app exited.</summary>
    internal static void Register(string modelId, string? appId, string displayName, string? iconPath, string launchArgument)
    {
        lock (registered) if (!registered.Add(modelId)) return;
        try
        {
            var key = ModelKey(modelId);
            SetValue(key, "DisplayName", displayName);
            var icon = IconFile(appId);
            if (WriteIcon(iconPath, Environment.ProcessPath, icon)) SetValue(key, "IconUri", icon);
            SetValue(key, "CustomActivator", Clsid(modelId).ToString("B"));
            SetValue(ServerKey(modelId), null, $"\"{Environment.ProcessPath}\" {launchArgument}");
        }
        catch { lock (registered) registered.Remove(modelId); throw; }
    }
    private static void SetValue(string key, string? name, string value)
    {
        var result = RegSetKeyValue(CurrentUser, key, name, 1, value, (uint)(value.Length + 1) * 2); // REG_SZ
        if (result != 0) throw new InvalidOperationException($"Could not register the app for notifications (error {result} writing HKCU\\{key}).");
    }
    internal static bool HasActivator(string modelId)
    {
        uint size = 0;
        return RegGetValue(CurrentUser, ServerKey(modelId), "", 0x2, 0, null, ref size) == 0; // RRF_RT_REG_SZ
    }
    internal static void Unregister(string? appId)
    {
        var modelId = ModelId(appId);
        try { Clear(modelId); } catch (InvalidOperationException) { /* Nothing shown, or notifications unavailable. */ }
        RegDeleteTree(CurrentUser, ModelKey(modelId));
        RegDeleteTree(CurrentUser, @"Software\Classes\CLSID\" + Clsid(modelId).ToString("B"));
        try { File.Delete(IconFile(appId)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        lock (registered) registered.Remove(modelId);
    }

    internal static void Show(string modelId, Notification notification, string xml)
    {
        using var apartment = Apartment.Enter();
        nint document = 0, xmlDocument = 0, factory = 0, toast = 0, toast2 = 0, toast4 = 0, values = 0, value = 0, reference = 0, data = 0, notifier = 0;
        try
        {
            document = Activate("Windows.Data.Xml.Dom.XmlDocument", Abi.XmlDocumentIO.Iid);
            using (var text = new HString(xml)) Check(Com.SetPointer(document, Abi.XmlDocumentIO.LoadXml, text.Handle));
            xmlDocument = Com.Query(document, Abi.XmlDocument.Iid);
            factory = Factory("Windows.UI.Notifications.ToastNotification", Abi.ToastNotificationFactory.Iid);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Com.Method(factory, Abi.ToastNotificationFactory.CreateToastNotification))(factory, xmlDocument, &toast));
            toast2 = Com.Query(toast, Abi.ToastNotification2.Iid);
            if (notification.Tag is { } tag)
            {
                using (var text = new HString(tag)) Check(Com.SetPointer(toast2, Abi.ToastNotification2.put_Tag, text.Handle));
                using var group = new HString(ToastXml.Group); Check(Com.SetPointer(toast2, Abi.ToastNotification2.put_Group, group.Handle));
            }
            if (notification.SuppressPopup) Check(Com.SetInt(toast2, Abi.ToastNotification2.put_SuppressPopup, 1));
            if (notification.ExpiresAfter is { } after)
            {
                values = Factory("Windows.Foundation.PropertyValue", Abi.PropertyValueStatics.Iid);
                var time = DateTime.UtcNow.Add(after).ToFileTimeUtc(); // Windows.Foundation.DateTime counts 100 ns from 1601, as FILETIME does.
                Check(((delegate* unmanaged[Stdcall]<nint, long, nint*, int>)Com.Method(values, Abi.PropertyValueStatics.CreateDateTime))(values, time, &value));
                reference = Com.Query(value, Abi.DateTimeReference.Iid);
                Check(Com.SetPointer(toast, Abi.ToastNotification.put_ExpirationTime, reference));
            }
            if (notification.Progress is { } progress)
            {
                data = Data(progress);
                toast4 = Com.Query(toast, Abi.ToastNotification4.Iid);
                Check(Com.SetPointer(toast4, Abi.ToastNotification4.put_Data, data));
            }
            notifier = Notifier(modelId);
            Check(Com.SetPointer(notifier, Abi.ToastNotifier.Show, toast));
        }
        catch (ComCallException e) { throw Failed("show the notification", e); }
        finally
        {
            Com.Release(ref notifier); Com.Release(ref data); Com.Release(ref toast4); Com.Release(ref reference); Com.Release(ref value); Com.Release(ref values);
            Com.Release(ref toast2); Com.Release(ref toast); Com.Release(ref factory); Com.Release(ref xmlDocument); Com.Release(ref document);
        }
    }

    /// <summary>Returns false when no notification with the tag is shown.</summary>
    internal static bool Update(string modelId, string tag, NotificationProgress progress)
    {
        using var apartment = Apartment.Enter();
        nint data = 0, notifier = 0, notifier2 = 0;
        try
        {
            data = Data(progress);
            notifier = Notifier(modelId);
            notifier2 = Com.Query(notifier, Abi.ToastNotifier2.Iid);
            int result;
            using var text = new HString(tag);
            using var group = new HString(ToastXml.Group);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int*, int>)Com.Method(notifier2, Abi.ToastNotifier2.UpdateWithTagAndGroup))(notifier2, data, text.Handle, group.Handle, &result));
            return result == 0; // NotificationUpdateResult: Succeeded, Failed, NotificationNotFound
        }
        catch (ComCallException e) { throw Failed("update the notification", e); }
        finally { Com.Release(ref notifier2); Com.Release(ref notifier); Com.Release(ref data); }
    }

    internal static void Remove(string modelId, string tag) => WithHistory("remove the notification", history =>
    {
        using var text = new HString(tag);
        using var group = new HString(ToastXml.Group);
        using var id = new HString(modelId);
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)Com.Method(history, Abi.ToastNotificationHistory.RemoveGroupedTagWithId))(history, text.Handle, group.Handle, id.Handle));
    });
    internal static void Clear(string modelId) => WithHistory("clear the notifications", history =>
    {
        using var id = new HString(modelId);
        Check(Com.SetPointer(history, Abi.ToastNotificationHistory.ClearWithId, id.Handle));
    });
    /// <summary>For tests: the tags of the app's notifications in the notification center.</summary>
    internal static string[] ShownTags(string modelId)
    {
        var tags = new List<string>();
        WithHistory("read the notification history", history =>
        {
            nint history2 = 0, view = 0;
            try
            {
                history2 = Com.Query(history, Abi.ToastNotificationHistory2.Iid);
                using (var id = new HString(modelId))
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Com.Method(history2, Abi.ToastNotificationHistory2.GetHistoryWithId))(history2, id.Handle, &view));
                var count = (uint)Com.GetInt(view, Abi.ToastNotificationView.get_Size);
                for (uint i = 0; i < count; i++)
                {
                    nint toast = 0, toast2 = 0, tag = 0;
                    try
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Com.Method(view, Abi.ToastNotificationView.GetAt))(view, i, &toast));
                        toast2 = Com.Query(toast, Abi.ToastNotification2.Iid);
                        tag = Com.GetPointer(toast2, Abi.ToastNotification2.get_Tag);
                        tags.Add(HString.Read(tag));
                    }
                    finally { WindowsDeleteString(tag); Com.Release(ref toast2); Com.Release(ref toast); }
                }
            }
            finally { Com.Release(ref view); Com.Release(ref history2); }
        });
        return [.. tags];
    }
    private static void WithHistory(string what, Action<nint> use)
    {
        using var apartment = Apartment.Enter();
        nint statics = 0, history = 0;
        try
        {
            statics = Factory(Manager, Abi.ToastNotificationManagerStatics2.Iid);
            history = Com.GetPointer(statics, Abi.ToastNotificationManagerStatics2.get_History);
            use(history);
        }
        catch (ComCallException e) { throw Failed(what, e); }
        finally { Com.Release(ref history); Com.Release(ref statics); }
    }

    private static nint Notifier(string modelId)
    {
        var statics = Factory(Manager, Abi.ToastNotificationManagerStatics.Iid);
        try
        {
            nint notifier = 0;
            using var id = new HString(modelId);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Com.Method(statics, Abi.ToastNotificationManagerStatics.CreateToastNotifierWithId))(statics, id.Handle, &notifier));
            return notifier;
        }
        finally { Com.Release(ref statics); }
    }
    // NotificationData for the progress element's bindings, sequenced so Windows never applies an older update over a newer one.
    private static nint Data(NotificationProgress progress)
    {
        var data = Activate("Windows.UI.Notifications.NotificationData", Abi.NotificationData.Iid);
        nint map = 0;
        try
        {
            map = Com.GetPointer(data, Abi.NotificationData.get_Values);
            foreach (var (key, value) in ToastXml.ProgressValues(progress))
            {
                using var name = new HString(key);
                using var text = new HString(value);
                byte replaced;
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, byte*, int>)Com.Method(map, Abi.StringMap.Insert))(map, name.Handle, text.Handle, &replaced));
            }
            Check(Com.SetInt(data, Abi.NotificationData.put_SequenceNumber, Interlocked.Increment(ref sequence)));
            return data;
        }
        catch { Com.Release(ref data); throw; }
        finally { Com.Release(ref map); }
    }

    private static nint Factory(string className, Guid iid)
    {
        using var name = new HString(className);
        Check(RoGetActivationFactory(name.Handle, iid, out var factory));
        return factory;
    }
    private static nint Activate(string className, Guid iid)
    {
        using var name = new HString(className);
        Check(RoActivateInstance(name.Handle, out var instance));
        try { return Com.Query(instance, iid); } finally { Com.Release(ref instance); }
    }
    private static void Check(int result) => Com.Check(result);
    private static InvalidOperationException Failed(string what, ComCallException e) =>
        new($"Windows could not {what} (HRESULT 0x{e.Result:X8}).", e);

    private readonly ref struct HString
    {
        internal readonly nint Handle;
        internal HString(string text)
        {
            fixed (char* value = text) Check(WindowsCreateString(value, (uint)text.Length, out Handle));
        }
        public void Dispose() { if (Handle != 0) WindowsDeleteString(Handle); }
        internal static string Read(nint value)
        {
            uint length;
            var text = WindowsGetStringRawBuffer(value, &length);
            return text == null ? "" : new string(text, 0, (int)length);
        }
    }
    /// <summary>The icon Windows shows in the notification's header, as a 64-pixel PNG, from an .ico file (WindowOptions.IconPath)
    /// or else the executable's first icon. Returns false when there is none.</summary>
    internal static bool WriteIcon(string? iconPath, string? executable, string file)
    {
        const int size = 64;
        nint icon = 0;
        if (iconPath is not null) icon = LoadImage(0, Path.GetFullPath(iconPath), 1, size, size, 0x10); // IMAGE_ICON, LR_LOADFROMFILE
        else if (executable is not null && SHDefExtractIcon(executable, 0, 0, &icon, null, size) != 0) icon = 0; // S_FALSE: no icon
        if (icon == 0) return false;
        try
        {
            if (IconPixels(icon, out var width, out var height) is not { } pixels) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Png(width, height, pixels));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally { DestroyIcon(icon); }
    }
    // Straight-alpha 0xAARRGGBB pixels, top row first. Icons without an alpha channel take it from their mask.
    private static uint[]? IconPixels(nint icon, out int width, out int height)
    {
        width = height = 0;
        if (GetIconInfo(icon, out var info) == 0) return null;
        var dc = CreateCompatibleDC(0);
        try
        {
            if (info.Color == 0) return null; // A monochrome icon.
            var header = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader) };
            if (GetDIBits(dc, info.Color, 0, 0, null, &header, 0) == 0) return null;
            (width, height) = (header.Width, Math.Abs(header.Height));
            var pixels = Read(dc, info.Color, width, height);
            if (Array.TrueForAll(pixels, p => p >> 24 == 0))
            {
                var mask = Read(dc, info.Mask, width, height);
                for (var i = 0; i < pixels.Length; i++) pixels[i] = (mask[i] & 0xFFFFFF) == 0 ? pixels[i] | 0xFF000000 : 0;
            }
            return pixels;
        }
        finally
        {
            DeleteDC(dc);
            if (info.Color != 0) DeleteObject(info.Color);
            if (info.Mask != 0) DeleteObject(info.Mask);
        }

        static uint[] Read(nint dc, nint bitmap, int width, int height)
        {
            var header = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var pixels = new uint[width * height];
            fixed (uint* bits = pixels) GetDIBits(dc, bitmap, 0, (uint)height, bits, &header, 0);
            return pixels;
        }
    }

    /// <summary>An RGBA PNG with stored (uncompressed) deflate blocks: a few kilobytes for an icon, and no compressor in the binary.</summary>
    internal static byte[] Png(int width, int height, uint[] argb)
    {
        var raw = new byte[height * (width * 4 + 1)];
        for (int y = 0, at = 0; y < height; y++)
        {
            raw[at++] = 0; // Filter: none.
            for (var x = 0; x < width; x++)
            {
                var pixel = argb[y * width + x];
                raw[at++] = (byte)(pixel >> 16); raw[at++] = (byte)(pixel >> 8); raw[at++] = (byte)pixel; raw[at++] = (byte)(pixel >> 24);
            }
        }
        var zlib = new MemoryStream();
        zlib.Write([0x78, 0x01]);
        var offset = 0;
        do
        {
            var length = Math.Min(65535, raw.Length - offset);
            zlib.WriteByte(offset + length == raw.Length ? (byte)1 : (byte)0);
            zlib.Write([(byte)length, (byte)(length >> 8), (byte)~length, (byte)(~length >> 8)]);
            zlib.Write(raw, offset, length);
            offset += length;
        } while (offset < raw.Length);
        uint a = 1, b = 0;
        foreach (var value in raw) { a = (a + value) % 65521; b = (b + a) % 65521; }
        Span<byte> adler = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(adler, b << 16 | a);
        zlib.Write(adler);

        var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = 6; // 8 bits per channel, RGBA
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "IDAT"u8, zlib.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }
    private static void Chunk(MemoryStream png, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number); png.Write(type); png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(~0u, type), data));
        png.Write(number);
    }
    internal static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}

// The COM class Windows creates to deliver a click: registered on the UI thread, so Activate arrives there through the message
// loop. The factory and callback are static objects that live as long as the process.
internal static unsafe class ToastActivator
{
    private sealed class App { internal uint Cookie; internal int Thread; internal DesktopWindow? Receiver; }
    private static readonly Dictionary<string, App> apps = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Guid Unknown = new(0u, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46);
    private static nint factory, callback;

    /// <summary>The window that receives clicks: the one later launches reach.</summary>
    internal static void SetReceiver(string modelId, DesktopWindow window)
    {
        lock (apps) { if (!apps.TryGetValue(modelId, out var app)) apps[modelId] = app = new(); app.Receiver = window; }
    }
    /// <summary>Registers the class object, once per app. Call on the receiving window's UI thread.</summary>
    internal static void Start(string modelId)
    {
        lock (apps)
        {
            if (!apps.TryGetValue(modelId, out var app)) apps[modelId] = app = new();
            if (app.Cookie != 0) return;
            if (factory == 0) (factory, callback) = (Create(&QueryFactory, (nint)(delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)&CreateInstance,
                (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&LockServer), Create(&QueryCallback, (nint)(delegate* unmanaged[Stdcall]<nint, char*, char*, UserInputData*, uint, int>)&Activate));
            Com.Check(CoRegisterClassObject(ToastNative.Clsid(modelId), factory, 4, 1, out app.Cookie)); // CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE
            app.Thread = Environment.CurrentManagedThreadId;
        }
    }
    /// <summary>Revokes the class object when its UI thread's message loop ends.</summary>
    internal static void Stop()
    {
        lock (apps)
            foreach (var app in apps.Values)
                if (app.Cookie != 0 && app.Thread == Environment.CurrentManagedThreadId) { CoRevokeClassObject(app.Cookie); app.Cookie = 0; }
    }
    internal static bool Started(string modelId) { lock (apps) return apps.TryGetValue(modelId, out var app) && app.Cookie != 0; }

    private static nint Create(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> query, params nint[] methods)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)((3 + methods.Length) * sizeof(nint)));
        table[0] = (nint)query;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Count;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Count;
        for (var i = 0; i < methods.Length; i++) table[3 + i] = methods[i];
        var instance = (nint*)NativeMemory.Alloc((nuint)sizeof(nint));
        *instance = (nint)table;
        return (nint)instance;
    }
    // Static objects are never freed, so references are not counted.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Count(nint self) => 1;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryFactory(nint self, Guid* iid, nint* value) => Query(self, iid, value, Abi.ClassFactory.Iid);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryCallback(nint self, Guid* iid, nint* value) => Query(self, iid, value, Abi.NotificationActivationCallback.Iid);
    private static int Query(nint self, Guid* iid, nint* value, Guid supported)
    {
        if (value == null || iid == null) return unchecked((int)0x80004003); // E_POINTER
        if (*iid != Unknown && *iid != supported) { *value = 0; return unchecked((int)0x80004002); } // E_NOINTERFACE
        *value = self;
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateInstance(nint self, nint outer, Guid* iid, nint* value)
    {
        if (value != null) *value = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        return Query(callback, iid, value, Abi.NotificationActivationCallback.Iid);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int LockServer(nint self, int locked) => 0;
    // Windows waits for this call, so it only queues the event on the receiving window.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Activate(nint self, char* modelId, char* invoked, UserInputData* data, uint count)
    {
        try
        {
            var (arguments, button) = ToastXml.DecodeArguments(invoked == null ? "" : new string(invoked));
            var input = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++) input[new string(data[i].Key)] = data[i].Value == null ? "" : new string(data[i].Value);
            DesktopWindow? receiver;
            lock (apps)
                receiver = modelId != null && apps.TryGetValue(new string(modelId), out var app) ? app.Receiver
                    : apps.Count == 1 ? apps.Values.First().Receiver : null;
            receiver?.OnNotificationActivated(new NotificationActivatedEventArgs(arguments, button, input));
            return 0;
        }
        catch (Exception e) { return e.HResult; }
    }
}
