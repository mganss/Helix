namespace Helix.WindowTests;

// Hot reload in a real window, without dotnet watch (scripts/hot-reload.ps1 runs that): assets served from their source folder
// and swapped in the page, a render after an applied edit, and a changed script reloading the page, which renders again.
internal static class HotReloadChecks
{
    internal static async Task Run(DesktopWindow window, ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        var folder = Directory.CreateTempSubdirectory("helix-hot-").FullName;
        var status = state.Status;
        try
        {
            File.WriteAllText(Path.Combine(folder, "hot.css"), ":root { --hot: 1; }");
            window.EnableHotReload(folder);
            state.HotAssets = true;
            await window.RefreshAsync();
            await waitFor("getComputedStyle(document.documentElement).getPropertyValue('--hot')", "\"1\"");
            // Files the folder does not have still come from the executable.
            await script("fetch('/sub%20dir/probe.css').then(r => window.hotFallback = r.status)");
            await waitFor("window.hotFallback", "200");
            await script("window.hotMark = 1; window.hotRenders = 0; addEventListener('helixrender', () => window.hotRenders++)");

            // A saved stylesheet is swapped in once it has loaded, without reloading the page.
            File.WriteAllText(Path.Combine(folder, "hot.css"), ":root { --hot: 2; }");
            await waitFor("getComputedStyle(document.documentElement).getPropertyValue('--hot')", "\"2\"");
            const string link = "document.querySelector('link[href^=\"/hot.css\"]').getAttribute('href')";
            await waitFor($"[window.hotMark, document.querySelectorAll('link[href^=\"/hot.css\"]').length, {link}].join()", "\"1,1,/hot.css?helix-v=1\"");
            // A render keeps the versioned URL: the old file does not come back and the new one is not fetched again.
            await window.RefreshAsync();
            await waitFor("window.hotRenders", "1");
            // WebKit records no Resource Timing entries for the app scheme, so the fetch count is checked where there are some.
            await expect($"[{link}, getComputedStyle(document.documentElement).getPropertyValue('--hot'), performance.getEntriesByType('resource').filter(e => e.name.includes('/hot.css')).length].join()",
                !OperatingSystem.IsWindows() ? "\"/hot.css?helix-v=1,2,0\"" : "\"/hot.css?helix-v=1,2,2\"");

            // After an edit is applied, every tracked window renders, showing model changes no handler rendered.
            state.Status = "edited";
            HotReload.RefreshAll();
            await waitFor("document.getElementById('outside').textContent + '|' + window.hotMark", "\"outside edited|1\"");

            // A changed script reloads the page. The reloaded page shows the first render's markup until the host renders it again.
            File.WriteAllText(Path.Combine(folder, "hot.js"), "window.hotScript = 1;");
            await WaitThroughReload(window, "window.hotMark === undefined && !!window.helix && document.getElementById('outside').textContent", "\"outside edited\"");
            await waitFor($"{link} + '|' + getComputedStyle(document.documentElement).getPropertyValue('--hot')", "\"/hot.css|2\"");
        }
        finally
        {
            state.HotAssets = false;
            state.Status = status;
            await window.RefreshAsync();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } // The watcher may still hold it.
        }
    }

    // Script calls may fail while the page navigates.
    private static async Task WaitThroughReload(DesktopWindow window, string expression, string expected)
    {
        var actual = "";
        for (var i = 0; i < 200; i++)
        {
            try { if ((actual = await window.ExecuteScriptAsync(expression)) == expected) return; }
            catch (InvalidOperationException) { }
            await Task.Delay(50);
        }
        throw new InvalidOperationException($"Expected {expression} to be {expected} after the reload, was {actual}.");
    }
}
