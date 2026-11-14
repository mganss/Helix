using Helix;
using Helix.Interop;
using Helix.Testing;

// Dragging files out: the shell data object a drag offers, and drags in the headless session.
internal static class DragChecks
{
    internal static void Run(Action<bool, string> check)
    {
        // Files under the output folder: in a sandboxed shell the user's Temp folder may not resolve to shell item IDs.
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "drag-out")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(root, "other folder")).FullName;
        // The folder first: the data object's parent must contain it, not be the folder itself.
        string[] files = [other, Path.Combine(root, "report.txt"), Path.Combine(other, "data ü.csv")];
        File.WriteAllText(files[1], "x"); File.WriteAllText(files[2], "y");

        string[]? offered = null; Exception? missing = null;
        var thread = new Thread(() =>
        {
            Win32.OleInitialize(0);
            try
            {
                var data = DragSource.DataObject(files);
                try { offered = DragSource.Files(data); } finally { Com.Release(ref data); }
                try { DragSource.DataObject([files[1], Path.Combine(root, "missing.txt")]); } catch (Exception e) { missing = e; }
            }
            finally { Win32.OleUninitialize(); }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        check(offered is not null && offered.SequenceEqual(files, StringComparer.OrdinalIgnoreCase),
            "The drag's data object offers files from different folders, and a folder, as CF_HDROP with full paths: " + string.Join(" | ", offered ?? []));
        check(missing is FileNotFoundException { FileName: var name } && name == Path.Combine(root, "missing.txt"), "A data object for a missing file throws FileNotFoundException naming it.");

        var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult("<p draggable=\"true\" on:dragstart=\"drag\">report</p>"));
        var results = new List<DragEffect>();
        window.On("drag", async (e, _) => results.Add(await window.StartDragAsync([Path.GetRelativePath(Environment.CurrentDirectory, files[1]), files[2]], DragEffect.Copy | DragEffect.Move)));
        var session = HelixTestSession.Start(window);
        session.Invoke("drag");
        session.DragResult = DragEffect.Move | DragEffect.Link;
        session.Invoke("drag");
        check(session.Drags.Count == 2 && session.Drags[0].Paths.SequenceEqual(files[1..]) && session.Drags[0].Allowed == (DragEffect.Copy | DragEffect.Move) && session.Errors.Count == 0,
            "The headless session records drags with full paths and the allowed effects.");
        check(results.SequenceEqual([DragEffect.None, DragEffect.Move]), "A recorded drag returns the session's DragResult, limited to the allowed effects.");

        var none = Throws<ArgumentException>(() => window.StartDragAsync([]));
        var effect = Throws<ArgumentOutOfRangeException>(() => window.StartDragAsync([files[1]], DragEffect.None));
        var absent = Throws<FileNotFoundException>(() => window.StartDragAsync([Path.Combine(root, "missing.txt")]));
        check(none && effect && absent && session.Drags.Count == 2, "No paths, no allowed effect and a missing file throw before anything is recorded.");
    }

    private static bool Throws<T>(Func<Task> call) where T : Exception
    {
        try { call().GetAwaiter().GetResult(); return false; }
        catch (T) { return true; }
    }
}
