using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;

[assembly: MetadataUpdateHandler(typeof(Helix.HotReload))]

namespace Helix;

/// <summary>Under <c>dotnet watch</c>, re-renders the open windows after an edit to C# or a Razor view has been applied.
/// <see cref="MetadataUpdater.IsSupported"/> is false in published apps, so trimming and Native AOT remove this, including
/// the reflection below.</summary>
internal static class HotReload
{
    private static readonly Lock gate = new();
    private static readonly List<DesktopWindow> windows = [];
    // The Razor compiler marks views [CreateNewOnMetadataUpdate]: an edit adds a new type (Main#1, Main#2...) instead of
    // changing the one the app constructs. Every earlier version maps to the latest, which renders in its place.
    private static readonly Dictionary<Type, Type> latest = [];

    internal static void Track(DesktopWindow window) { lock (gate) windows.Add(window); }
    internal static void Untrack(DesktopWindow window) { lock (gate) windows.Remove(window); }

    // Called by the runtime, on a worker thread, after it applied an edit.
    public static void UpdateApplication(Type[]? updatedTypes)
    {
        if (!MetadataUpdater.IsSupported) return;
        Replace(updatedTypes ?? []);
        RefreshAll();
    }
    internal static void RefreshAll()
    {
        DesktopWindow[] open;
        lock (gate) open = [.. windows];
        foreach (var window in open) window.HotReloaded();
    }

    internal static void Replace(Type[] updatedTypes)
    {
        lock (gate)
            foreach (var type in updatedTypes)
            {
                if (!type.IsSubclassOf(typeof(RazorView)) || type.GetCustomAttribute<MetadataUpdateOriginalTypeAttribute>() is not { } original) continue;
                if (latest.GetValueOrDefault(original.OriginalType) is { } previous)
                {
                    foreach (var (older, newer) in latest.ToArray()) if (newer == previous) latest[older] = type;
                    latest[previous] = type; // New code may construct the previous version directly.
                }
                latest[original.OriginalType] = type;
            }
    }

    /// <summary>The latest version of an edited view, with the values of <paramref name="view"/>'s own fields, or null.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Hot reload only; MetadataUpdater.IsSupported is false in trimmed apps.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Hot reload only; MetadataUpdater.IsSupported is false in trimmed apps.")]
    internal static RazorView? Latest(RazorView view)
    {
        Type? type;
        lock (gate) if (latest.Count == 0 || !latest.TryGetValue(view.GetType(), out type)) return null;
        var copy = (RazorView)Activator.CreateInstance(type)!;
        // The view's own fields (properties such as State, @functions fields) by name; those of base classes are shared.
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var field in view.GetType().GetFields(instance))
            if (type.GetField(field.Name, instance) is { } target && target.FieldType == field.FieldType) target.SetValue(copy, field.GetValue(view));
        for (var b = view.GetType().BaseType; b is not null && b != typeof(RazorView); b = b.BaseType)
            foreach (var field in b.GetFields(instance)) field.SetValue(copy, field.GetValue(view));
        return copy;
    }

    /// <summary>The folder &lt;HelixEmbeddedAssets&gt; embeds, recorded by Helix.targets in Debug builds only.</summary>
    internal static string? AssetSource(Assembly assembly)
    {
        foreach (var metadata in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            if (metadata.Key == "Helix.AssetSource" && Directory.Exists(metadata.Value)) return metadata.Value;
        return null;
    }
}
