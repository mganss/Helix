using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WindowsAbi;

namespace Helix.Interop;

/// <summary>Dragging files out of a window, as Explorer does: a shell data object for the files, OLE's drag loop with Helix's
/// IDropSource, and the shell's drag image.</summary>
internal static unsafe class DragSource
{
    [StructLayout(LayoutKind.Sequential)] private struct FormatEtc { internal ushort Format; internal nint Device; internal uint Aspect; internal int Index; internal uint Medium; }
    [StructLayout(LayoutKind.Sequential)] private struct StgMedium { internal uint Medium; internal nint Handle; internal nint Release; }
    private static readonly Guid Unknown = new(0u, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46);
    // One stateless instance serves every drag; it is never freed, so it does not count references.
    private static readonly nint Instance = CreateInstance();

    /// <summary>A shell data object for existing files and folders, which may be in different folders: CF_HDROP, shell item IDs and
    /// file names, as Explorer offers them. Throws when a path does not exist.</summary>
    internal static nint DataObject(IReadOnlyList<string> paths)
    {
        var items = new nint[paths.Count];
        nint parent = 0;
        try
        {
            for (var i = 0; i < items.Length; i++)
            {
                var path = Path.GetFullPath(paths[i]);
                if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException($"{path} does not exist.", path);
                items[i] = ILCreateFromPath(path);
                if (items[i] == 0) throw new IOException($"The shell cannot find {path}.");
            }
            // Relative to the deepest folder that contains them all, as Explorer offers a selection: files on different drives are
            // children of This PC. Without a folder (null rather than the desktop's empty list) the shell offers no CF_HDROP.
            parent = ILClone(items[0]);
            var children = new nint[items.Length];
            while (!Children(parent, items, children) && ILRemoveLastID(parent) != 0) { }
            nint data;
            fixed (nint* list = children) Com.Check(SHCreateDataObject(parent, (uint)items.Length, list, 0, Abi.DataObject.Iid, out data));
            return data;
        }
        finally
        {
            foreach (var item in items) if (item != 0) ILFree(item);
            if (parent != 0) ILFree(parent);
        }
    }
    // Each item's IDs below the parent (pointers into the item), or false when the parent does not contain every item. An item is
    // not its own parent, so a folder dragged with its own files is a child of the folder above it.
    private static bool Children(nint parent, nint[] items, nint[] children)
    {
        for (var i = 0; i < items.Length; i++)
            if (ILIsParent(parent, items[i], 0) == 0 || (children[i] = ILFindChild(parent, items[i])) == 0) return false;
        return true;
    }

    /// <summary>The paths a data object offers as CF_HDROP, or null.</summary>
    internal static string[]? Files(nint data)
    {
        var format = new FormatEtc { Format = 15, Aspect = 1, Index = -1, Medium = 1 }; // CF_HDROP, DVASPECT_CONTENT, TYMED_HGLOBAL
        StgMedium medium;
        if (((delegate* unmanaged[Stdcall]<nint, FormatEtc*, StgMedium*, int>)Com.Method(data, Abi.DataObject.GetData))(data, &format, &medium) < 0) return null;
        try
        {
            var files = new string[DragQueryFile(medium.Handle, uint.MaxValue, null, 0)];
            for (var i = 0u; i < files.Length; i++)
            {
                var buffer = new char[DragQueryFile(medium.Handle, i, null, 0) + 1];
                fixed (char* file = buffer) files[i] = new string(file, 0, (int)DragQueryFile(medium.Handle, i, file, (uint)buffer.Length));
            }
            return files;
        }
        finally { ReleaseStgMedium(&medium); }
    }

    /// <summary>Runs OLE's drag loop until the left button is released (drop) or Escape is pressed (cancel), on an STA thread
    /// whose left button is down. Returns the DROPEFFECT the target took, 0 when nothing took the files.</summary>
    internal static uint Run(nint window, nint data, uint allowed)
    {
        // The shell draws the files' icons under the cursor, as Explorer does, when the window does not give its own image.
        nint helper = 0;
        if (CoCreateInstance(Abi.Guids.DragDropHelper, 0, 1, Abi.DragSourceHelper.Iid, out helper) >= 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, Point*, nint, int>)Com.Method(helper, Abi.DragSourceHelper.InitializeFromWindow))(helper, window, null, data);
        }
        try
        {
            uint effect = 0;
            var result = DoDragDrop(data, Instance, allowed, &effect);
            Com.Check(result);
            return result == 0x40100 ? effect : 0; // DRAGDROP_S_DROP
        }
        finally { Com.Release(ref helper); }
    }

    private static nint CreateInstance()
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(5 * sizeof(nint)));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Reference;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Reference;
        table[Abi.DropSource.QueryContinueDrag] = (nint)(delegate* unmanaged[Stdcall]<nint, int, uint, int>)&QueryContinueDrag;
        table[Abi.DropSource.GiveFeedback] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, int>)&GiveFeedback;
        var instance = (nint*)NativeMemory.Alloc((nuint)sizeof(nint));
        *instance = (nint)table;
        return (nint)instance;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(nint self, Guid* requested, nint* value)
    {
        if (value == null) return unchecked((int)0x80004003);
        *value = 0;
        if (requested == null) return unchecked((int)0x80004003);
        if (*requested != Unknown && *requested != Abi.DropSource.Iid) return unchecked((int)0x80004002);
        *value = self; return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Reference(nint self) => 1;
    // Escape or another button cancels, as in Explorer; releasing the left button drops.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryContinueDrag(nint self, int escape, uint keys) =>
        escape != 0 || (keys & 0x12) != 0 ? 0x40101 : (keys & 1) == 0 ? 0x40100 : 0; // MK_RBUTTON | MK_MBUTTON; DRAGDROP_S_CANCEL, DRAGDROP_S_DROP
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GiveFeedback(nint self, uint effect) => 0x40102; // DRAGDROP_S_USEDEFAULTCURSORS
}
