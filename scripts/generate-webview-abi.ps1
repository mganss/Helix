param([switch]$Check)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
$include = Join-Path $packages 'microsoft.web.webview2/1.0.3800.47/build/native/include'
$headers = [IO.File]::ReadAllText((Join-Path $include 'WebView2.h'))
$interfaces = [ordered]@{
    EnvironmentOptions = @('get_AdditionalBrowserArguments','put_AdditionalBrowserArguments','get_Language','put_Language','get_TargetCompatibleBrowserVersion','put_TargetCompatibleBrowserVersion','get_AllowSingleSignOnUsingOSPrimaryAccount','put_AllowSingleSignOnUsingOSPrimaryAccount')
    Environment3 = @('CreateCoreWebView2CompositionController','CreateWebResourceResponse','CreateCoreWebView2PointerInfo')
    PointerInfo = @('put_PointerKind','put_PointerId','put_FrameId','put_PointerFlags','put_PointerDeviceRect','put_DisplayRect','put_PixelLocation','put_HimetricLocation','put_PixelLocationRaw','put_HimetricLocationRaw','put_Time','put_HistoryCount','put_InputData','put_KeyStates','put_PerformanceCount','put_ButtonChangeKind','put_PenFlags','put_PenMask','put_PenPressure','put_PenRotation','put_PenTiltX','put_PenTiltY','put_TouchFlags','put_TouchMask','put_TouchContact','put_TouchContactRaw','put_TouchOrientation','put_TouchPressure')
    Controller = @('put_Bounds','NotifyParentWindowPositionChanged','get_CoreWebView2','put_IsVisible','MoveFocus','Close','add_AcceleratorKeyPressed','remove_AcceleratorKeyPressed','put_ZoomFactor')
    Controller2 = @('get_DefaultBackgroundColor','put_DefaultBackgroundColor')
    CompositionController = @('put_RootVisualTarget','SendMouseInput','SendPointerInput','get_Cursor','add_CursorChanged','remove_CursorChanged')
    CompositionController4 = @('GetNonClientRegionAtPoint')
    CompositionController3 = @('DragEnter','DragLeave','DragOver','Drop')
    '' = @('add_WindowCloseRequested','remove_WindowCloseRequested','get_Settings','Navigate','NavigateToString','add_WebResourceRequested','remove_WebResourceRequested','AddWebResourceRequestedFilter','add_NavigationStarting','remove_NavigationStarting','add_NavigationCompleted','remove_NavigationCompleted','add_NewWindowRequested','remove_NewWindowRequested','add_PermissionRequested','remove_PermissionRequested','add_WebMessageReceived','remove_WebMessageReceived','AddScriptToExecuteOnDocumentCreated','PostWebMessageAsJson','ExecuteScript','OpenDevToolsWindow')
    WebResourceRequestedEventArgs = @('get_Request','put_Response','GetDeferral')
    Deferral = @('Complete')
    WebResourceRequest = @('get_Uri')
    WebResourceRequestedEventHandler = @()
    WindowCloseRequestedEventHandler = @()
    _3 = @('SetVirtualHostNameToFolderMapping')
    _11 = @('add_ContextMenuRequested','remove_ContextMenuRequested')
    _7 = @('PrintToPdf')
    _16 = @('Print','ShowPrintUI')
    Environment6 = @('CreatePrintSettings')
    _28 = @('get_Find')
    Environment15 = @('CreateFindOptions')
    Find = @('get_ActiveMatchIndex','get_MatchCount','add_ActiveMatchIndexChanged','remove_ActiveMatchIndexChanged','add_MatchCountChanged','remove_MatchCountChanged','Start','FindNext','FindPrevious','Stop')
    FindOptions = @('put_FindTerm','put_IsCaseSensitive','put_ShouldHighlightAllMatches','put_ShouldMatchWord','put_SuppressDefaultFindDialog')
    PrintSettings = @('put_Orientation','put_ShouldPrintBackgrounds','put_ShouldPrintHeaderAndFooter','put_FooterUri')
    PrintSettings2 = @('put_PageRanges','put_Copies','put_PrinterName')
    Settings = @('put_AreHostObjectsAllowed','put_AreDefaultContextMenusEnabled','put_IsStatusBarEnabled','put_IsZoomControlEnabled','put_AreDevToolsEnabled','get_AreDefaultContextMenusEnabled','get_AreDevToolsEnabled')
    Settings3 = @('put_AreBrowserAcceleratorKeysEnabled')
    Settings4 = @('put_IsPasswordAutosaveEnabled','put_IsGeneralAutofillEnabled','get_IsPasswordAutosaveEnabled','get_IsGeneralAutofillEnabled')
    Settings5 = @('put_IsPinchZoomEnabled')
    Settings9 = @('put_IsNonClientRegionSupportEnabled')
    AcceleratorKeyPressedEventArgs = @('get_VirtualKey','get_KeyEventKind','get_KeyEventLParam','put_Handled')
    NavigationStartingEventArgs = @('get_Uri','get_IsUserInitiated','put_Cancel')
    NavigationCompletedEventArgs = @('get_IsSuccess','get_WebErrorStatus')
    NewWindowRequestedEventArgs = @('get_Uri','get_IsUserInitiated','put_Handled')
    PermissionRequestedEventArgs = @('put_State')
    ContextMenuRequestedEventArgs = @('get_ContextMenuTarget','put_Handled')
    ContextMenuTarget = @('get_IsEditable')
    WebMessageReceivedEventArgs = @('get_Source','TryGetWebMessageAsString','get_WebMessageAsJson')
    WebMessageReceivedEventArgs2 = @('get_AdditionalObjects')
    ObjectCollectionView = @('get_Count','GetValueAtIndex')
    File = @('get_Path')
    CreateCoreWebView2EnvironmentCompletedHandler = @()
    CreateCoreWebView2CompositionControllerCompletedHandler = @()
    AcceleratorKeyPressedEventHandler = @()
    NavigationStartingEventHandler = @()
    NavigationCompletedEventHandler = @()
    NewWindowRequestedEventHandler = @()
    PermissionRequestedEventHandler = @()
    ContextMenuRequestedEventHandler = @()
    WebMessageReceivedEventHandler = @()
    CursorChangedEventHandler = @()
    AddScriptToExecuteOnDocumentCreatedCompletedHandler = @()
    ExecuteScriptCompletedHandler = @()
    PrintCompletedHandler = @()
    PrintToPdfCompletedHandler = @()
    FindStartCompletedHandler = @()
    FindActiveMatchIndexChangedEventHandler = @()
    FindMatchCountChangedEventHandler = @()
}
$output = [Text.StringBuilder]::new()
[void]$output.AppendLine('// Generated from Microsoft.Web.WebView2 1.0.3800.47 headers by scripts/generate-webview-abi.ps1.')
[void]$output.AppendLine('// Slots include the inherited IUnknown methods. These are ABI declarations, not managed COM wrappers.')
[void]$output.AppendLine('namespace Helix.Interop;')
[void]$output.AppendLine('internal static class WebView2Abi')
[void]$output.AppendLine('{')
foreach ($entry in $interfaces.GetEnumerator()) {
    $name = 'ICoreWebView2' + $entry.Key
    $identifier = if ($entry.Key -eq '') { 'WebView' } elseif ($entry.Key.StartsWith('_')) { 'WebView' + $entry.Key.Substring(1) } else { $entry.Key }
    $iid = [regex]::Match($headers, 'MIDL_INTERFACE\("([^"]+)"\)\s*' + [regex]::Escape($name) + '\s*:')
    if (!$iid.Success) { throw "Missing IID for $name" }
    $body = [regex]::Match($headers, 'typedef struct ' + [regex]::Escape($name) + 'Vtbl\s*\{([\s\S]*?)END_INTERFACE')
    if (!$body.Success) { throw "Missing vtable for $name" }
    $methods = @([regex]::Matches($body.Groups[1].Value, '\(\s*STDMETHODCALLTYPE\s*\*(\w+)\s*\)') | ForEach-Object { $_.Groups[1].Value })
    [void]$output.AppendLine("    internal static class $identifier")
    [void]$output.AppendLine('    {')
    $guid = $iid.Groups[1].Value.Replace('-', '')
    $arguments = @('0x{0}u' -f $guid.Substring(0,8))
    $arguments += '0x{0}' -f $guid.Substring(8,4)
    $arguments += '0x{0}' -f $guid.Substring(12,4)
    for ($index = 16; $index -lt 32; $index += 2) { $arguments += '0x' + $guid.Substring($index,2) }
    [void]$output.AppendLine('        internal static readonly Guid Iid = new(' + ($arguments -join ', ') + ');')
    foreach ($method in $entry.Value) {
        $slot = [Array]::IndexOf($methods, $method)
        if ($slot -lt 3) { throw "Missing $name.$method" }
        [void]$output.AppendLine("        internal const int $method = $slot;")
    }
    [void]$output.AppendLine('    }')
}
[void]$output.AppendLine('}')
function Write-Generated($path, $text, $what) {
    $generated = $text.Replace("`r`n", "`n")
    if ($Check) {
        if ([IO.File]::ReadAllText($path).Replace("`r`n", "`n") -cne $generated) { throw "$what declarations differ from the pinned SDK headers." }
    } else {
        [IO.Directory]::CreateDirectory((Split-Path $path -Parent)) | Out-Null
        [IO.File]::WriteAllText($path, $generated)
    }
}
function Format-Iid($text) {
    $guid = $text.Replace('-', '')
    $arguments = @('0x{0}u' -f $guid.Substring(0,8))
    $arguments += '0x{0}' -f $guid.Substring(8,4)
    $arguments += '0x{0}' -f $guid.Substring(12,4)
    for ($index = 16; $index -lt 32; $index += 2) { $arguments += '0x' + $guid.Substring($index,2) }
    'new(' + ($arguments -join ', ') + ')'
}
Write-Generated (Join-Path $repo 'src/Helix/Interop/WebView2Abi.g.cs') $output.ToString() 'WebView2 ABI'

# Toast notifications: WinRT and COM interfaces from the Windows 10 SDK 10.0.19041.0 headers (Windows 10 2004; the APIs used
# exist since 1607). Namespace entries are WinRT runtime interfaces, Generic entries parameterized interface specializations
# (IID from their uuid(...) specialization), and the rest classic COM interfaces.
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Include/10.0.19041.0'
$notifications = 'winrt/windows.ui.notifications.h'
$windows = @(
    @{ Id = 'ToastNotificationManagerStatics'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('CreateToastNotifierWithId') }
    @{ Id = 'ToastNotificationManagerStatics2'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('get_History') }
    @{ Id = 'ToastNotificationFactory'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('CreateToastNotification') }
    @{ Id = 'ToastNotification'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('put_ExpirationTime') }
    @{ Id = 'ToastNotification2'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('put_Tag','get_Tag','put_Group','put_SuppressPopup') }
    @{ Id = 'ToastNotification4'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('put_Data') }
    @{ Id = 'ToastNotifier'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('Show') }
    @{ Id = 'ToastNotifier2'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('UpdateWithTagAndGroup') }
    @{ Id = 'ToastNotificationHistory'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('RemoveGroupedTagWithId','ClearWithId') }
    @{ Id = 'ToastNotificationHistory2'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('GetHistoryWithId') }
    @{ Id = 'NotificationData'; Header = $notifications; Namespace = 'Windows.UI.Notifications'; Methods = @('get_Values','put_SequenceNumber') }
    @{ Id = 'ToastNotificationView'; Header = $notifications; Generic = '__FIVectorView_1_Windows__CUI__CNotifications__CToastNotification'; Methods = @('GetAt','get_Size') }
    @{ Id = 'StringMap'; Header = $notifications; Generic = '__FIMap_2_HSTRING_HSTRING'; VtableHeader = 'winrt/windows.system.remotesystems.h'; Methods = @('Insert') }
    @{ Id = 'DateTimeReference'; Header = $notifications; Generic = '__FIReference_1_Windows__CFoundation__CDateTime'; Methods = @() }
    @{ Id = 'PropertyValueStatics'; Header = 'winrt/windows.foundation.h'; Namespace = 'Windows.Foundation'; Methods = @('CreateDateTime') }
    @{ Id = 'XmlDocument'; Header = 'winrt/windows.data.xml.dom.h'; Namespace = 'Windows.Data.Xml.Dom'; Methods = @() }
    @{ Id = 'XmlDocumentIO'; Header = 'winrt/windows.data.xml.dom.h'; Namespace = 'Windows.Data.Xml.Dom'; Methods = @('LoadXml') }
    @{ Id = 'NotificationActivationCallback'; Header = 'um/notificationactivationcallback.h'; Methods = @('Activate') }
    @{ Id = 'ClassFactory'; Header = 'um/Unknwn.h'; Methods = @('CreateInstance','LockServer') }
    # Clipboard images: WIC converts PNG to and from bitmaps.
    @{ Id = 'WICImagingFactory'; Header = 'um/wincodec.h'; Methods = @('CreateDecoderFromStream','CreateFormatConverter','CreateEncoder') }
    @{ Id = 'WICBitmapDecoder'; Header = 'um/wincodec.h'; Methods = @('GetFrame') }
    @{ Id = 'WICFormatConverter'; Header = 'um/wincodec.h'; Methods = @('GetSize','CopyPixels','Initialize') }
    @{ Id = 'WICBitmapEncoder'; Header = 'um/wincodec.h'; Methods = @('Initialize','CreateNewFrame','Commit') }
    @{ Id = 'WICBitmapFrameEncode'; Header = 'um/wincodec.h'; Methods = @('Initialize','SetSize','SetPixelFormat','WriteSource','Commit') }
    @{ Id = 'Stream'; Header = 'um/objidlbase.h'; Methods = @('Read','Seek') }
    # Moving files to the Recycle Bin; the sink refuses deletes that cannot be recycled.
    @{ Id = 'FileOperation'; Header = 'um/ShObjIdl_core.h'; Methods = @('Advise','SetOperationFlags','DeleteItem','PerformOperations','GetAnyOperationsAborted') }
    @{ Id = 'FileOperationProgressSink'; Header = 'um/ShObjIdl_core.h'; Methods = @('PreDeleteItem','ResumeTimer') }
    @{ Id = 'ShellItem'; Header = 'um/ShObjIdl_core.h'; Methods = @() }
    # Dragging files out of the window: a shell data object, Helix's IDropSource, and the shell's drag image.
    @{ Id = 'DropSource'; Header = 'um/OleIdl.h'; Methods = @('QueryContinueDrag','GiveFeedback') }
    @{ Id = 'DataObject'; Header = 'um/objidl.h'; Methods = @('GetData') }
    @{ Id = 'DragSourceHelper'; Header = 'um/ShObjIdl_core.h'; Methods = @('InitializeFromWindow') }
)
# Coclass IDs (class DECLSPEC_UUID) used with the interfaces above.
$classes = [ordered]@{ FileOperation = 'um/ShObjIdl_core.h' }
# Class and format IDs (DEFINE_GUID) used with the interfaces above.
$guids = [ordered]@{ ImagingFactory = 'um/wincodec.h|CLSID_WICImagingFactory1'; ContainerFormatPng = 'um/wincodec.h|GUID_ContainerFormatPng'
    PixelFormat32bppBGRA = 'um/wincodec.h|GUID_WICPixelFormat32bppBGRA'; DragDropHelper = 'um/ShlGuid.h|CLSID_DragDropHelper' }
$read = @{}
$output = [Text.StringBuilder]::new()
[void]$output.AppendLine('// Generated from Windows SDK 10.0.19041.0 headers by scripts/generate-webview-abi.ps1.')
[void]$output.AppendLine('// Slots include the inherited IUnknown (and, for WinRT, IInspectable) methods. ABI declarations, not managed wrappers.')
[void]$output.AppendLine('namespace Helix.Interop;')
[void]$output.AppendLine('internal static class WindowsAbi')
[void]$output.AppendLine('{')
foreach ($entry in $windows) {
    foreach ($file in @($entry.Header, $entry.VtableHeader)) {
        if ($file -and !$read.ContainsKey($file)) { $read[$file] = [IO.File]::ReadAllText((Join-Path $sdk $file)) }
    }
    $headers = $read[$entry.Header]
    $interface = 'I' + $entry.Id
    if ($entry.Generic) {
        $vtable = $entry.Generic
        $end = $headers.IndexOf(' ' + $entry.Generic + '_t;')
        $start = if ($end -ge 0) { $headers.LastIndexOf('uuid("', $end) } else { -1 }
        if ($start -lt 0) { throw "Missing IID for $($entry.Generic)" }
        $iid = $headers.Substring($start + 6, 36)
    } else {
        $vtable = if ($entry.Namespace) { '__x_ABI_C' + $entry.Namespace.Replace('.', '_C') + '_C' + $interface } else { $interface }
        $match = [regex]::Match($headers, 'MIDL_INTERFACE\("([^"]+)"\)\s*' + $interface + '\s*:')
        if (!$match.Success) { throw "Missing IID for $interface" }
        $iid = $match.Groups[1].Value
    }
    $source = if ($entry.VtableHeader) { $read[$entry.VtableHeader] } else { $headers }
    $body = [regex]::Match($source, 'typedef struct ' + [regex]::Escape($vtable) + 'Vtbl\s*\{([\s\S]*?)END_INTERFACE')
    if (!$body.Success) { throw "Missing vtable for $vtable" }
    $methods = @([regex]::Matches($body.Groups[1].Value, '\(\s*STDMETHODCALLTYPE\s*\*\s*(\w+)\s*\)') | ForEach-Object { $_.Groups[1].Value })
    [void]$output.AppendLine("    internal static class $($entry.Id)")
    [void]$output.AppendLine('    {')
    [void]$output.AppendLine("        internal static readonly Guid Iid = $(Format-Iid $iid);")
    foreach ($method in $entry.Methods) {
        $slot = [Array]::IndexOf($methods, $method)
        if ($slot -lt 3) { throw "Missing $interface.$method" }
        [void]$output.AppendLine("        internal const int $method = $slot;")
    }
    [void]$output.AppendLine('    }')
}
[void]$output.AppendLine('    internal static class Guids')
[void]$output.AppendLine('    {')
foreach ($entry in $guids.GetEnumerator()) {
    $file, $name = $entry.Value.Split('|')
    if (!$read.ContainsKey($file)) { $read[$file] = [IO.File]::ReadAllText((Join-Path $sdk $file)) }
    $match = [regex]::Match($read[$file], 'DEFINE_GUID\(' + $name + ',\s*0x(\w+),\s*0x(\w+),\s*0x(\w+),((?:\s*0x\w+,?){8})\)')
    if (!$match.Success) { throw "Missing $name" }
    $bytes = @([regex]::Matches($match.Groups[4].Value, '0x(\w+)') | ForEach-Object { $_.Groups[1].Value.PadLeft(2, '0') })
    $text = $match.Groups[1].Value.PadLeft(8, '0') + '-' + $match.Groups[2].Value.PadLeft(4, '0') + '-' + $match.Groups[3].Value.PadLeft(4, '0') + '-' + ($bytes -join '')
    [void]$output.AppendLine("        internal static readonly Guid $($entry.Key) = $(Format-Iid $text);")
}
foreach ($entry in $classes.GetEnumerator()) {
    if (!$read.ContainsKey($entry.Value)) { $read[$entry.Value] = [IO.File]::ReadAllText((Join-Path $sdk $entry.Value)) }
    $match = [regex]::Match($read[$entry.Value], 'class DECLSPEC_UUID\("([^"]+)"\)\s*' + $entry.Key + ';')
    if (!$match.Success) { throw "Missing CLSID_$($entry.Key)" }
    [void]$output.AppendLine("        internal static readonly Guid $($entry.Key) = $(Format-Iid $match.Groups[1].Value);")
}
[void]$output.AppendLine('    }')
[void]$output.AppendLine('}')
Write-Generated (Join-Path $repo 'src/Helix/Interop/WindowsAbi.g.cs') $output.ToString() 'Windows ABI'



