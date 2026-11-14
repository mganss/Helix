using Helix;
using Helix.Testing;

// Printing in the headless session: recorded, not printed, after the same argument checks as a window.
internal static class PrintChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult("<p>report</p>"));
        window.On("print", async (_, _) =>
        {
            await window.ShowPrintDialogAsync();
            await window.PrintToPdfAsync("report.pdf", new() { Landscape = true, Pages = "1-2" });
            await window.PrintAsync(new() { Printer = "Office", Copies = 2 });
            await window.ShowPrintDialogAsync(system: true);
        });
        var session = HelixTestSession.Start(window);
        session.Invoke("print");
        check(session.Prints.Select(p => p.Kind).SequenceEqual([PrintKind.Dialog, PrintKind.Pdf, PrintKind.Printer, PrintKind.SystemDialog]) && session.Errors.Count == 0,
            "The headless session records print dialogs, PDF output and printing in order.");
        check(session.Prints[1].Path == Path.GetFullPath("report.pdf") && session.Prints[1].Options is { Landscape: true, Pages: "1-2" } && !File.Exists("report.pdf"),
            "A recorded PDF keeps its full path and options and writes no file.");
        check(session.Prints[2].Options is { Printer: "Office", Copies: 2 }, "A recorded print keeps the printer and copies.");

        var copies = Throws<ArgumentOutOfRangeException>(() => window.PrintAsync(new() { Copies = 0 }));
        var empty = Throws<ArgumentException>(() => window.PrintToPdfAsync(""));
        check(copies && empty && session.Prints.Count == 4, "Zero copies and an empty PDF path throw before anything is recorded.");
        check(new PrintOptions() == new PrintOptions { Copies = 1 }, "Default print options compare equal, so the host passes no settings for them.");
    }

    private static bool Throws<T>(Func<Task> call) where T : Exception
    {
        try { call().GetAwaiter().GetResult(); return false; }
        catch (T) { return true; }
    }
}
