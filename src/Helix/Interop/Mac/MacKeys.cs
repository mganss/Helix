using System.Runtime.InteropServices;

namespace Helix.Interop.Mac;

/// <summary>Keys on macOS. Helix's combinations are written for Windows: in menus and hotkeys ctrl is ⌘ (Command), alt is ⌥
/// (Option), shift is ⇧ and win is ⌃ (Control), as Mac apps place the shortcuts Windows apps put on Ctrl.</summary>
internal static class MacKeys
{
    internal const nint Shift = 1 << 17, Control = 1 << 18, Option = 1 << 19, Command = 1 << 20;

    /// <summary>The key equivalent and modifier mask of an NSMenuItem for "ctrl+shift+s".</summary>
    internal static (string Key, nint Mask) Equivalent(string keys)
    {
        var (modifiers, key) = DesktopWindow.ParseHotKey(keys);
        nint mask = ((modifiers & 2) != 0 ? Command : 0) | ((modifiers & 1) != 0 ? Option : 0) | ((modifiers & 4) != 0 ? Shift : 0) | ((modifiers & 8) != 0 ? Control : 0);
        var text = key switch
        {
            13 => "\r", 27 => "\u001b", 9 => "\t", 8 => "\b", 32 => " ",
            46 => "", 45 => "", 38 => "", 40 => "", 37 => "", 39 => "", // Delete, Insert (Help), arrows
            36 => "", 35 => "", 33 => "", 34 => "", // Home, End, Page Up, Page Down
            >= 112 and <= 135 => ((char)(0xF704 + key - 112)).ToString(), // NSF1FunctionKey...
            >= 'A' and <= 'Z' => ((char)(key + 32)).ToString(),
            0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
            _ => ((char)key).ToString(),
        };
        return (text, mask);
    }

    /// <summary>The Carbon modifiers (cmdKey, shiftKey, optionKey, controlKey) of MOD_* flags.</summary>
    internal static uint CarbonModifiers(uint modifiers) =>
        ((modifiers & 2) != 0 ? 1u << 8 : 0) | ((modifiers & 4) != 0 ? 1u << 9 : 0) | ((modifiers & 1) != 0 ? 1u << 11 : 0) | ((modifiers & 8) != 0 ? 1u << 12 : 0);

    /// <summary>The virtual key code (kVK_*, from HIToolbox's Events.h) of a Windows virtual key, or -1.</summary>
    internal static int KeyCode(uint key) => key switch
    {
        'A' => 0x00, 'S' => 0x01, 'D' => 0x02, 'F' => 0x03, 'H' => 0x04, 'G' => 0x05, 'Z' => 0x06, 'X' => 0x07, 'C' => 0x08, 'V' => 0x09,
        'B' => 0x0B, 'Q' => 0x0C, 'W' => 0x0D, 'E' => 0x0E, 'R' => 0x0F, 'Y' => 0x10, 'T' => 0x11, '1' => 0x12, '2' => 0x13, '3' => 0x14,
        '4' => 0x15, '6' => 0x16, '5' => 0x17, 0xBB => 0x18, '9' => 0x19, '7' => 0x1A, 0xBD => 0x1B, '8' => 0x1C, '0' => 0x1D, 0xDD => 0x1E,
        'O' => 0x1F, 'U' => 0x20, 0xDB => 0x21, 'I' => 0x22, 'P' => 0x23, 13 => 0x24, 'L' => 0x25, 'J' => 0x26, 0xDE => 0x27, 'K' => 0x28,
        0xBA => 0x29, 0xDC => 0x2A, 0xBC => 0x2B, 0xBF => 0x2C, 'N' => 0x2D, 'M' => 0x2E, 0xBE => 0x2F, 9 => 0x30, 32 => 0x31, 0xC0 => 0x32,
        8 => 0x33, 27 => 0x35,
        112 => 0x7A, 113 => 0x78, 114 => 0x63, 115 => 0x76, 116 => 0x60, 117 => 0x61, 118 => 0x62, 119 => 0x64, 120 => 0x65, 121 => 0x6D,
        122 => 0x67, 123 => 0x6F, 124 => 0x69, 125 => 0x6B, 126 => 0x71, 127 => 0x6A, 128 => 0x40, 129 => 0x4F, 130 => 0x50, 131 => 0x5A,
        45 => 0x72, 36 => 0x73, 33 => 0x74, 46 => 0x75, 35 => 0x77, 34 => 0x79, 37 => 0x7B, 39 => 0x7C, 40 => 0x7D, 38 => 0x7E,
        _ => -1,
    };
}

/// <summary>Global hotkeys through Carbon's RegisterEventHotKey, which needs no accessibility permission.</summary>
internal static unsafe partial class MacHotKeys
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [StructLayout(LayoutKind.Sequential)] private struct EventHotKeyId { internal uint Signature, Id; }
    [StructLayout(LayoutKind.Sequential)] private struct EventTypeSpec { internal uint Class, Kind; }
    [LibraryImport(Carbon)] private static partial int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyId id, nint target, uint options, nint* hotKey);
    [LibraryImport(Carbon)] private static partial int UnregisterEventHotKey(nint hotKey);
    [LibraryImport(Carbon)] private static partial nint GetApplicationEventTarget();
    [LibraryImport(Carbon)] private static partial int InstallEventHandler(nint target, nint handler, nuint count, EventTypeSpec* types, nint data, nint* handlerRef);
    [LibraryImport(Carbon)] private static partial int GetEventParameter(nint e, uint name, uint type, uint* actualType, nuint size, nuint* actualSize, void* data);
    private const uint Signature = 0x484C5858; // 'HLXX'
    private static readonly Dictionary<uint, (CocoaHost Host, int Id, nint Ref)> registered = [];
    private static uint next;
    private static bool installed;

    /// <summary>0, or 1409 (ERROR_HOTKEY_ALREADY_REGISTERED) when another app holds the combination, or 87 for a key macOS lacks.</summary>
    internal static int Register(CocoaHost host, int id, uint modifiers, uint key)
    {
        var code = MacKeys.KeyCode(key);
        if (code < 0) return 87; // ERROR_INVALID_PARAMETER
        if (!installed)
        {
            var spec = new EventTypeSpec { Class = 0x6B657962, Kind = 5 }; // kEventClassKeyboard 'keyb', kEventHotKeyPressed
            nint handler;
            InstallEventHandler(GetApplicationEventTarget(), (nint)(delegate* unmanaged<nint, nint, nint, int>)&Pressed, 1, &spec, 0, &handler);
            installed = true;
        }
        var number = ++next;
        nint hotKey;
        var status = RegisterEventHotKey((uint)code, MacKeys.CarbonModifiers(modifiers), new EventHotKeyId { Signature = Signature, Id = number }, GetApplicationEventTarget(), 0, &hotKey);
        if (status != 0) return status == -9878 ? 1409 : status; // eventHotKeyExistsErr
        registered[number] = (host, id, hotKey);
        return 0;
    }
    internal static void Unregister(CocoaHost host, int id)
    {
        foreach (var (number, entry) in registered)
            if (entry.Host == host && entry.Id == id) { UnregisterEventHotKey(entry.Ref); registered.Remove(number); return; }
    }
    [UnmanagedCallersOnly]
    private static int Pressed(nint call, nint e, nint data)
    {
        EventHotKeyId id;
        if (GetEventParameter(e, 0x2D2D2D2D, 0x686B6964, null, (nuint)sizeof(EventHotKeyId), null, &id) != 0) return -9874; // kEventParamDirectObject '----', typeEventHotKeyID 'hkid'; eventNotHandledErr
        if (id.Signature != Signature || !registered.TryGetValue(id.Id, out var entry)) return -9874;
        var pool = ObjC.objc_autoreleasePoolPush();
        try { entry.Host.HotKeyPressed(entry.Id); } catch { } finally { ObjC.objc_autoreleasePoolPop(pool); }
        CocoaHost.Wake();
        return 0;
    }
}
