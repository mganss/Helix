namespace Helix;

// Printing through WebView2: the browser's or the system's print dialog, a printer without a dialog, and PDF files.
public sealed partial class DesktopWindow
{
    /// <summary>Opens the print dialog with a preview, as Ctrl+P does in a browser; <paramref name="system"/> opens the Windows
    /// print dialog instead, without a preview. Completes once the dialog is open: the user prints or cancels from it.</summary>
    public Task ShowPrintDialogAsync(bool system = false)
    {
        if (headless is not null) { headless.Print(new(system ? Testing.PrintKind.SystemDialog : Testing.PrintKind.Dialog, null, null)); return Task.CompletedTask; }
        return OnUiAsync(() => { Host.ShowPrintDialog(system); return Task.CompletedTask; });
    }

    /// <summary>Prints the page without a dialog, to <see cref="PrintOptions.Printer"/> or the default printer. Throws when the
    /// printer is not available.</summary>
    public async Task PrintAsync(PrintOptions? options = null)
    {
        Validate(options);
        if (headless is not null) { headless.Print(new(Testing.PrintKind.Printer, null, options)); return; }
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUiAsync(() => { Host.Print(options, (hr, status) => Complete(completion, hr, status)); return Task.CompletedTask; });
        switch (await completion.Task.WaitAsync(Closed))
        {
            case 0: return; // COREWEBVIEW2_PRINT_STATUS_SUCCEEDED
            case 1: throw new InvalidOperationException(options?.Printer is { } name ? $"The printer '{name}' is not available." : "No default printer is available.");
            default: throw new InvalidOperationException("Printing failed.");
        }
    }

    /// <summary>Saves the page as a PDF file, replacing any file at <paramref name="path"/>. Throws when it cannot be written.</summary>
    public async Task PrintToPdfAsync(string path, PrintOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Validate(options);
        path = Path.GetFullPath(path);
        if (headless is not null) { headless.Print(new(Testing.PrintKind.Pdf, path, options)); return; }
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUiAsync(() => { Host.PrintToPdf(path, options, (hr, written) => Complete(completion, hr, written)); return Task.CompletedTask; });
        if (await completion.Task.WaitAsync(Closed) == 0) throw new IOException($"The PDF could not be written to '{path}'.");
    }

    private static void Validate(PrintOptions? options)
    {
        if (options is null) return;
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Copies, 1, nameof(options.Copies));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Copies, 999, nameof(options.Copies));
    }
    private static void Complete(TaskCompletionSource<int> completion, int hr, int result)
    {
        if (hr < 0) completion.TrySetException(new InvalidOperationException($"Printing failed: 0x{hr:X8}"));
        else completion.TrySetResult(result);
    }
}
