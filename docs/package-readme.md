# Helix

A lightweight desktop UI library for .NET 10 on Windows, Linux and macOS. Write the UI as compiled Razor views (`.cshtml`) and plain HTML and CSS, keep the state and logic in C#, and ship a single Native AOT executable of a few MB. It shows the page in a WebView2 window on Windows, a GTK 4 and WebKitGTK window on Linux, or an AppKit and WKWebView window on macOS. A minimal app is about 1 MB on Windows and 1.5 MB on Linux and macOS.

The window hosts are written in C# with `LibraryImport`: no C++, no reflection, no runtime-generated marshalling. HTML attributes call C# handlers directly, so most apps need no JavaScript, and Helix adds no HTML, CSS or theme of its own.

## Packages

* `Helix.UI`: the library
* `Helix.UI.Templates`: `dotnet new helix` (an app with a custom title bar, views and an `AGENTS.md` for coding agents) and `dotnet new helix-minimal` (a static window)
* `Helix.Probe`: the `helix-probe` tool, which drives a running app with keyboard and mouse input and takes screenshots

## Quick start

```powershell
dotnet new install Helix.UI.Templates
dotnet new helix -n MyApp
dotnet run --project MyApp
```

Or add the library to an existing project that uses the Razor SDK (`Microsoft.NET.Sdk.Razor` with `AddRazorSupportForMvc`):

```powershell
dotnet add package Helix.UI
```

A view is a Razor file, and the window connects its names to C#:

```cshtml
@inherits Helix.RazorView
@functions {
    public AppState State { get; init; } = new();
}
<form action="greet">
    <input name="name" value="@State.Name" />
    <button type="submit">Greet</button>
</form>
<p>@State.Greeting</p>
```

```csharp
var window = new DesktopWindow(new WindowOptions { Title = "My app" },
    () => new Views.Main { State = state }.RenderAsync());
window.Bind("name", (string value) => state.Name = value);   // runs as the user types
window.On("greet", _ => state.Greeting = $"Hello, {state.Name}.");   // the page renders again afterwards
window.Run();
```

`dotnet publish MyApp -c Release -r win-x64` (or `linux-x64`, `osx-x64`, `osx-arm64`) produces the Native AOT executable. On Windows, ship `WebView2Loader.dll` beside it; Linux uses the system's GTK 4 and WebKitGTK 6.0, and macOS the system's AppKit and WebKit.

## Features

* Compiled Razor views with layouts, no ASP.NET Core server or Blazor runtime
* Two-way binding, `on:click` and `on:keydown.ctrl.k` style events, async actions with cancellation and "latest wins" modes
* A DOM reconciler that keeps focus, selection and scroll position, partial renders, virtual lists and signals
* A custom title bar drawn by the page with native snap and resize, or a system frame with a native menu bar
* File dialogs, message boxes, menus, tray icons, global hotkeys, notifications, drag and drop, clipboard, printing and PDF export
* Hot reload with `dotnet watch`, a debug mode with dev tools and an error overlay, headless tests with `HelixTestSession`

## Documentation

The [usage guide](https://github.com/mganss/Helix/blob/main/docs/usage.md) covers views, binding, events, rendering, the window, desktop integration, assets, debugging and testing, and the platform differences on [Linux](https://github.com/mganss/Helix/blob/main/docs/usage.md#linux) and [macOS](https://github.com/mganss/Helix/blob/main/docs/usage.md#macos). The source, samples and issue tracker are at [github.com/mganss/Helix](https://github.com/mganss/Helix).

## License

MIT
