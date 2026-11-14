using System.Runtime.InteropServices;
using Helix.Interop;

internal static unsafe class InteropChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(sizeof(Win32.Point) == 8 && sizeof(Win32.Rect) == 16, "POINT and RECT must match the Windows ABI.");
        check(sizeof(Win32.WindowClass) == 80 && sizeof(Win32.Message) == 48, "x64 window structures must preserve pointer alignment.");
        check(sizeof(Win32.AppBarData) == 48 && sizeof(Win32.TrackMouse) == 24, "x64 app bar/mouse structures must match the Windows ABI.");
        check(sizeof(Win32.Paint) == 72, "PAINTSTRUCT must match the Windows x64 ABI for background painting.");
        check(sizeof(Win32.NotifyIconData) == 976 && Marshal.OffsetOf<Win32.NotifyIconData>("Version") == 816 && Marshal.OffsetOf<Win32.NotifyIconData>("BalloonIcon") == 968,
            "NOTIFYICONDATAW must match the Windows x64 ABI.");
        check(sizeof(Win32.WindowPlacement) == 44 && sizeof(Win32.CopyData) == 24 && sizeof(Win32.HighContrast) == 16 && sizeof(Win32.FilterSpec) == 16,
            "WINDOWPLACEMENT, COPYDATASTRUCT, HIGHCONTRASTW and COMDLG_FILTERSPEC must match the Windows x64 ABI.");
        check(sizeof(Win32.PointerInfo) == 96 && sizeof(Win32.PointerTouchInfo) == 144 && sizeof(Win32.PointerPenInfo) == 120
            && Marshal.OffsetOf<Win32.PointerInfo>("Performance") == 80 && Marshal.OffsetOf<Win32.PointerTouchInfo>("Contact") == 104,
            "POINTER_INFO, POINTER_TOUCH_INFO and POINTER_PEN_INFO must match the Windows x64 ABI.");
        check(sizeof(Win32.BitmapInfoHeader) == 40 && sizeof(Win32.IconInfo) == 32 && Marshal.OffsetOf<Win32.IconInfo>("Mask") == 16,
            "BITMAPINFOHEADER and ICONINFO must match the Windows x64 ABI.");
        check(sizeof(Win32.FlashInfo) == 32 && Marshal.OffsetOf<Win32.FlashInfo>("Flags") == 16 && sizeof(Win32.ReasonContext) == 32 && Marshal.OffsetOf<Win32.ReasonContext>("Text") == 8,
            "FLASHWINFO and REASON_CONTEXT must match the Windows x64 ABI.");
        check(sizeof(Win32.UserInputData) == 16&& Marshal.OffsetOf<Win32.UserInputData>("Value") == 8, "NOTIFICATION_USER_INPUT_DATA must match the Windows x64 ABI.");
        var iid = WebView2Abi.WebMessageReceivedEventHandler.Iid;
        var unknown = new Guid("00000000-0000-0000-C000-000000000046");
        var calls = 0;
        nint observed = 0;
        using var callback = new ComCallback(iid, (nint sender, nint args) => { calls++; observed = sender ^ args; }, _ => throw new Exception("Unexpected callback error"));
        var pointer = callback.Pointer;
        var queried = Com.Query(pointer, iid);
        check(queried == pointer, "QueryInterface must return the callback interface and retain it.");
        Com.Release(ref queried);
        queried = Com.Query(pointer, unknown);
        check(queried == pointer, "Callbacks must expose IUnknown.");
        Com.Release(ref queried);
        var hr = Com.TryQuery(pointer, Guid.Empty, out queried);
        check(hr == unchecked((int)0x80004002) && queried == 0, "Unknown interfaces must return E_NOINTERFACE and a null output.");
        Com.AddRef(pointer); // Model the runtime retaining an event callback past our local registration scope.
        callback.Dispose();
        GC.Collect(); GC.WaitForPendingFinalizers();
        var first = unchecked((nint)0x123456789L); var second = unchecked((nint)0xABCDEF123L);
        hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Com.Method(pointer, 3))(pointer, first, second);
        check(hr == 0 && calls == 1 && observed == (first ^ second), "A retained callback must survive collection and preserve 64-bit event arguments.");
        Com.Release(ref pointer);
        var failure = unchecked((int)0x80004005);
        var completedResult = 0; nint completedValue = 0;
        using var completion = new ComCallback(WebView2Abi.ExecuteScriptCompletedHandler.Iid,
            (int status, nint value) => { completedResult = status; completedValue = value; }, _ => { });
        ((delegate* unmanaged[Stdcall]<nint, int, nint, int>)Com.Method(completion.Pointer, 3))(completion.Pointer, failure, second);
        check(completedResult == failure && completedValue == second, "Completion callbacks must preserve signed HRESULT and pointer parameters.");
        var reported = false;
        using var throwing = new ComCallback(iid, (nint _, nint _) => throw new InvalidOperationException("test"), _ => reported = true);
        hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Com.Method(throwing.Pointer, 3))(throwing.Pointer, 0, 0);
        check(hr < 0 && reported, "Managed exceptions must be reported and converted to HRESULTs inside the COM callback boundary.");
    }
}
