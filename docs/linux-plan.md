# Plan: Linux support

Helix runs Razor views in a WebView2 window that it hosts itself on Windows. This plan adds a second host for Linux: a GTK 4 window with a WebKitGTK 6.0 web view, written the same way, in C# with `LibraryImport`. It has no C++, no reflection, no managed GTK binding, and it stays Native AOT-clean. The public API stays the same; what Linux cannot do is reported the way `Backdrop` already reports what Windows refused.

Status: implemented, except the tray icon, and global hotkeys under Wayland (see [Decisions](#decisions)). The usage guide's [Linux](usage.md#linux) section describes the result.

## Goals

- `dotnet publish -c Release -r linux-x64` gives a single Native AOT executable that runs on Ubuntu 24.04 and later with the distribution's GTK 4 and WebKitGTK packages, under both Wayland and X11.
- Views, binding, events, actions, regions, virtual lists, signals, hooks, hot reload, debug mode and `HelixTestSession` work unchanged.
- The window and desktop features in the README work where the Linux desktop has an equivalent, as listed in [Feature mapping](#feature-mapping).
- Windows executables do not grow. `artifacts/size-report.json` is compared before and after each phase.

## Non-goals (for now)

- macOS, ARM64 Linux (it should mostly work, but it isn't tested), Flatpak and Snap packaging, and distributions whose WebKitGTK is older than 2.42 or whose GTK is older than 4.10.
- Shipping the browser engine: apps use the system's WebKitGTK, the way they use the system's WebView2 on Windows.
- Chromium Embedded Framework. It would keep the DevTools Protocol, but it adds roughly 100 MB and a second process model. WebKitGTK is what Tauri, wry and Photino use on Linux.

## How the Windows host is built today

| Piece | Where | Platform |
| --- | --- | --- |
| Razor rendering, binding, actions, reconciler protocol | `RazorView.cs`, `BindingUpdate.cs`, `DesktopWindow.cs`, `Bridge.js` | Neutral, except that `Bridge.js` and `Chrome.js` call `chrome.webview.postMessage` and `addEventListener('message')` directly |
| Seam to the native window | `Native.cs`: `Create`, `Run`, `Post`, `Execute`, `Dispatch`, `Command`, `Destroy` | Small and already neutral in shape |
| Native window | `Interop/WindowsHost*.cs`: Win32 window, WebView2 composition controller, message loop | Windows |
| Window control and desktop features | `DesktopWindow.Desktop.cs`, `.Power.cs`, `.Menu.cs`, `.Notifications.cs` | Call `Win32.*` and `WindowsHost` directly (about 50 places). `WindowMessage` interprets raw `WM_*` messages |
| Static helpers | `Desktop.cs` (`Shell`, `Startup`, `Desktop`, `SingleInstance`, `SystemTheme`), `Clipboard.cs`, `Notifications.cs`, `ConsoleClose.cs` | Windows |
| Page origin | `https://app.helix.local/` served from `WebResourceRequested` | WebView2-specific |
| Automation | `helix-probe` and the window tests use the Chrome DevTools Protocol through `RemoteDebuggingPort`, and some tests use `SendInput` | Windows and Chromium |

So the work is in three layers: a seam that `DesktopWindow` talks to instead of Win32, a GTK implementation behind it, and a Linux path for the automation tools.

## Architecture

### The host seam

- Add `internal abstract class WindowHost`, which holds what `DesktopWindow` needs today. That covers the lifecycle (`Create`, `Run`, `Dispatch`, `Destroy`), the page (`Post`, `Execute`, `Respond`/`Defer`/`Complete` for resources), window control (title, bounds, state, show/hide, topmost, zoom, theme, placement, owner/modal, enable), and desktop features (menus, dialogs, tray, hotkeys, progress, badge, drag-out, find, print). `WindowsHost` derives from it. `GtkHost` is the new one.
- Replace the raw message hook `Func<uint, nuint, nint, nint?> Hook` with semantic callbacks on `WindowHost`: `Closing`, `SecondInstance`, `TrayActivated`/`TrayMenu`/`TrayNotificationClicked`, `HotKeyPressed`, `PowerChanged`, `SessionChanged`, `SessionEnding`, `ThemeChanged`, `TaskbarRecreated`. `WindowsHost` maps `WM_*` messages to them. `DesktopWindow.WindowMessage` becomes platform-neutral.
- Move each direct `Win32.*` call out of `DesktopWindow*.cs` (`IsIconic`, `FlashWindowEx`, `RegisterHotKey`, the badge icon code, `RegisterSuspendResumeNotification` and the rest) into `WindowsHost`.
- `Native.Create` picks the host with `OperatingSystem.IsWindows()` / `OperatingSystem.IsLinux()`. CoreLib is compiled per OS, so ILC folds these checks for the target RID and trims the other host out. This is how Windows sizes stay flat. Check that in the size report rather than assume it.
- Static APIs (`Shell`, `Startup`, `Desktop`, `SingleInstance`, `Clipboard`, `Notifications`, `SystemTheme`) dispatch the same way to `*Native` classes per platform (for example `ClipboardNative` and `ClipboardGtk`).

### The page bridge

- `Bridge.js` and `Chrome.js` get a tiny transport object, `__helixHost`, with `post(message)`, `postFiles(message, files)` and `listen(handler)`, defined by the host's injected prologue. On Windows it wraps `chrome.webview`. On Linux it wraps `window.webkit.messageHandlers.helix.postMessage` and a `CustomEvent` that the host fires through `webkit_web_view_evaluate_javascript`. Edit `Bridge.js`, then run `scripts/embed-bridge.ps1`.
- Messages stay JSON strings both ways, so `DesktopWindow.Receive` and `Post` don't change.

### The GTK host (`src/Helix/Interop/Linux/`)

- **Libraries:** `libgtk-4.so.1`, `libwebkitgtk-6.0.so.4`, `libjavascriptcoregtk-6.0.so.1`, `libgio-2.0.so.0`, `libgobject-2.0.so.0`, `libglib-2.0.so.0`, all loaded at run time by `LibraryImport`. Nothing is linked at build time, so the Windows build machine needs nothing extra.
- **Signatures:** following the rule "take them from headers, never from memory," generate the `LibraryImport` declarations for the functions Helix uses from the GObject Introspection files (`/usr/share/gir-1.0/Gtk-4.0.gir`, `WebKit-6.0.gir`, `Gio-2.0.gir`). This would be a `scripts/generate-gtk-abi.ps1` with `-Check`, writing `GtkAbi.g.cs` the same way `generate-webview-abi.ps1` writes `WebView2Abi.g.cs`. The script takes a list of function names, so only what's used is generated.
- **Signals:** `g_signal_connect_data` with `UnmanagedCallersOnly` function pointers. The instance's `GCHandle` is passed as user data, as `WindowsHost` does with `Handle`. The prototype in `~/gtkcheck` (Ubuntu-26.04) already does this under Native AOT.
- **Message loop and threading:** `Run` calls `gtk_init` and iterates the default `GMainContext` until the last top-level window closes. `Dispatch` from any thread is `g_main_context_invoke` or `g_idle_add`, which replaces `PostMessage(DispatchMessageId)`. `UiContext` doesn't change.
- **Page origin:** WebKitGTK cannot intercept `https://`, so the page is served from a custom scheme, `helix://app/`. It is registered with `webkit_web_context_register_uri_scheme`, and with `webkit_security_manager_register_uri_scheme_as_secure`, `_as_cors_enabled` and `_as_local`, so it is a secure context like the Windows origin. Requests go through the same `Resources`, embedded asset and asset folder chain. Asynchronous answers keep the `WebKitURISchemeRequest` and finish it with `webkit_uri_scheme_request_finish_with_response`.
- **Scripts:** the bridge goes in a `WebKitUserScript` that runs at document start in the top frame only. A `WebKitUserContentManager` script message handler named `helix` carries page-to-host messages.
- **Browser policy, matched to the Windows settings:**
  - Navigation: `decide-policy` allows only the document URL. User-initiated web and mail links go to `OpenExternal`, which uses `g_app_info_launch_default_for_uri`.
  - `create` (new windows) returns null and opens the link externally.
  - `permission-request` denies everything.
  - `context-menu` keeps edit menus on editable targets only, unless dev tools are on.
  - Dev tools: `enable-developer-extras`, opened with F12.
  - Zoom: `webkit_web_view_set_zoom_level`. Pinch and Ctrl+wheel zoom are off.
  - Autofill and password saving don't exist in WebKitGTK.
  - Background: `webkit_web_view_set_background_color`.
- **Custom frame:** `gtk_window_set_decorated(false)`. The page's drag areas (`app-region: drag`) reach the host as `window:drag` messages from `Chrome.js`, sent on pointerdown with the button and position. The host calls `gdk_toplevel_begin_move`, and `gdk_toplevel_begin_resize` for edges within the resize border, so the compositor does the moving, snapping and tiling, which is the only way on Wayland. `window:menu` shows the window menu with `gdk_toplevel_show_window_menu`. Spike first: whether WebKitGTK exposes `app-region` / `-webkit-app-region` through `getComputedStyle`. If it doesn't, `Chrome.js` reads the declarations from the page's style sheets, and as a last resort a `data-window-drag` attribute.
- **System frame:** GTK's own decorations, which are client-side on GNOME and a server-side title bar where the compositor offers one. The native menu bar (`DesktopWindow.Menu`) is a `GtkPopoverMenuBar` built from a `GMenu`, above the web view, with accelerators in a `GtkShortcutController`.
- **HiDPI:** GTK and WebKit scale by themselves. Sizes in `WindowOptions` are already device-independent pixels. The `client` message becomes the web view's allocation in device pixels, for `Chrome.js`.

## Feature mapping

"Degrades" means the call succeeds and the feature is absent or partial, and Helix says so in the API docs and through an in-effect property where one exists. "Throws" means `PlatformNotSupportedException`, used only where silently doing nothing would mislead the app.

| Feature | Linux equivalent | Notes |
| --- | --- | --- |
| Window state, show/hide, minimize/maximize/restore, min size, resizable | `GtkWindow`, `GdkToplevel` state | |
| `Bounds`, `SetBounds`, `Center`, saved placement | Size and maximized state only | Wayland doesn't let clients position windows. Degrades: X11 positions are kept, Wayland restores size and maximized state |
| `Topmost` | X11: `_NET_WM_STATE_ABOVE`. Wayland: none | Degrades on Wayland |
| `Activate` | `gtk_window_present` with an XDG activation token | The compositor may only mark the window urgent |
| `Flash` | Urgency hint (X11), XDG activation request (Wayland) | Degrades |
| Owned and modal windows | `gtk_window_set_transient_for`, `gtk_window_set_modal`, desensitize the owner | |
| `Backdrop` (Mica, Acrylic) | None | `Backdrop` reads `None`, as on Windows 10 |
| Dark mode, accent colour, high contrast, `ThemeChanged` | `org.freedesktop.portal.Settings`: `color-scheme`, `accent-color`, `contrast`, with GTK's `gtk-application-prefer-dark-theme` as fallback | Through GDBus in GIO |
| File dialogs | `GtkFileDialog` (GTK 4.10), which uses the file chooser portal | |
| Message boxes | `GtkAlertDialog` (GTK 4.10) | No icons. `MessageIcon` is ignored |
| Context and popup menus (`ShowMenuAsync`) | `GtkPopoverMenu` at the last pointer position over the web view | |
| Tray icon | StatusNotifierItem plus `com.canonical.dbusmenu` over D-Bus | GNOME shows it only with the AppIndicator extension, which Ubuntu ships. The largest single item: Helix has to export D-Bus objects |
| Global hotkeys | `org.freedesktop.portal.GlobalShortcuts` | GNOME 48+ and KDE. The user confirms the binding. Throws where the portal is missing, as a refused registration does today |
| Taskbar progress and badge | `com.canonical.Unity.LauncherEntry` (`progress`, `count`) | Ubuntu dock, Dash to Dock, KDE. Needs a `.desktop` file for the app ID. Icon badges degrade to nothing |
| Notifications | `org.freedesktop.Notifications`: actions, `inline-reply` where the server supports it | No progress bars, so progress degrades to text. Activation after the app has exited is out of scope at first |
| Drop files from the file manager | `GtkDropTarget` for `GdkFileList` on the web view; paths join the page's next drop message | WebKit gives the page `File` objects without paths, so the host supplies them, as `postMessageWithAdditionalObjects` does on Windows |
| Drag files out (`StartDragAsync`) | `GtkDragSource` with a `GdkFileList` content provider | |
| Clipboard: text, files, image, HTML | `GdkClipboard`: `text/plain`, `text/uri-list` and `x-special/gnome-copied-files`, `image/png`, `text/html` | Asynchronous in GDK. The static API runs it on the UI thread or a private main context |
| Printing, PDF export | `WebKitPrintOperation`; PDF through the "Print to File" printer with `output-uri` | Print preview depends on the system's previewer. May degrade |
| Find in page | `WebKitFindController` (`search`, `count_matches`, `counted-matches`) | |
| Single instance | A Unix domain socket in `$XDG_RUNTIME_DIR/helix-<app id>` that forwards arguments | Same `SecondInstance` event |
| URL protocols | A `.desktop` file in `~/.local/share/applications` with `MimeType=x-scheme-handler/<scheme>`, set as default with `gio mime` | |
| Start at sign-in | `~/.config/autostart/<app id>.desktop` | |
| `Shell.Open`, `ShowInFolder`, `MoveToTrash` | `g_app_info_launch_default_for_uri`, `org.freedesktop.FileManager1.ShowItems`, `g_file_trash` | |
| Power and session events | logind `PrepareForSleep` and the session's `Lock`/`Unlock` signals; `SessionEnding` from logind's shutdown inhibitor | |
| `IdleTime`, `OnBattery`, `PreventSleep` | `org.gnome.Mutter.IdleMonitor` (GNOME) or `ext-idle-notify`; UPower; `org.freedesktop.portal.Inhibit` | Idle time degrades outside GNOME |
| Console close (Ctrl+C) | `PosixSignalRegistration` for SIGINT, SIGTERM and SIGHUP | |
| Window icon | The app ID's `.desktop` file and icon theme; `IconPath` as a fallback on X11 | GTK 4 has no per-window icon on Wayland. Document it |
| Hot reload | Unchanged | Polling file watcher when sources are on `/mnt/c` |

## Phases

Each phase ends with every check in `AGENTS.md` passing on Windows and the Linux checks of that phase passing in WSL.

### Phase 0: the seam, on Windows only

- Introduce `WindowHost` and the semantic callbacks, and move all `Win32.*` calls out of `DesktopWindow*.cs` and the static API classes into the Windows implementation.
- Add the `__helixHost` transport to `Bridge.js` and `Chrome.js`.
- Make the document URL and origin host properties instead of constants shared by C# and the page.
- No behaviour change. Exit: all Windows checks pass, `size-report.json` within noise, and the window tests unchanged.

### Phase 1: building on Linux

- `Helix.csproj`: copy and pack `WebView2Loader.dll` only for `win-*` RIDs, and keep `Microsoft.Web.WebView2` as a build-time reference only.
- `Directory.Build.props`: per-OS `ArtifactsPath` (or `BaseIntermediateOutputPath`), so one checkout builds on Windows and in WSL without the two restores overwriting each other.
- `Helix.Tests` runs on Linux: Windows-only checks are guarded, as `ShellChecks` already is.
- Exit: `dotnet build Helix.sln` and `dotnet run --project tests/Helix.Tests` pass in Ubuntu-26.04.

### Phase 2: a static window

- `GtkHost` with the window, web view, scheme handler, user script, message handler, main loop and browser policy. Run `StaticWindow` and the `Minimal` sample on it.
- The GIR-based signature generator.
- A clear error when WebKitGTK is missing (`DllNotFoundException` for `libwebkitgtk-6.0.so.4`), as `WebView2RuntimeNotFoundException` does on Windows. See [Open questions](#open-questions).
- Exit: `Minimal` publishes with Native AOT on Linux, shows its page under WSLg and in the GNOME RDP session, and its size is recorded in the size report next to Windows.

### Phase 3: interactive windows

- `DesktopWindow` on `GtkHost`: messages both ways, `Execute`, resources (synchronous and deferred), dev tools, zoom, theme, custom frame drag and resize, system frame, window control, owned and modal windows, placement, the menu bar.
- Exit: `HelloWorld`, `Workbench` and the template app run. Hot reload works under `dotnet watch`, and the reconciler's checks pass in the window tests (Phase 5 brings the runner).

### Phase 4: desktop integration

- In the order of the table, cheapest first: shell, clipboard, dialogs and menus, find, print, drop and drag-out, theme portal, single instance, protocols, startup, power and session, notifications, progress and badge, global shortcuts, tray.
- The D-Bus pieces share a small GDBus helper (`g_dbus_connection_call` and signal subscription with `GVariant` built from format strings) instead of a managed D-Bus library.
- Exit: every Showcase section works or shows its documented limitation on Linux. `Features.cs` describes the per-platform behaviour.

### Phase 5: tests and automation

- **`HelixTestSession`:** headless, no change.
- **`helix-probe` on Linux:** WebKitGTK doesn't speak the DevTools Protocol. When `HELIX_DEBUG_PORT` (or `RemoteDebuggingPort`) is set, `GtkHost` listens on a loopback socket and answers the subset the probe uses:
  - `Runtime.evaluate`
  - `Runtime.consoleAPICalled` and `Runtime.exceptionThrown` events, through the bridge's console forwarding
  - `Page.captureScreenshot`, through `webkit_web_view_get_snapshot` for the page and a `GtkSnapshot` render for the whole window
  - `Input.insertText`, `Input.dispatchKeyEvent` and `Input.dispatchMouseEvent`

  The probe keeps one code path and gains a Linux way to find the window (by process, not `EnumWindows`).
- **Real input:** under X11 (Xvfb, or `GDK_BACKEND=x11` under WSLg) the probe injects trusted input with XTest (`libXtst`). Under Wayland it falls back to synthetic DOM events and says so, the way hidden-desktop runs print `SKIP:` today.
- **`Helix.WindowTests`:** share the bridge, reconciler and scripting checks across platforms. Give Linux its own versions of the `NativeInput` checks (XTest), and skip what has no Linux equivalent.
- **Scripts:** Linux versions of `window-tests`, `publish`, `smoke` and `test-template` (bash, or PowerShell 7 that runs on both). `hidden.ps1` becomes `xvfb-run -a` with `WAYLAND_DISPLAY` unset.
- **CI:** an `ubuntu-24.04` job that builds, runs `Helix.Tests`, publishes the samples with AOT, and runs the window tests and smoke under Xvfb. 24.04 is the oldest supported release, so the published binaries' glibc baseline is checked too.
- Exit: the Linux checks are listed in `AGENTS.md` under "Verify every change" and pass in CI.

### Phase 6: docs, templates, release

- `README.md`: a Linux badge, a Linux publish line, and the runtime packages users need (`libwebkitgtk-6.0-4` and `libgtk-4-1` on Debian and Ubuntu).
- `docs/usage.md`: requirements per platform, the `helix://app/` origin, the limitations from the mapping table, and `.desktop` file guidance.
- `templates/helix/AGENTS.md` and the templates: `OutputType` stays `WinExe` (it means `Exe` on Linux). Document `-r linux-x64` and keep the app ID's `.desktop` file next to the project.
- Version bump. The package description no longer says "WebView2 desktop host".

## Development environment

The WSL setup on the development machine:

- **Distro:** Ubuntu-26.04 in WSL2, with .NET SDK 10.0.401 in `/opt/dotnet`, WebKitGTK 2.52 and GTK 4.22 with headers, clang and Xvfb.
- **WSLg:** windows appear on the Windows desktop.
- **Hidden runs:** `env -u WAYLAND_DISPLAY -u DISPLAY GDK_BACKEND=x11 xvfb-run -a <app>`.
- **Full desktop:** headless GNOME 50 over RDP at `localhost:3390`, started with `%USERPROFILE%\gnome-rdp\Start-GnomeDesktop.ps1`. Use it for the tray, notifications, portals, global shortcuts and Wayland-only behaviour.
- **Building:** from the shared checkout, `wsl -d Ubuntu-26.04 -- bash -lc "cd /mnt/c/Projects/Helix && dotnet build Helix.slnx"`. Move to a clone on the Linux filesystem if `/mnt/c` builds are too slow.
- **Older releases:** add an Ubuntu 24.04 distro or container to check the oldest supported GTK and WebKitGTK, and the glibc baseline of published binaries.

## Decisions

1. **Page origin.** Both stay: `https://app.helix.local/` on Windows, `helix://app/` on Linux, with `DesktopWindow.Origin` for code that needs it. Apps use relative URLs.
2. **Missing engine exception.** `BrowserEngineNotFoundException` is the new base class; `WebView2RuntimeNotFoundException` derives from it, and Linux throws the base type when GTK or WebKitGTK is missing.
3. **Platform annotations.** None. `AddHotKey` carried `[UnsupportedOSPlatform("linux")]` until X11 support made it work on Linux there; it throws under Wayland only. Members that degrade (`Topmost`, `Center` and `Flash` under Wayland, `Backdrop`, icon badges, tray icons) are documented instead.
4. **Probe transport.** The CDP subset over a WebSocket, so `helix-probe` keeps one code path. Measured on HelloWorld: with `System.Net` sockets and WebSockets the server cost 414 KB; written over GIO's sockets with its own WebSocket framing and SHA-1, 54 KB. Moving the single-instance socket to GIO as well brought the Linux HelloWorld from 2.86 MB to 2.18 MB. `<HelixAutomation>false</HelixAutomation>` removes the server.
5. **Minimum versions.** From the GIR `version` attributes of every function called: GTK 4.10 (`GtkAlertDialog`), GDK 4.8, WebKitGTK 2.40 (`WebKitNetworkSession`), GLib 2.54.

Not implemented: the tray icon (a StatusNotifierItem and dbusmenu object server) and global hotkeys under Wayland (the GlobalShortcuts portal's session protocol). Both report themselves as unavailable rather than failing silently.

Added afterwards, **X11**: when GDK runs on X11, `X11.cs` uses Xlib on GDK's connection for what GTK 4 dropped. That is window position and size with the window manager's frame (`_NET_FRAME_EXTENTS`, without GTK's `_GTK_FRAME_EXTENTS` shadow), `Center` in the monitor's work area, placement with position, keep-above and attention as `_NET_WM_STATE` requests, the window icon as `_NET_WM_ICON` from `IconPath`, and hotkeys as passive key grabs on the root window, read from GDK's `xevent` signal. Requests made before the window is mapped wait for it, and for half a second after a move or resize the window is brought back if the window manager places or frames it differently. The window tests check all of it on Xvfb, starting openbox for the parts that need a window manager.

## Risks

- **Wayland limits:** positioning, topmost, global hotkeys without the portal, and window icons. Most "missing on Linux" reports will come from these. They need clear docs and in-effect properties, not workarounds.
- **WebKit versus Chromium in the page:** CSS and JS differences reach app views (`app-region`, scrollbar styling, `:has()` performance, form controls). The window tests' reconciler checks have to run on both engines, and the Showcase sample shows the differences.
- **The tray** needs a D-Bus object server and dbusmenu. It's the largest and least certain item, so it's scheduled last.
- **glibc baseline:** binaries published on 26.04 don't run on 24.04. CI publishes on 24.04.
- **Size:** GTK and WebKit add nothing to the executable, but the D-Bus and probe code do. Each feature's size is checked in the Linux size report as it is on Windows.
