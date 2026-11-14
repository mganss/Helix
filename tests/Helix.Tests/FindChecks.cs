using Helix;
using Helix.Testing;

// Find in page in the headless session: recorded, not searched; FindMatches sets the count and ChangeFind raises FindChanged.
internal static class FindChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var status = default(FindStatus);
        var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult($"<p>helix</p><span id=\"find\">{status.Match}/{status.Count}</span>"));
        window.FindChanged += s => status = s;
        var found = -1;
        window.On("find", async (_, _) =>
        {
            found = await window.FindAsync("helix", new() { WholeWord = true, ShowFindBar = false });
            window.FindNext();
            window.FindPrevious();
            window.StopFind();
        });
        var session = HelixTestSession.Start(window);
        session.FindMatches = 3;
        session.Invoke("find");
        check(found == 3 && session.Errors.Count == 0, "The headless FindAsync returns FindMatches.");
        check(session.Finds.Select(f => f.Kind).SequenceEqual([FindKind.Find, FindKind.Next, FindKind.Previous, FindKind.Stop]),
            "The headless session records searches, steps and stops in order.");
        check(session.Finds[0] is { Text: "helix", Options: { WholeWord: true, ShowFindBar: false, CaseSensitive: false } } && session.Finds[1].Text is null,
            "A recorded search keeps its text and options.");
        session.ChangeFind(new(2, 3));
        check(status == new FindStatus(2, 3) && session.Html.Contains("<span id=\"find\">2/3</span>"), "ChangeFind raises FindChanged and renders after it.");
        check(new FindOptions().ShowFindBar && !new FindOptions().CaseSensitive && !new FindOptions().WholeWord, "Default find options show the find bar and match any case and part of a word.");
        try { window.FindAsync(null!).GetAwaiter().GetResult(); check(false, "FindAsync(null) must throw."); }
        catch (ArgumentNullException) { check(session.Finds.Count == 4, "FindAsync(null) throws before anything is recorded."); }
    }
}
