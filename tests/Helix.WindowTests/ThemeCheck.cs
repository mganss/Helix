using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Opt-in (HELIX_TEST_THEME=1), because it changes the user's Windows app theme for a few seconds: flips light/dark,
// tells Windows (as the Settings app does), checks that the window follows, then restores the original theme.
internal static class ThemeCheck
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    internal static bool Ran { get; private set; }

    internal static async Task RunAsync(DesktopWindow window, Func<string, string, Task> waitFor)
    {
        if (Environment.GetEnvironmentVariable("HELIX_TEST_THEME") != "1" || !OperatingSystem.IsWindows()) return;
        using var personalize = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key, writable: true) ?? throw new InvalidOperationException("No theme settings.");
        var original = personalize.GetValue("AppsUseLightTheme") as int? ?? 1;
        var changes = new List<SystemTheme>();
        void Record(SystemTheme theme) { lock (changes) changes.Add(theme); }
        window.ThemeChanged += Record;
        try
        {
            personalize.SetValue("AppsUseLightTheme", original == 0 ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
            Broadcast();
            var flipped = original == 0 ? "light" : "dark";
            await waitFor("document.documentElement.dataset.systemTheme", $"\"{flipped}\"");
            lock (changes) if (changes.Count == 0 || changes[^1].Name != flipped) throw new InvalidOperationException("ThemeChanged was not raised.");
        }
        finally
        {
            personalize.SetValue("AppsUseLightTheme", original, Microsoft.Win32.RegistryValueKind.DWord);
            Broadcast();
            window.ThemeChanged -= Record;
        }
        await waitFor("document.documentElement.dataset.systemTheme", $"\"{(original == 0 ? "dark" : "light")}\"");
        Ran = true;
    }

    private static void Broadcast()
    {
        var text = Marshal.StringToHGlobalUni("ImmersiveColorSet");
        try { SendMessageTimeout(0xFFFF, 0x1A, 0, text, 2, 2000, out _); } // HWND_BROADCAST, WM_SETTINGCHANGE, SMTO_ABORTIFHUNG
        finally { Marshal.FreeHGlobal(text); }
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);
}
