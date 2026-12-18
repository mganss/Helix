using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

// Printing (ICoreWebView2_16) and PDF output (ICoreWebView2_7). All members run on the window's UI thread.
internal sealed unsafe partial class WindowsHost
{
    internal override void ShowPrintDialog(bool system)
    {
        var web16 = PrintInterface(Abi.WebView16.Iid);
        try { Com.Check(Com.SetInt(web16, Abi.WebView16.ShowPrintUI, system ? 1 : 0)); } // COREWEBVIEW2_PRINT_DIALOG_KIND_BROWSER or _SYSTEM
        finally { Com.Release(ref web16); }
    }

    /// <summary>Calls <paramref name="completed"/> with the HRESULT and a COREWEBVIEW2_PRINT_STATUS.</summary>
    internal override void Print(PrintOptions? options, Action<int, int> completed)
    {
        var web16 = PrintInterface(Abi.WebView16.Iid);
        var settings = PrintSettings(options, printer: true);
        try
        {
            using var callback = new ComCallback(Abi.PrintCompletedHandler.Iid, (int hr, nint status) => completed(hr, (int)status), e => completed(e.HResult, 2));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Com.Method(web16, Abi.WebView16.Print))(web16, settings, callback.Pointer));
        }
        finally { Com.Release(ref settings); Com.Release(ref web16); }
    }

    /// <summary>Calls <paramref name="completed"/> with the HRESULT and whether the file was written (a BOOL).</summary>
    internal override void PrintToPdf(string path, PrintOptions? options, Action<int, int> completed)
    {
        var web7 = PrintInterface(Abi.WebView7.Iid);
        var settings = PrintSettings(options, printer: false);
        try
        {
            using var callback = new ComCallback(Abi.PrintToPdfCompletedHandler.Iid, (int hr, nint written) => completed(hr, (int)written), e => completed(e.HResult, 0));
            fixed (char* file = path)
                Com.Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, nint, int>)Com.Method(web7, Abi.WebView7.PrintToPdf))(web7, file, settings, callback.Pointer));
        }
        finally { Com.Release(ref settings); Com.Release(ref web7); }
    }

    private nint PrintInterface(Guid iid)
    {
        if (web == 0) throw new InvalidOperationException("The page has not loaded yet; await DesktopWindow.Ready first.");
        if (Com.TryQuery(web, iid, out var value) < 0) throw new NotSupportedException("Printing needs a newer WebView2 Runtime.");
        return value;
    }

    // Zero when every option has its default, so WebView2 uses its own settings.
    private nint PrintSettings(PrintOptions? options, bool printer)
    {
        if (options is null || options == new PrintOptions()) return 0;
        var environment6 = Com.Query(environment, Abi.Environment6.Iid);
        nint settings = 0, settings2 = 0;
        try
        {
            settings = Com.GetPointer(environment6, Abi.Environment6.CreatePrintSettings);
            Com.Check(Com.SetInt(settings, Abi.PrintSettings.put_Orientation, options.Landscape ? 1 : 0));
            Com.Check(Com.SetInt(settings, Abi.PrintSettings.put_ShouldPrintBackgrounds, options.Backgrounds ? 1 : 0));
            Com.Check(Com.SetInt(settings, Abi.PrintSettings.put_ShouldPrintHeaderAndFooter, options.HeaderAndFooter ? 1 : 0));
            Com.Check(Com.String(settings, Abi.PrintSettings.put_FooterUri, "")); // The page's address is internal; the footer keeps the page numbers.
            if (options.Pages is not null || (printer && (options.Printer is not null || options.Copies != 1)))
            {
                settings2 = Com.Query(settings, Abi.PrintSettings2.Iid);
                if (options.Pages is { } pages) Com.Check(Com.String(settings2, Abi.PrintSettings2.put_PageRanges, pages));
                if (printer && options.Printer is { } name) Com.Check(Com.String(settings2, Abi.PrintSettings2.put_PrinterName, name));
                if (printer) Com.Check(Com.SetInt(settings2, Abi.PrintSettings2.put_Copies, options.Copies));
            }
            var created = settings; settings = 0;
            return created;
        }
        finally { Com.Release(ref settings2); Com.Release(ref settings); Com.Release(ref environment6); }
    }
}
