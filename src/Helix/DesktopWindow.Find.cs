namespace Helix;

// Find in page through WebView2: highlights matches in the rendered page, with or without the browser's find bar.
public sealed partial class DesktopWindow
{
    /// <summary>The current match or the number of matches changed: after <see cref="FindAsync"/>, <see cref="FindNext"/>,
    /// <see cref="FindPrevious"/> and <see cref="StopFind"/> (0 of 0), or through the find bar. The count does not follow later
    /// changes to the page; search again for that. Raised on the UI thread; the page renders after the handler.</summary>
    public event Action<FindStatus>? FindChanged;

    /// <summary>Highlights <paramref name="text"/> in the page and selects the first match, as Ctrl+F does in a browser, and returns
    /// the number of matches. Each call starts a new search from the top; an empty text opens only the find bar and returns 0. Throws
    /// <see cref="NotSupportedException"/> when the WebView2 Runtime has no find support.</summary>
    public async Task<int> FindAsync(string text, FindOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new();
        if (headless is not null) { headless.Find(new(Testing.FindKind.Find, text, options)); return headless.FindMatches; }
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUiAsync(() =>
        {
            Host.FindChanged ??= (match, count) => RunEvent(() => FindChanged?.Invoke(new(match, count)));
            Host.StartFind(text, options, (hr, count) =>
            {
                if (hr < 0) completion.TrySetException(new InvalidOperationException($"Find in page failed: 0x{hr:X8}"));
                else completion.TrySetResult(count);
            });
            return Task.CompletedTask;
        });
        return await completion.Task.WaitAsync(Closed);
    }

    /// <summary>Selects the next match of the current search, after the last one the first. Does nothing without a search.</summary>
    public void FindNext() => FindStep(Testing.FindKind.Next);
    /// <summary>Selects the previous match of the current search, before the first one the last. Does nothing without a search.</summary>
    public void FindPrevious() => FindStep(Testing.FindKind.Previous);
    /// <summary>Ends the current search: removes the highlights and closes the find bar. Does nothing without a search.</summary>
    public void StopFind() => FindStep(Testing.FindKind.Stop);

    private void FindStep(Testing.FindKind kind)
    {
        if (headless is not null) { headless.Find(new(kind, null, null)); return; }
        OnHost(host =>
        {
            if (kind == Testing.FindKind.Next) host.FindNext();
            else if (kind == Testing.FindKind.Previous) host.FindPrevious();
            else host.StopFind();
        });
    }

    internal Task<FindStatus> FindStatusForTest() => OnUiAsync(() => { var (match, count) = Host.Status(); return new FindStatus(match, count); });
    internal Task ChangeFindForTest(FindStatus status) => EventForTest(() => FindChanged?.Invoke(status));
}
