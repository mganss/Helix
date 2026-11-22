using System.Runtime.InteropServices;
using System.Text;

namespace Helix.WindowTests;

// Find in page on text the view renders (a render would remove text added by script): match counts with each option, stepping
// through matches with FindChanged and the render after it, a new search starting at the top, stopping, and the find bar, which
// WebView2 shows as windows of its own.
internal static class FindChecks
{
    internal static async Task Run(DesktopWindow window, ProbeState state, Func<string, string, Task> waitFor)
    {
        void Changed(FindStatus status) => state.Find = status;
        window.FindChanged += Changed;
        state.FindText = "helixfind one, helixfind two, HelixFind three, helixfindx four";
        await window.RefreshAsync();
        try
        {
            async Task Expect(string what, FindStatus status, bool reported = true)
            {
                await waitFor("document.getElementById('find-status').textContent", $"\"{status.Match}/{status.Count}\"");
                // After Stop, WebView2 still reports the last search; the window reports 0 of 0 itself.
                Require(!reported || await window.FindStatusForTest() == status, $"{what}: WebView2 reports {await window.FindStatusForTest()}, expected {status}.");
            }
            var before = BrowserWindows();
            var windowsFindBar = OperatingSystem.IsWindows();
            Require(await window.FindAsync("helixfind") == 4, "FindAsync did not return 4 matches.");
            await Expect("find", new(1, 4));
            // WebKitGTK has no find bar of its own; Linux apps show their own.
            for (var i = 0; i < 50 && windowsFindBar && !BrowserWindows().Except(before).Any(); i++) await Task.Delay(100);
            Require(!windowsFindBar || BrowserWindows().Except(before).Any(), "The find bar did not open.");
            window.FindNext(); await Expect("next", new(2, 4));
            window.FindNext(); window.FindNext(); await Expect("next twice", new(4, 4));
            window.FindNext(); await Expect("next after the last match", new(1, 4));
            window.FindPrevious(); await Expect("previous before the first match", new(4, 4));
            window.FindNext(); window.FindNext(); await Expect("next from the last match", new(2, 4));
            // The same search again starts at the top, where WebView2 alone would continue to the third match.
            Require(await window.FindAsync("helixfind") == 4, "Searching again did not return 4 matches.");
            await Expect("the same search again", new(1, 4));
            Require(await window.FindAsync("HelixFind", new() { CaseSensitive = true }) == 1, "A case-sensitive search did not return 1 match.");
            await Expect("case-sensitive", new(1, 1));
            // WebKit matches at word starts, so "helixfindx" counts there too.
            var words = OperatingSystem.IsLinux() ? 4 : 3;
            Require(await window.FindAsync("helixfind", new() { WholeWord = true, ShowFindBar = false }) == words, $"A whole-word search did not return {words} matches.");
            await Expect("whole words", new(1, words));
            for (var i = 0; i < 50 && BrowserWindows().Except(before).Any(); i++) await Task.Delay(100);
            Require(!BrowserWindows().Except(before).Any(), "The find bar stayed open with ShowFindBar = false.");
            Require(await window.FindAsync("helixfind-nowhere") == 0, "A search without matches did not return 0.");
            await Expect("no matches", new(0, 0));
            Require(await window.FindAsync("").WaitAsync(TimeSpan.FromSeconds(10)) == 0, "An empty search did not return 0.");
            await Expect("an empty search", new(0, 0));
            window.FindNext(); window.FindPrevious(); // Nothing to step through: ignored.
            Require(await window.FindAsync("helixfind") == 4, "A search after an empty one did not return 4 matches.");
            await Expect("search after an empty one", new(1, 4));
            window.StopFind();
            await Expect("stop", new(0, 0), reported: false);
            for (var i = 0; i < 50 && BrowserWindows().Except(before).Any(); i++) await Task.Delay(100);
            Require(!BrowserWindows().Except(before).Any(), "The find bar stayed open after StopFind.");
            window.FindNext(); window.StopFind(); // Without a search: ignored.
            await Task.Delay(300);
            await Expect("next after stop", new(0, 0), reported: false);
        }
        finally
        {
            window.FindChanged -= Changed;
            state.FindText = null;
            await window.RefreshAsync();
        }
    }

    // Visible top-level Chromium windows of all processes; the find bar adds some to the browser's processes.
    private static List<nint> BrowserWindows()
    {
        var result = new List<nint>();
        if (!OperatingSystem.IsWindows()) return result; // WebKitGTK has no find bar window.
        EnumWindows((hwnd, _) =>
        {
            var name = new StringBuilder(64);
            if (IsWindowVisible(hwnd) && GetClassName(hwnd, name, name.Capacity) > 0 && name.ToString().StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal)) result.Add(hwnd);
            return true;
        }, 0);
        return result;
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private delegate bool EnumProc(nint hwnd, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int size);
}
