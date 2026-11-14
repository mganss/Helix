using System.Runtime.InteropServices;
using System.Text.Json;
using Helix.Probe;

internal static partial class BorderChecks
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")] private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, uint message, nuint wp, nint lp);

    internal static async Task SetViewportAsync(HelixProbe app, int width, int height)
    {
        var window = app.WindowHandle;
        var context = SetThreadDpiAwarenessContext(-4);
        try
        {
            var dpi = GetDpiForWindow(window);
            SetWindowPos(window, 0, 0, 0, (int)(width * dpi / 96), (int)(height * dpi / 96), 0x16);
        }
        finally { SetThreadDpiAwarenessContext(context); }
        await app.WaitForAsync("innerWidth", width.ToString());
    }

    internal static async Task RunAsync(HelixProbe app)
    {
        var window = app.WindowHandle;
        var context = SetThreadDpiAwarenessContext(-4);
        GetWindowRect(window, out var original);
        var dpi = GetDpiForWindow(window);
        SetThreadDpiAwarenessContext(context);
        try
        {
            SendMessage(window, 0x231, 0, 0);
            for (var step = 0; step < 10; step++)
            {
                var width = (int)(850 * dpi / 96) + step;
                context = SetThreadDpiAwarenessContext(-4);
                try { SetWindowPos(window, 0, 0, 0, width, (int)(640 * dpi / 96), 0x16); }
                finally { SetThreadDpiAwarenessContext(context); }
                await Task.Delay(80);
                await app.WaitForAsync($"Math.abs(visualViewport.width * devicePixelRatio - {width}) <= devicePixelRatio", "true");
                var screenshot = await app.ScreenshotAsync();
                var data = Convert.ToBase64String(screenshot);
                var result = await app.EvalAsync($$"""
                    (async () => {
                        const image = new Image(); image.src = 'data:image/png;base64,{{data}}'; await image.decode();
                        const canvas = document.createElement('canvas'); canvas.width = image.width; canvas.height = image.height;
                        const ctx = canvas.getContext('2d'); ctx.drawImage(image, 0, 0);
                        const color = getComputedStyle(document.body).borderRightColor.match(/\d+/g).slice(0, 3).map(Number);
                        const edge = x => [...ctx.getImageData(x, Math.floor(image.height / 2), 1, 1).data].slice(0, 3);
                        const left = [0, 1, 2].map(edge), right = [{{width}} - 3, {{width}} - 2, {{width}} - 1].map(edge);
                        const matches = pixels => pixels.some(p => p.every((v, i) => Math.abs(v - color[i]) <= 1));
                        return {ok: matches(left) && matches(right), nativeWidth: {{width}}, screenshotWidth: image.width, left, right, color};
                    })()
                    """);
                using var pixels = JsonDocument.Parse(result);
                if (!pixels.RootElement.GetProperty("ok").GetBoolean())
                {
                    await File.WriteAllBytesAsync("artifacts/workbench-border-failure.png", screenshot);
                    throw new InvalidOperationException("Window border missing during native resize: " + result);
                }
            }
        }
        finally
        {
            SendMessage(window, 0x232, 0, 0);
            context = SetThreadDpiAwarenessContext(-4);
            try { SetWindowPos(window, 0, original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top, 0x14); }
            finally { SetThreadDpiAwarenessContext(context); }
        }
    }
}
