using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

// Dropped and picked files. A page cannot see a file's path, so the host learns the paths from GTK, as WebView2 hands them over
// on Windows: a drop's file list is read while it is over the window, and file inputs use a file dialog the host runs. The page
// names the files it attaches to a message ("files:drop|pick:<names>\n<message>", see the prologue), and the host puts their
// paths in front of the message for DesktopWindow, as WindowsHost does.
internal sealed unsafe partial class GtkHost
{
    private readonly Dictionary<string, string> picked = new(StringComparer.Ordinal); // file name -> path, the latest choice wins
    private List<string> dropped = [];
    private bool dropReading;
    private readonly List<string> waitingForDrop = [];

    private void TrackFiles()
    {
        var motion = gtk_drop_controller_motion_new();
        gtk_event_controller_set_propagation_phase(motion, 1); // GTK_PHASE_CAPTURE: before WebKit's drop target, which still takes the drop
        Connect(motion, "enter", (delegate* unmanaged[Cdecl]<nint, double, double, nint, void>)&DropEntered, id);
        gtk_widget_add_controller(overlay, motion);
        Connect(view, "run-file-chooser", (delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&RunFileChooser, id);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DropEntered(nint controller, double x, double y, nint id)
    {
        if (Find(id) is not { } host) return;
        host.dropped = []; // A drag without files must not drop an earlier drag's.
        var drop = gtk_drop_controller_motion_get_drop(controller);
        if (drop == 0 || gdk_content_formats_contain_gtype(gdk_drop_get_formats(drop), gdk_file_list_get_type()) == 0) return;
        host.dropReading = true;
        gdk_drop_read_value_async(drop, gdk_file_list_get_type(), 0, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&DropRead, id); // G_PRIORITY_DEFAULT
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DropRead(nint drop, nint result, nint id)
    {
        nint error = 0;
        var value = gdk_drop_read_value_finish(drop, result, &error); // Owned by the drop.
        List<string> paths = [];
        if (value == 0) TakeError(error);
        else
        {
            var list = gdk_file_list_get_files(g_value_get_boxed(value)); // A GSList the caller frees; the files are the list's.
            for (var node = list; node != 0; node = ((nint*)node)[1])
                if (g_file_get_path(((nint*)node)[0]) is not 0 and var path) paths.Add(Take(path));
            g_slist_free(list);
        }
        if (Find(id) is not { } host) return;
        host.dropped = paths;
        host.dropReading = false;
        // A drop that arrived while its files were read waited for them.
        string[] waiting = [.. host.waitingForDrop];
        host.waitingForDrop.Clear();
        foreach (var message in waiting)
            try { host.Receive(message); } catch (Exception exception) { host.OnError(exception); }
    }

    // File inputs: GTK's file dialog (through the file chooser portal where there is one), whose choice the host keeps.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int RunFileChooser(nint view, nint request, nint id)
    {
        if (Find(id) is not { closed: false } host) return 0; // WebKit's own dialog
        g_object_ref(request);
        var dialog = gtk_file_dialog_new();
        if (webkit_file_chooser_request_get_mime_types_filter(request) is not 0 and var filter) gtk_file_dialog_set_default_filter(dialog, filter); // accept=
        var multiple = webkit_file_chooser_request_get_select_multiple(request) != 0;
        var data = GCHandle.ToIntPtr(GCHandle.Alloc(new Choice(id, request, multiple)));
        var callback = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&FilesChosen;
        if (multiple) gtk_file_dialog_open_multiple(dialog, host.window, 0, callback, data);
        else gtk_file_dialog_open(dialog, host.window, 0, callback, data);
        return 1;
    }
    private sealed record Choice(nint Id, nint Request, bool Multiple);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FilesChosen(nint dialog, nint result, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var choice = (Choice)handle.Target!;
        handle.Free();
        nint error = 0;
        var paths = new List<string>();
        if (choice.Multiple)
        {
            var list = gtk_file_dialog_open_multiple_finish(dialog, result, &error);
            for (uint i = 0, count = list == 0 ? 0 : g_list_model_get_n_items(list); i < count; i++)
            {
                var file = g_list_model_get_item(list, i);
                if (g_file_get_path(file) is not 0 and var path) paths.Add(Take(path));
                g_object_unref(file);
            }
            if (list != 0) g_object_unref(list);
        }
        else if (gtk_file_dialog_open_finish(dialog, result, &error) is not 0 and var file)
        {
            if (g_file_get_path(file) is not 0 and var path) paths.Add(Take(path));
            g_object_unref(file);
        }
        if (error != 0) TakeError(error); // Dismissed.
        g_object_unref(dialog);
        if (paths.Count == 0) webkit_file_chooser_request_cancel(choice.Request);
        else
        {
            if (Find(choice.Id) is { } host) foreach (var path in paths) host.picked[Path.GetFileName(path)] = path;
            var native = new nint[paths.Count + 1]; // A NULL-terminated array of UTF-8 paths.
            try
            {
                for (var i = 0; i < paths.Count; i++) native[i] = Marshal.StringToCoTaskMemUTF8(paths[i]);
                fixed (nint* array = native) webkit_file_chooser_request_select_files(choice.Request, (nint)array);
            }
            finally { foreach (var path in native) if (path != 0) Marshal.FreeCoTaskMem(path); }
        }
        g_object_unref(choice.Request);
    }

    /// <summary>The page's message with the paths of the files it names, or null while a drop's files are still being read.</summary>
    private string? WithFiles(string text)
    {
        var colon = text.IndexOf(':', 6);
        var newline = text.IndexOf('\n');
        if (colon < 0 || newline < colon) return null;
        var drop = text.AsSpan(6, colon - 6).SequenceEqual("drop");
        if (drop && dropReading) { waitingForDrop.Add(text); return null; }
        var json = text[(newline + 1)..];
        var unmatched = new List<string>(dropped);
        var files = new System.Text.StringBuilder();
        var names = text[(colon + 1)..newline].Split('/', StringSplitOptions.RemoveEmptyEntries);
        // WebKitGTK may give the page no File objects for a drop (as for one from another app's GTK drag): then all its files.
        if (drop && names.Length == 0) foreach (var path in dropped) files.Append(files.Length == 0 ? "" : ",").Append(Quote(path));
        foreach (var encoded in names)
        {
            // A file name holds no '/', so the names cannot be mistaken; a drop of two files with one name keeps both.
            var name = Uri.UnescapeDataString(encoded);
            string? path;
            if (drop)
            {
                var index = unmatched.FindIndex(candidate => Path.GetFileName(candidate) == name);
                path = index < 0 ? null : unmatched[index];
                if (index >= 0) unmatched.RemoveAt(index);
            }
            else path = picked.GetValueOrDefault(name);
            if (path is not null) files.Append(files.Length == 0 ? "" : ",").Append(Quote(path));
        }
        return files.Length == 0 || !json.StartsWith('{') ? json : "{\"files\":[" + files + "]," + json[1..];
    }

    /// <summary>A JSON string. A small escaper instead of JsonEncodedText, whose encoders would grow every executable.</summary>
    internal static string Quote(string text)
    {
        var json = new System.Text.StringBuilder("\"");
        foreach (var c in text)
            if (c is '"' or '\\') json.Append('\\').Append(c);
            else if (c < ' ') json.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
            else json.Append(c);
        return json.Append('"').ToString();
    }
}
