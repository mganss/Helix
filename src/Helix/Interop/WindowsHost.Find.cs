using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

// Find in page (ICoreWebView2_28::get_Find). All members run on the window's UI thread.
internal sealed unsafe partial class WindowsHost
{
    private nint find;
    private bool findActive;
    private (int Match, int Count) findStatus;
    /// <summary>Called with the active match (1-based, 0 for none) and the match count whenever either changes.</summary>

    /// <summary>Starts a new search from the top of the page and calls <paramref name="completed"/> with the HRESULT and the match count.</summary>
    internal override void StartFind(string text, FindOptions options, Action<int, int> completed)
    {
        var finder = Finder();
        if (Com.TryQuery(environment, Abi.Environment15.Iid, out var environment15) < 0) throw Unsupported();
        nint settings = 0;
        try
        {
            settings = Com.GetPointer(environment15, Abi.Environment15.CreateFindOptions);
            Com.Check(Com.String(settings, Abi.FindOptions.put_FindTerm, text));
            Com.Check(Com.SetInt(settings, Abi.FindOptions.put_IsCaseSensitive, options.CaseSensitive ? 1 : 0));
            Com.Check(Com.SetInt(settings, Abi.FindOptions.put_ShouldMatchWord, options.WholeWord ? 1 : 0));
            Com.Check(Com.SetInt(settings, Abi.FindOptions.put_ShouldHighlightAllMatches, 1));
            Com.Check(Com.SetInt(settings, Abi.FindOptions.put_SuppressDefaultFindDialog, options.ShowFindBar ? 0 : 1));
            // Start with the same options continues the earlier search (as FindNext does); stopping first starts at the top.
            Com.Check(Com.Call(finder, Abi.Find.Stop));
            findActive = text.Length != 0;
            if (!findActive) SetFindStatus((0, 0));
            // The handler takes only the HRESULT; the completion vtable's second argument is an unused register on x64.
            using var callback = new ComCallback(Abi.FindStartCompletedHandler.Iid,
                (int hr, nint _) => completed(hr, hr < 0 || find == 0 ? 0 : Status().Count), e => completed(e.HResult, 0));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Com.Method(finder, Abi.Find.Start))(finder, settings, callback.Pointer));
            // An empty text only opens the find bar, and WebView2 never completes that start.
            if (text.Length == 0) completed(0, 0);
        }
        finally { Com.Release(ref settings); Com.Release(ref environment15); }
    }

    // Without a search WebView2 fails these, not silently as documented. The user may have closed the find bar since the last
    // search, so failures are ignored.
    internal override void FindNext() { if (findActive) _ = Com.Call(find, Abi.Find.FindNext); }
    internal override void FindPrevious() { if (findActive) _ = Com.Call(find, Abi.Find.FindPrevious); }
    // Stop keeps the last count and match, so the window reports that nothing is found any more.
    internal override void StopFind()
    {
        if (find == 0) return;
        findActive = false;
        Com.Check(Com.Call(find, Abi.Find.Stop));
        SetFindStatus((0, 0));
    }

    // The find object is created on first use; its events stay subscribed until the window closes.
    private nint Finder()
    {
        if (find != 0) return find;
        if (web == 0) throw new InvalidOperationException("The page has not loaded yet; await DesktopWindow.Ready first.");
        if (Com.TryQuery(web, Abi.WebView28.Iid, out var web28) < 0) throw Unsupported();
        try { find = Com.GetPointer(web28, Abi.WebView28.get_Find); }
        finally { Com.Release(ref web28); }
        Subscribe(find, Abi.Find.add_MatchCountChanged, Abi.Find.remove_MatchCountChanged, Abi.FindMatchCountChangedEventHandler.Iid, _ => RaiseFindChanged());
        Subscribe(find, Abi.Find.add_ActiveMatchIndexChanged, Abi.Find.remove_ActiveMatchIndexChanged, Abi.FindActiveMatchIndexChangedEventHandler.Iid, _ => RaiseFindChanged());
        return find;
    }
    internal override (int Match, int Count) Status()
    {
        var count = Math.Max(0, Com.GetInt(find, Abi.Find.get_MatchCount));
        return (count == 0 ? 0 : Math.Max(0, Com.GetInt(find, Abi.Find.get_ActiveMatchIndex)), count);
    }
    // Both events often follow one search step; the window hears of each distinct status once.
    private void RaiseFindChanged() { if (findActive) SetFindStatus(Status()); }
    private void SetFindStatus((int Match, int Count) status)
    {
        if (status == findStatus) return;
        findStatus = status;
        FindChanged?.Invoke(status.Match, status.Count);
    }
    private static NotSupportedException Unsupported() => new("Find in page needs a newer WebView2 Runtime.");
}
