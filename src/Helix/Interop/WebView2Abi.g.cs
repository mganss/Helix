// Generated from Microsoft.Web.WebView2 1.0.3800.47 headers by scripts/generate-webview-abi.ps1.
// Slots include the inherited IUnknown methods. These are ABI declarations, not managed COM wrappers.
namespace Helix.Interop;
internal static class WebView2Abi
{
    internal static class EnvironmentOptions
    {
        internal static readonly Guid Iid = new(0x2fde08a8u, 0x1e9a, 0x4766, 0x8c, 0x05, 0x95, 0xa9, 0xce, 0xb9, 0xd1, 0xc5);
        internal const int get_AdditionalBrowserArguments = 3;
        internal const int put_AdditionalBrowserArguments = 4;
        internal const int get_Language = 5;
        internal const int put_Language = 6;
        internal const int get_TargetCompatibleBrowserVersion = 7;
        internal const int put_TargetCompatibleBrowserVersion = 8;
        internal const int get_AllowSingleSignOnUsingOSPrimaryAccount = 9;
        internal const int put_AllowSingleSignOnUsingOSPrimaryAccount = 10;
    }
    internal static class Environment3
    {
        internal static readonly Guid Iid = new(0x80a22ae3u, 0xbe7c, 0x4ce2, 0xaf, 0xe1, 0x5a, 0x50, 0x05, 0x6c, 0xde, 0xeb);
        internal const int CreateCoreWebView2CompositionController = 9;
        internal const int CreateWebResourceResponse = 4;
        internal const int CreateCoreWebView2PointerInfo = 10;
    }
    internal static class PointerInfo
    {
        internal static readonly Guid Iid = new(0xe6995887u, 0xd10d, 0x4f5d, 0x93, 0x59, 0x4c, 0xe4, 0x6e, 0x4f, 0x96, 0xb9);
        internal const int put_PointerKind = 4;
        internal const int put_PointerId = 6;
        internal const int put_FrameId = 8;
        internal const int put_PointerFlags = 10;
        internal const int put_PointerDeviceRect = 12;
        internal const int put_DisplayRect = 14;
        internal const int put_PixelLocation = 16;
        internal const int put_HimetricLocation = 18;
        internal const int put_PixelLocationRaw = 20;
        internal const int put_HimetricLocationRaw = 22;
        internal const int put_Time = 24;
        internal const int put_HistoryCount = 26;
        internal const int put_InputData = 28;
        internal const int put_KeyStates = 30;
        internal const int put_PerformanceCount = 32;
        internal const int put_ButtonChangeKind = 34;
        internal const int put_PenFlags = 36;
        internal const int put_PenMask = 38;
        internal const int put_PenPressure = 40;
        internal const int put_PenRotation = 42;
        internal const int put_PenTiltX = 44;
        internal const int put_PenTiltY = 46;
        internal const int put_TouchFlags = 48;
        internal const int put_TouchMask = 50;
        internal const int put_TouchContact = 52;
        internal const int put_TouchContactRaw = 54;
        internal const int put_TouchOrientation = 56;
        internal const int put_TouchPressure = 58;
    }
    internal static class Controller
    {
        internal static readonly Guid Iid = new(0x4d00c0d1u, 0x9434, 0x4eb6, 0x80, 0x78, 0x86, 0x97, 0xa5, 0x60, 0x33, 0x4f);
        internal const int put_Bounds = 6;
        internal const int NotifyParentWindowPositionChanged = 23;
        internal const int get_CoreWebView2 = 25;
        internal const int put_IsVisible = 4;
        internal const int MoveFocus = 12;
        internal const int Close = 24;
        internal const int add_AcceleratorKeyPressed = 19;
        internal const int remove_AcceleratorKeyPressed = 20;
        internal const int put_ZoomFactor = 8;
    }
    internal static class Controller2
    {
        internal static readonly Guid Iid = new(0xc979903eu, 0xd4ca, 0x4228, 0x92, 0xeb, 0x47, 0xee, 0x3f, 0xa9, 0x6e, 0xab);
        internal const int get_DefaultBackgroundColor = 26;
        internal const int put_DefaultBackgroundColor = 27;
    }
    internal static class CompositionController
    {
        internal static readonly Guid Iid = new(0x3df9b733u, 0xb9ae, 0x4a15, 0x86, 0xb4, 0xeb, 0x9e, 0xe9, 0x82, 0x64, 0x69);
        internal const int put_RootVisualTarget = 4;
        internal const int SendMouseInput = 5;
        internal const int SendPointerInput = 6;
        internal const int get_Cursor = 7;
        internal const int add_CursorChanged = 9;
        internal const int remove_CursorChanged = 10;
    }
    internal static class CompositionController4
    {
        internal static readonly Guid Iid = new(0x7C367B9Bu, 0x3D2B, 0x450F, 0x9E, 0x58, 0xD6, 0x1A, 0x20, 0xF4, 0x86, 0xAA);
        internal const int GetNonClientRegionAtPoint = 16;
    }
    internal static class CompositionController3
    {
        internal static readonly Guid Iid = new(0x9570570eu, 0x4d76, 0x4361, 0x9e, 0xe1, 0xf0, 0x4d, 0x0d, 0xbd, 0xfb, 0x1e);
        internal const int DragEnter = 12;
        internal const int DragLeave = 13;
        internal const int DragOver = 14;
        internal const int Drop = 15;
    }
    internal static class WebView
    {
        internal static readonly Guid Iid = new(0x76eceacbu, 0x0462, 0x4d94, 0xac, 0x83, 0x42, 0x3a, 0x67, 0x93, 0x77, 0x5e);
        internal const int add_WindowCloseRequested = 59;
        internal const int remove_WindowCloseRequested = 60;
        internal const int get_Settings = 3;
        internal const int Navigate = 5;
        internal const int NavigateToString = 6;
        internal const int add_WebResourceRequested = 55;
        internal const int remove_WebResourceRequested = 56;
        internal const int AddWebResourceRequestedFilter = 57;
        internal const int add_NavigationStarting = 7;
        internal const int remove_NavigationStarting = 8;
        internal const int add_NavigationCompleted = 15;
        internal const int remove_NavigationCompleted = 16;
        internal const int add_NewWindowRequested = 44;
        internal const int remove_NewWindowRequested = 45;
        internal const int add_PermissionRequested = 23;
        internal const int remove_PermissionRequested = 24;
        internal const int add_WebMessageReceived = 34;
        internal const int remove_WebMessageReceived = 35;
        internal const int AddScriptToExecuteOnDocumentCreated = 27;
        internal const int PostWebMessageAsJson = 32;
        internal const int ExecuteScript = 29;
        internal const int OpenDevToolsWindow = 51;
    }
    internal static class WebResourceRequestedEventArgs
    {
        internal static readonly Guid Iid = new(0x453e667fu, 0x12c7, 0x49d4, 0xbe, 0x6d, 0xdd, 0xbe, 0x79, 0x56, 0xf5, 0x7a);
        internal const int get_Request = 3;
        internal const int put_Response = 5;
        internal const int GetDeferral = 6;
    }
    internal static class Deferral
    {
        internal static readonly Guid Iid = new(0xc10e7f7bu, 0xb585, 0x46f0, 0xa6, 0x23, 0x8b, 0xef, 0xbf, 0x3e, 0x4e, 0xe0);
        internal const int Complete = 3;
    }
    internal static class WebResourceRequest
    {
        internal static readonly Guid Iid = new(0x97055cd4u, 0x512c, 0x4264, 0x8b, 0x5f, 0xe3, 0xf4, 0x46, 0xce, 0xa6, 0xa5);
        internal const int get_Uri = 3;
    }
    internal static class WebResourceRequestedEventHandler
    {
        internal static readonly Guid Iid = new(0xab00b74cu, 0x15f1, 0x4646, 0x80, 0xe8, 0xe7, 0x63, 0x41, 0xd2, 0x5d, 0x71);
    }
    internal static class WindowCloseRequestedEventHandler
    {
        internal static readonly Guid Iid = new(0x5c19e9e0u, 0x092f, 0x486b, 0xaf, 0xfa, 0xca, 0x82, 0x31, 0x91, 0x30, 0x39);
    }
    internal static class WebView3
    {
        internal static readonly Guid Iid = new(0xA0D6DF20u, 0x3B92, 0x416D, 0xAA, 0x0C, 0x43, 0x7A, 0x9C, 0x72, 0x78, 0x57);
        internal const int SetVirtualHostNameToFolderMapping = 71;
    }
    internal static class WebView11
    {
        internal static readonly Guid Iid = new(0x0be78e56u, 0xc193, 0x4051, 0xb9, 0x43, 0x23, 0xb4, 0x60, 0xc0, 0x8b, 0xdb);
        internal const int add_ContextMenuRequested = 100;
        internal const int remove_ContextMenuRequested = 101;
    }
    internal static class WebView7
    {
        internal static readonly Guid Iid = new(0x79c24d83u, 0x09a3, 0x45ae, 0x94, 0x18, 0x48, 0x7f, 0x32, 0xa5, 0x87, 0x40);
        internal const int PrintToPdf = 80;
    }
    internal static class WebView16
    {
        internal static readonly Guid Iid = new(0x0EB34DC9u, 0x9F91, 0x41E1, 0x86, 0x39, 0x95, 0xCD, 0x59, 0x43, 0x90, 0x6B);
        internal const int Print = 113;
        internal const int ShowPrintUI = 114;
    }
    internal static class Environment6
    {
        internal static readonly Guid Iid = new(0xe59ee362u, 0xacbd, 0x4857, 0x9a, 0x8e, 0xd3, 0x64, 0x4d, 0x94, 0x59, 0xa9);
        internal const int CreatePrintSettings = 14;
    }
    internal static class WebView28
    {
        internal static readonly Guid Iid = new(0x62e50381u, 0x5bf5, 0x51a8, 0xaa, 0xe0, 0xf2, 0x0a, 0x3a, 0x9c, 0x8a, 0x90);
        internal const int get_Find = 135;
    }
    internal static class Environment15
    {
        internal static readonly Guid Iid = new(0x2ac5ebfbu, 0xe654, 0x5961, 0xa6, 0x67, 0x79, 0x71, 0x88, 0x5c, 0x7b, 0x27);
        internal const int CreateFindOptions = 29;
    }
    internal static class Find
    {
        internal static readonly Guid Iid = new(0xa3ec0f5fu, 0xddbc, 0x54ed, 0x85, 0x46, 0xaf, 0x75, 0xa7, 0x85, 0xb9, 0xa6);
        internal const int get_ActiveMatchIndex = 3;
        internal const int get_MatchCount = 4;
        internal const int add_ActiveMatchIndexChanged = 5;
        internal const int remove_ActiveMatchIndexChanged = 6;
        internal const int add_MatchCountChanged = 7;
        internal const int remove_MatchCountChanged = 8;
        internal const int Start = 9;
        internal const int FindNext = 10;
        internal const int FindPrevious = 11;
        internal const int Stop = 12;
    }
    internal static class FindOptions
    {
        internal static readonly Guid Iid = new(0xe82e3b2bu, 0xa4af, 0x5bc6, 0x94, 0xc6, 0x18, 0xb4, 0x41, 0x57, 0xa1, 0x6c);
        internal const int put_FindTerm = 4;
        internal const int put_IsCaseSensitive = 6;
        internal const int put_ShouldHighlightAllMatches = 8;
        internal const int put_ShouldMatchWord = 10;
        internal const int put_SuppressDefaultFindDialog = 12;
    }
    internal static class PrintSettings
    {
        internal static readonly Guid Iid = new(0x377f3721u, 0xc74e, 0x48ca, 0x8d, 0xb1, 0xdf, 0x68, 0xe5, 0x1d, 0x60, 0xe2);
        internal const int put_Orientation = 4;
        internal const int put_ShouldPrintBackgrounds = 20;
        internal const int put_ShouldPrintHeaderAndFooter = 24;
        internal const int put_FooterUri = 28;
    }
    internal static class PrintSettings2
    {
        internal static readonly Guid Iid = new(0xCA7F0E1Fu, 0x3484, 0x41D1, 0x8C, 0x1A, 0x65, 0xCD, 0x44, 0xA6, 0x3F, 0x8D);
        internal const int put_PageRanges = 30;
        internal const int put_Copies = 34;
        internal const int put_PrinterName = 44;
    }
    internal static class Settings
    {
        internal static readonly Guid Iid = new(0xe562e4f0u, 0xd7fa, 0x43ac, 0x8d, 0x71, 0xc0, 0x51, 0x50, 0x49, 0x9f, 0x00);
        internal const int put_AreHostObjectsAllowed = 16;
        internal const int put_AreDefaultContextMenusEnabled = 14;
        internal const int put_IsStatusBarEnabled = 10;
        internal const int put_IsZoomControlEnabled = 18;
        internal const int put_AreDevToolsEnabled = 12;
        internal const int get_AreDefaultContextMenusEnabled = 13;
        internal const int get_AreDevToolsEnabled = 11;
    }
    internal static class Settings3
    {
        internal static readonly Guid Iid = new(0xfdb5ab74u, 0xaf33, 0x4854, 0x84, 0xf0, 0x0a, 0x63, 0x1d, 0xeb, 0x5e, 0xba);
        internal const int put_AreBrowserAcceleratorKeysEnabled = 24;
    }
    internal static class Settings4
    {
        internal static readonly Guid Iid = new(0xcb56846cu, 0x4168, 0x4d53, 0xb0, 0x4f, 0x03, 0xb6, 0xd6, 0x79, 0x6f, 0xf2);
        internal const int put_IsPasswordAutosaveEnabled = 26;
        internal const int put_IsGeneralAutofillEnabled = 28;
        internal const int get_IsPasswordAutosaveEnabled = 25;
        internal const int get_IsGeneralAutofillEnabled = 27;
    }
    internal static class Settings5
    {
        internal static readonly Guid Iid = new(0x183e7052u, 0x1d03, 0x43a0, 0xab, 0x99, 0x98, 0xe0, 0x43, 0xb6, 0x6b, 0x39);
        internal const int put_IsPinchZoomEnabled = 30;
    }
    internal static class Settings9
    {
        internal static readonly Guid Iid = new(0x0528a73bu, 0xe92d, 0x49f4, 0x92, 0x7a, 0xe5, 0x47, 0xdd, 0xda, 0xa3, 0x7d);
        internal const int put_IsNonClientRegionSupportEnabled = 38;
    }
    internal static class AcceleratorKeyPressedEventArgs
    {
        internal static readonly Guid Iid = new(0x9f760f8au, 0xfb79, 0x42be, 0x99, 0x90, 0x7b, 0x56, 0x90, 0x0f, 0xa9, 0xc7);
        internal const int get_VirtualKey = 4;
        internal const int get_KeyEventKind = 3;
        internal const int get_KeyEventLParam = 5;
        internal const int put_Handled = 8;
    }
    internal static class NavigationStartingEventArgs
    {
        internal static readonly Guid Iid = new(0x5b495469u, 0xe119, 0x438a, 0x9b, 0x18, 0x76, 0x04, 0xf2, 0x5f, 0x2e, 0x49);
        internal const int get_Uri = 3;
        internal const int get_IsUserInitiated = 4;
        internal const int put_Cancel = 8;
    }
    internal static class NavigationCompletedEventArgs
    {
        internal static readonly Guid Iid = new(0x30d68b7du, 0x20d9, 0x4752, 0xa9, 0xca, 0xec, 0x84, 0x48, 0xfb, 0xb5, 0xc1);
        internal const int get_IsSuccess = 3;
        internal const int get_WebErrorStatus = 4;
    }
    internal static class NewWindowRequestedEventArgs
    {
        internal static readonly Guid Iid = new(0x34acb11cu, 0xfc37, 0x4418, 0x91, 0x32, 0xf9, 0xc2, 0x1d, 0x1e, 0xaf, 0xb9);
        internal const int get_Uri = 3;
        internal const int get_IsUserInitiated = 8;
        internal const int put_Handled = 6;
    }
    internal static class PermissionRequestedEventArgs
    {
        internal static readonly Guid Iid = new(0x973ae2efu, 0xff18, 0x4894, 0x8f, 0xb2, 0x3c, 0x75, 0x8f, 0x04, 0x68, 0x10);
        internal const int put_State = 7;
    }
    internal static class ContextMenuRequestedEventArgs
    {
        internal static readonly Guid Iid = new(0xa1d309eeu, 0xc03f, 0x11eb, 0x85, 0x29, 0x02, 0x42, 0xac, 0x13, 0x00, 0x03);
        internal const int get_ContextMenuTarget = 4;
        internal const int put_Handled = 8;
    }
    internal static class ContextMenuTarget
    {
        internal static readonly Guid Iid = new(0xb8611d99u, 0xeed6, 0x4f3f, 0x90, 0x2c, 0xa1, 0x98, 0x50, 0x2a, 0xd4, 0x72);
        internal const int get_IsEditable = 4;
    }
    internal static class WebMessageReceivedEventArgs
    {
        internal static readonly Guid Iid = new(0x0f99a40cu, 0xe962, 0x4207, 0x9e, 0x92, 0xe3, 0xd5, 0x42, 0xef, 0xf8, 0x49);
        internal const int get_Source = 3;
        internal const int TryGetWebMessageAsString = 5;
        internal const int get_WebMessageAsJson = 4;
    }
    internal static class WebMessageReceivedEventArgs2
    {
        internal static readonly Guid Iid = new(0x06fc7ab7u, 0xc90c, 0x4297, 0x93, 0x89, 0x33, 0xca, 0x01, 0xcf, 0x6d, 0x5e);
        internal const int get_AdditionalObjects = 6;
    }
    internal static class ObjectCollectionView
    {
        internal static readonly Guid Iid = new(0x0f36fd87u, 0x4f69, 0x4415, 0x98, 0xda, 0x88, 0x8f, 0x89, 0xfb, 0x9a, 0x33);
        internal const int get_Count = 3;
        internal const int GetValueAtIndex = 4;
    }
    internal static class File
    {
        internal static readonly Guid Iid = new(0xf2c19559u, 0x6bc1, 0x4583, 0xa7, 0x57, 0x90, 0x02, 0x1b, 0xe9, 0xaf, 0xec);
        internal const int get_Path = 3;
    }
    internal static class CreateCoreWebView2EnvironmentCompletedHandler
    {
        internal static readonly Guid Iid = new(0x4e8a3389u, 0xc9d8, 0x4bd2, 0xb6, 0xb5, 0x12, 0x4f, 0xee, 0x6c, 0xc1, 0x4d);
    }
    internal static class CreateCoreWebView2CompositionControllerCompletedHandler
    {
        internal static readonly Guid Iid = new(0x02fab84bu, 0x1428, 0x4fb7, 0xad, 0x45, 0x1b, 0x2e, 0x64, 0x73, 0x61, 0x84);
    }
    internal static class AcceleratorKeyPressedEventHandler
    {
        internal static readonly Guid Iid = new(0xb29c7e28u, 0xfa79, 0x41a8, 0x8e, 0x44, 0x65, 0x81, 0x1c, 0x76, 0xdc, 0xb2);
    }
    internal static class NavigationStartingEventHandler
    {
        internal static readonly Guid Iid = new(0x9adbe429u, 0xf36d, 0x432b, 0x9d, 0xdc, 0xf8, 0x88, 0x1f, 0xbd, 0x76, 0xe3);
    }
    internal static class NavigationCompletedEventHandler
    {
        internal static readonly Guid Iid = new(0xd33a35bfu, 0x1c49, 0x4f98, 0x93, 0xab, 0x00, 0x6e, 0x05, 0x33, 0xfe, 0x1c);
    }
    internal static class NewWindowRequestedEventHandler
    {
        internal static readonly Guid Iid = new(0xd4c185feu, 0xc81c, 0x4989, 0x97, 0xaf, 0x2d, 0x3f, 0xa7, 0xab, 0x56, 0x51);
    }
    internal static class PermissionRequestedEventHandler
    {
        internal static readonly Guid Iid = new(0x15e1c6a3u, 0xc72a, 0x4df3, 0x91, 0xd7, 0xd0, 0x97, 0xfb, 0xec, 0x6b, 0xfd);
    }
    internal static class ContextMenuRequestedEventHandler
    {
        internal static readonly Guid Iid = new(0x04d3fe1du, 0xab87, 0x42fb, 0xa8, 0x98, 0xda, 0x24, 0x1d, 0x35, 0xb6, 0x3c);
    }
    internal static class WebMessageReceivedEventHandler
    {
        internal static readonly Guid Iid = new(0x57213f19u, 0x00e6, 0x49fa, 0x8e, 0x07, 0x89, 0x8e, 0xa0, 0x1e, 0xcb, 0xd2);
    }
    internal static class CursorChangedEventHandler
    {
        internal static readonly Guid Iid = new(0x9da43cccu, 0x26e1, 0x4dad, 0xb5, 0x6c, 0xd8, 0x96, 0x1c, 0x94, 0xc5, 0x71);
    }
    internal static class AddScriptToExecuteOnDocumentCreatedCompletedHandler
    {
        internal static readonly Guid Iid = new(0xb99369f3u, 0x9b11, 0x47b5, 0xbc, 0x6f, 0x8e, 0x78, 0x95, 0xfc, 0xea, 0x17);
    }
    internal static class ExecuteScriptCompletedHandler
    {
        internal static readonly Guid Iid = new(0x49511172u, 0xcc67, 0x4bca, 0x99, 0x23, 0x13, 0x71, 0x12, 0xf4, 0xc4, 0xcc);
    }
    internal static class PrintCompletedHandler
    {
        internal static readonly Guid Iid = new(0x8fd80075u, 0xed08, 0x42db, 0x85, 0x70, 0xf5, 0xd1, 0x49, 0x77, 0x46, 0x1e);
    }
    internal static class PrintToPdfCompletedHandler
    {
        internal static readonly Guid Iid = new(0xccf1ef04u, 0xfd8e, 0x4d5f, 0xb2, 0xde, 0x09, 0x83, 0xe4, 0x1b, 0x8c, 0x36);
    }
    internal static class FindStartCompletedHandler
    {
        internal static readonly Guid Iid = new(0x6a90ecafu, 0x44b0, 0x5bd9, 0x8f, 0x07, 0x19, 0x67, 0xe1, 0x7b, 0xe9, 0xfb);
    }
    internal static class FindActiveMatchIndexChangedEventHandler
    {
        internal static readonly Guid Iid = new(0x0054f514u, 0x9a8e, 0x5876, 0xae, 0xd5, 0x30, 0xb3, 0x7f, 0x8c, 0x86, 0xa5);
    }
    internal static class FindMatchCountChangedEventHandler
    {
        internal static readonly Guid Iid = new(0xda0d6827u, 0x4254, 0x5b10, 0xa6, 0xd9, 0x41, 0x20, 0x76, 0xaf, 0xc9, 0xf3);
    }
}
