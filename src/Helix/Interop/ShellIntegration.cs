using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WindowsAbi;

namespace Helix.Interop;

// The Run key, URL protocols, power requests and the Recycle Bin.
internal static unsafe class ShellIntegration
{
    private static readonly nint CurrentUser = unchecked((int)0x80000001);
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager's Disable keeps the Run value and writes one here whose first byte is odd.
    internal const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("The executable's path is unknown.");
    private static string Quote(string path) => "\"" + path + "\"";

    internal static string? ReadString(string key, string name)
    {
        uint size = 0;
        if (RegGetValue(CurrentUser, key, name, 0x6, 0, null, ref size) != 0) return null; // RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ
        var buffer = new char[size / 2 + 1];
        fixed (char* data = buffer)
            if (RegGetValue(CurrentUser, key, name, 0x6, 0, data, ref size) != 0) return null;
        return new string(buffer, 0, (int)(size / 2)).TrimEnd('\0');
    }
    private static void WriteString(string key, string? name, string value)
    {
        var result = RegSetKeyValue(CurrentUser, key, name, 1, value, (uint)(value.Length + 1) * 2); // REG_SZ
        if (result != 0) throw new InvalidOperationException($"Could not write HKCU\\{key} (error {result}).");
    }

    // The executable a Run value or open command starts: the quoted part, or else everything up to the first space.
    internal static string CommandFile(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"')) { var end = command.IndexOf('"', 1); return end < 0 ? command[1..] : command[1..end]; }
        var space = command.IndexOf(' ');
        return space < 0 ? command : command[..space];
    }
    private static bool IsThisApp(string? command)
    {
        if (command is null) return false;
        try { return string.Equals(Path.GetFullPath(CommandFile(command)), Path.GetFullPath(Executable), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }

    internal static bool StartupEnabled
    {
        get
        {
            var name = AppIdentity.Resolve(null);
            if (!IsThisApp(ReadString(RunKey, name))) return false;
            uint size = 64;
            var data = stackalloc byte[64];
            return RegGetValue(CurrentUser, ApprovedKey, name, 0x8, 0, data, ref size) != 0 || size == 0 || (data[0] & 1) == 0; // RRF_RT_REG_BINARY
        }
    }
    /// <summary>Writes the Run value, unless <paramref name="keepArguments"/> and it already starts this executable, and clears a
    /// Task Manager Disable.</summary>
    internal static void EnableStartup(string? arguments, bool keepArguments)
    {
        var name = AppIdentity.Resolve(null);
        if (!keepArguments || !IsThisApp(ReadString(RunKey, name)))
            WriteString(RunKey, name, Quote(Executable) + (string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments.Trim()));
        RegDeleteKeyValue(CurrentUser, ApprovedKey, name); // Absent counts as enabled.
    }
    internal static void DisableStartup()
    {
        var name = AppIdentity.Resolve(null);
        RegDeleteKeyValue(CurrentUser, RunKey, name);
        RegDeleteKeyValue(CurrentUser, ApprovedKey, name);
    }

    /// <summary>RFC 3986: a letter, then letters, digits, <c>+</c>, <c>-</c> and <c>.</c>.</summary>
    internal static string CheckScheme(string scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var valid = scheme.Length > 0 && char.IsAsciiLetter(scheme[0]);
        foreach (var c in scheme) valid &= char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.';
        if (!valid) throw new ArgumentException($"'{scheme}' is not a URL scheme: use a letter, then letters, digits, '+', '-' or '.', without ':'.", nameof(scheme));
        return scheme.ToLowerInvariant();
    }
    internal static string ProtocolKey(string scheme) => @"Software\Classes\" + CheckScheme(scheme);
    internal static void RegisterProtocol(string scheme)
    {
        var key = ProtocolKey(scheme);
        var executable = Executable;
        RegDeleteTree(CurrentUser, key); // Drops another registration's DDE or DelegateExecute entries, which would take precedence.
        WriteString(key, null, "URL:" + scheme.ToLowerInvariant());
        WriteString(key, "URL Protocol", "");
        WriteString(key + @"\DefaultIcon", null, executable + ",0");
        WriteString(key + @"\shell\open\command", null, Quote(executable) + " \"%1\"");
    }
    internal static void UnregisterProtocol(string scheme) => RegDeleteTree(CurrentUser, ProtocolKey(scheme));

    internal sealed class PowerRequest : IDisposable
    {
        private nint handle;
        private readonly bool display;
        internal PowerRequest(string reason, bool display)
        {
            this.display = display;
            nint created;
            fixed (char* text = reason) created = PowerCreateRequest(new ReasonContext { Flags = 1, Text = text }); // POWER_REQUEST_CONTEXT_SIMPLE_STRING
            if (created == -1) throw new InvalidOperationException($"Could not create a power request (error {Marshal.GetLastPInvokeError()}).");
            if (PowerSetRequest(created, 1) == 0 || display && PowerSetRequest(created, 0) == 0) // PowerRequestSystemRequired, DisplayRequired
            {
                var error = Marshal.GetLastPInvokeError();
                CloseHandle(created);
                throw new InvalidOperationException($"Could not keep the computer awake (error {error}).");
            }
            handle = created;
        }
        public void Dispose()
        {
            var request = Interlocked.Exchange(ref handle, 0);
            if (request == 0) return;
            PowerClearRequest(request, 1);
            if (display) PowerClearRequest(request, 0);
            CloseHandle(request);
        }
    }

    private const int ChangedMode = unchecked((int)0x80010106); // RPC_E_CHANGED_MODE
    internal static void MoveToTrash(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) throw new FileNotFoundException("The file or folder does not exist.", full);
        // IFileOperation works only in a single-threaded apartment, as on a UI thread; elsewhere it runs on a thread of its own.
        if (!InApartment(() => Recycle(full)))
        {
            Exception? error = null;
            var thread = new Thread(() => { try { if (!InApartment(() => Recycle(full))) throw new InvalidOperationException("Could not enter a single-threaded apartment."); } catch (Exception e) { error = e; } });
            if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        }
    }
    private static bool InApartment(Action action)
    {
        var apartment = CoInitializeEx(0, 2); // COINIT_APARTMENTTHREADED
        if (apartment == ChangedMode) return false;
        try { action(); return true; }
        finally { if (apartment >= 0) CoUninitialize(); }
    }
    private static void Recycle(string path)
    {
        nint operation = 0, item = 0, sink = TrashSink.Create();
        try
        {
            Com.Check(CoCreateInstance(Abi.Guids.FileOperation, 0, 1, Abi.FileOperation.Iid, out operation)); // CLSCTX_INPROC_SERVER
            // FOF_NO_UI, FOF_ALLOWUNDO, FOFX_RECYCLEONDELETE, FOFX_EARLYFAILURE
            Com.Check(Com.SetInt(operation, Abi.FileOperation.SetOperationFlags, 0x614 | 0x40 | 0x80000 | 0x100000));
            Com.Check(SHCreateItemFromParsingName(path, 0, Abi.ShellItem.Iid, out item));
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Com.Method(operation, Abi.FileOperation.DeleteItem))(operation, item, sink));
            var result = Com.Call(operation, Abi.FileOperation.PerformOperations);
            if (TrashSink.Refused(sink)) throw new IOException($"{path} cannot be moved to the Recycle Bin (it would be deleted permanently), so it was left in place.");
            int aborted = 0;
            if (result >= 0) result = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Com.Method(operation, Abi.FileOperation.GetAnyOperationsAborted))(operation, &aborted);
            if (result < 0 || aborted != 0) throw new IOException($"Could not move {path} to the Recycle Bin (0x{result:X8}).", result);
        }
        finally { Com.Release(ref item); Com.Release(ref operation); Com.Release(ref sink); }
    }

    /// <summary>An IFileOperationProgressSink that cancels a delete Windows would not recycle, such as on a drive without a Recycle
    /// Bin or of a file too large for it.</summary>
    private static class TrashSink
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Instance { internal nint Vtable; internal int References, Refused; }
        private static readonly Guid Unknown = new(0u, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46);
        private static readonly nint Vtable = CreateVtable();

        internal static nint Create()
        {
            var instance = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
            instance->Vtable = Vtable;
            instance->References = 1;
            return (nint)instance;
        }
        internal static bool Refused(nint sink) => ((Instance*)sink)->Refused != 0;

        private static nint CreateVtable()
        {
            var count = Abi.FileOperationProgressSink.ResumeTimer + 1;
            var table = (nint*)NativeMemory.Alloc((nuint)(count * sizeof(nint)));
            table[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
            table[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
            table[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
            // The x64 and Arm64 conventions leave arguments to the caller, so one no-op serves the methods that ignore theirs.
            for (var slot = 3; slot < count; slot++) table[slot] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int>)&Ok;
            table[Abi.FileOperationProgressSink.PreDeleteItem] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint, nint, int>)&PreDeleteItem;
            return (nint)table;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(Instance* self, Guid* requested, nint* value)
        {
            if (value == null) return unchecked((int)0x80004003);
            *value = 0;
            if (requested == null) return unchecked((int)0x80004003);
            if (*requested != Unknown && *requested != Abi.FileOperationProgressSink.Iid) return unchecked((int)0x80004002);
            Interlocked.Increment(ref self->References); *value = (nint)self; return 0;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Release(Instance* self)
        {
            var count = Interlocked.Decrement(ref self->References);
            if (count == 0) NativeMemory.Free(self);
            return (uint)count;
        }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Ok(Instance* self) => 0;
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int PreDeleteItem(Instance* self, uint flags, nint item)
        {
            if ((flags & 0x80) != 0) return 0; // TSF_DELETE_RECYCLE_IF_POSSIBLE
            self->Refused = 1;
            return unchecked((int)0x80004004); // E_ABORT
        }
    }
}
