# Helix Workbench

A Windows editor sample built with Helix, compiled Razor views, and embedded CSS/JavaScript. Run from the repository root:

```powershell
dotnet run --project samples/Workbench
```

Publish and drive the Native AOT app in WebView2:

```powershell
./scripts/publish.ps1
./scripts/test-workbench.ps1
```

To publish beside an open sample session, use `./scripts/publish.ps1 -WorkbenchOutput artifacts/workbench-preview`, then pass that executable to `test-workbench.ps1 -Executable`.

The app demonstrates file selection and closing tabs, editable text with lightweight syntax coloring and line numbers, workspace search, a file picker and command palette, panel toggles, local notes, and terminal commands (`help`, `ls`, `clear`, `dotnet run`). Ctrl+P opens files, Ctrl+Shift+P opens commands, Ctrl+S saves a session snapshot, Ctrl+B toggles Explorer, and Ctrl+J toggles the bottom panel. The palette supports arrow keys, Enter, Escape, and trapped Tab navigation. Tab in the editor inserts four spaces.

Documents are bundled examples. Edits, saved snapshots, and notes live in memory until the app closes. Closing a tab keeps its edits available during the session. The terminal and Run action produce demonstration output; they do not execute commands or compile code. The right sidebar is a local scratchpad. There is no filesystem editor, language server, Git integration, or AI connection.

The File dropdown opens by click, Alt+F, or an arrow key while File is focused. Arrow keys, Home, and End navigate its enabled items; Enter or Space activates them. Escape and clicking outside dismiss it. Ctrl+W closes the active editor. The outer frame uses Helix's exact client-size CSS variables so its right border stays inside the native window at fractional DPI.

## Design reference

Helix Workbench uses its own typography, spacing, graphite colors, mint accents, Northstar example workspace, and notes sidebar. No VS Code HTML, stylesheets, icon font, logo, or Monaco implementation is bundled.

The 27 icons used by the UI are SVGs from Microsoft's [Codicons](https://github.com/microsoft/vscode-codicons), pinned to `@vscode/codicons` 0.0.46-24. Only those drawings are included in the embedded `assets/codicons.svg` sprite. Their source geometry and viewBoxes are preserved, with size and color inherited from the page. `Icons.cs` maps UI names to sprite symbols. The About view and embedded `assets/codicons-NOTICE.txt` provide attribution and the CC BY 4.0 license link; the upstream license is in `third-party/Codicons.LICENSE.txt`.

`Main.cshtml` renders the window chrome and panels; `Program.cs` owns session state and action handlers. `assets/editor.js` uses a Helix hook for the textarea, highlighting, line numbers, scroll synchronization, and cursor position. The surrounding UI uses Helix events and bindings. Debugging is enabled only by the probe at test time.
