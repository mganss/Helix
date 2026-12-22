using System.Reflection.Metadata;

namespace Helix;

// Hot reload under `dotnet watch`: views render again after an edit, and embedded assets are served from their source folder,
// so a changed file reaches the page without a rebuild. Only EnableHotReload sets the delegates below, and only
// MetadataUpdater.IsSupported reaches it. Published apps turn that off, so trimming and Native AOT remove all of this.
public sealed partial class DesktopWindow
{
    private Func<string, ResourceResponse?>? sourceAssets;
    private Action? stopHotReload;

    private void StartHotReload()
    {
        if (!MetadataUpdater.IsSupported) return;
        EnableHotReload(options.EmbeddedAssets is { } assembly ? HotReload.AssetSource(assembly) : null);
    }
    internal void EnableHotReload(string? assetFolder)
    {
        HotReload.Track(this);
        stopHotReload = () => HotReload.Untrack(this);
        if (assetFolder is null) return;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(assetFolder));
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timer = new Timer(_ => FlushAssets(changed));
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        // Editors save in place or write a temporary file and rename it over the original. One save raises several events;
        // they are sent together once the folder has been quiet briefly.
        void Changed(string file)
        {
            if (Directory.Exists(file)) return;
            lock (changed) changed.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            timer.Change(100, Timeout.Infinite);
        }
        watcher.Changed += (_, e) => Changed(e.FullPath);
        watcher.Created += (_, e) => Changed(e.FullPath);
        watcher.Renamed += (_, e) => Changed(e.FullPath);
        watcher.EnableRaisingEvents = true;
        sourceAssets = path => SourceAsset(root, path);
        stopHotReload = () => { HotReload.Untrack(this); watcher.Dispose(); timer.Dispose(); };
    }

    // Runtime thread. A view that now fails is reported like any other render failure.
    internal void HotReloaded() => Enqueue(async _ =>
    {
        try { await RequestRender(); }
        catch (Exception e) { Report(e); }
    }, null);

    private void FlushAssets(HashSet<string> changed)
    {
        string[] paths;
        lock (changed) { paths = [.. changed]; changed.Clear(); }
        if (paths.Length > 0) Enqueue(_ =>
        {
            if (connected.Task.IsCompletedSuccessfully) Post(w =>
            {
                w.WriteString("kind", "assets");
                w.WriteStartArray("paths");
                foreach (var path in paths) w.WriteStringValue(path);
                w.WriteEndArray();
            });
        }, null);
    }

    // A file below the source folder, read now and never cached, so the page always gets the saved version. Missing files
    // fall back to the embedded copy.
    private static ResourceResponse? SourceAsset(string root, string path)
    {
        var folder = root + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
        if (path.Length == 0 || !file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return null;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return new ResourceResponse(content, ResourceResponse.ContentTypeFor(file)) { CacheControl = "no-store" };
        }
        catch (IOException) { return null; } // Still being written; the change event that follows sends it again.
    }
}
