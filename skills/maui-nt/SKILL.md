---
name: maui-nt
description: Build, change, run and fix MAUI NT apps (.NET MAUI with every control drawn, on Windows, macOS, Linux, Android, iOS and the browser). Use for projects that reference IceTeaGroup.MAUI-NT, the maui-nt dotnet new templates, XAML pages open in the MAUI NT designer, themes, modern controls, fluent markup and the maui_ designer tools. Rule: do not edit the project's .xaml files with your file editing tools; change them with the maui_ designer MCP tools (maui_apply, or maui_write_source for markup, then maui_save).
---

<!-- Installed by the MAUI NT designer, which replaces this file when it changes. To keep your own edits, copy the folder under another name. -->

# Building MAUI NT apps

MAUI NT is .NET MAUI from the dotnet/maui sources with the native handlers replaced by drawn ones: every control,
dialog and popup is drawn by MAUI NT, with the same look on Windows, macOS, Linux, Android, iOS and in the browser
(WebAssembly). An app is plain MAUI (`MauiProgram.CreateMauiApp()` with `UseMauiApp<App>()`, App.xaml, Shell, pages)
in a project with `<TargetFramework>net10.0</TargetFramework>` that gets MAUI NT from one NuGet package,
`IceTeaGroup.MAUI-NT`. No MAUI workload is needed, and there is no `Main`, `MainActivity` or `AppDelegate` to write:
the package generates the entry point of each target. Docs: https://maui-nt.org.

## Tools

Three MCP servers can be connected. Pick by what you need:

| Server | What it is for |
|---|---|
| `maui-nt-designer` (tools `maui_*`) | See and change the XAML pages and views open in the MAUI NT designer: add, move and delete elements, set properties and bindings, wire events, preview on other devices and themes, render, check, save. |
| `maui-nt-docs` (`https://maui-nt.org/mcp`: `search_docs`, `read_doc`, `list_docs`) | The MAUI NT documentation and the API reference of what MAUI NT adds: themes, modern controls, markup, devices, WebAssembly, Android, iOS, packaging. Search it before guessing a MAUI NT API. |
| `maui-nt` (the runner: `maui-nt mcp`) | Drive a running app: launch it (headless too), read the element tree and properties, click, type, take screenshots, read exceptions. The app template's `.mcp.json` registers it. Install the runner with `dotnet tool install -g IceTeaGroup.MAUI-NT.Runner --prerelease`. |

## New projects and items

Install the templates once: `dotnet new install IceTeaGroup.MAUI-NT.Templates`.

| Short name | Creates |
|---|---|
| `maui-nt` | An app: one project for Windows, macOS and Linux, with optional Android and iOS targets and a browser head |
| `maui-nt-lib` | A class library (pages, views and code shared by apps) |
| `maui-nt-test` | xUnit UI tests on the headless platform (`--app <path to .csproj>` references the app) |
| `maui-nt-page`, `maui-nt-view` | A ContentPage or ContentView (XAML with code-behind) that opens in the designer |
| `maui-nt-markuppage`, `maui-nt-markupview` | A page or view written in fluent markup (C#, no XAML) |
| `maui-nt-resourcedictionary` | A resource dictionary (XAML with code-behind) |
| `maui-nt-theme` | A theme definition (Themes/Theme1.theme.json) that extends a built-in family |
| `maui-nt-pdfpage` | A page with the PDF viewer (adds IceTeaGroup.MAUI-NT.PdfViewer) |

Run item templates inside the project folder with `-n <Name>`; they take the project's root namespace.

App options (`dotnet new maui-nt -n MyApp ...`):

- `--theme Native|Fluent|Material|iOS|Bootstrap|Breeze|Aero2|None` (default `Native`): the `ThemeMode` of App.xaml.
- `--ui xaml|markup` (default `xaml`): MainPage.xaml with code-behind, or a fluent markup MainPage.cs.
- `--mcp debug|always|off` (default `debug`): calls `Application.EnableMcp()` in `CreateMauiApp` (desktop only) in
  Debug builds, always, or never, so the `maui-nt` runner can drive the app.
- `--android`, `--ios`: add `net10.0-android` or `net10.0-ios` to the app's `TargetFrameworks`; the package
  generates the launcher activity or the application delegate. They need the android or ios workload.
- `--browser`: adds a `MyApp.Browser` head project (`Microsoft.NET.Sdk.WebAssembly`) and a solution.
- `--reference package|sdk` (default `package`): a `PackageReference` to IceTeaGroup.MAUI-NT, or the MSBuild project
  SDK `Sdk="IceTeaGroup.MAUI-NT"` with its version in global.json.
- `--nt-version <version>|float` (default `float`: `Version="*-*"`, the newest prerelease).

The app includes `Properties/launchSettings.json` with the profiles "Headless (MCP on)", "Remote (browser)" and
"MCP on". Prefer the templates over writing project files by hand.

## The designer's files

- The designer owns the XAML of the project's pages, views and resource dictionaries. Change a
  .xaml file with the `maui_*` tools, not with your file editing tools, not even a one-line change: the designer checks
  each edit against the live element tree and writes the XAML itself; an edit to the file races the designer's and is
  overwritten on its next save.
- A .xaml file that is not open: open it with `maui_open_document`, then change it. When the tools say no designer is
  running, ask the user to open the file in the MAUI NT designer; do not fall back to editing the file. A new XAML file
  comes from the item templates (`dotnet new`), then opens in the designer.
- Call `maui_get_context` first when the user says "this", "here" or "the selected element". Elements are named by
  `x:Name` or outline id (`e3`); values are XAML attribute text.
- Build a layout with `maui_apply` (many operations, one undo step, `$refs` to added elements), or
  `maui_write_source` when markup is simpler (styles, templates, resources, a whole layout). Use
  `maui_get_data_context` and the `set_binding` operation for bindings, `maui_list_resources` for resources.
- `maui_set_preview` shows the documents on another device, platform, idiom or theme without changing the source.
- After a change, fix what `maui_check` reports (load errors, unknown types, broken bindings, overlaps), look with
  `maui_render`, then `maui_save`. The XAML reaches the disk only with `maui_save`.
- Event handlers: `maui_set_event` writes the attribute and adds the handler stub to the `x:Class` code-behind
  (written to disk at once); write the handler's body there.
- Code-behind, view models, `MauiProgram.cs` and other .cs files are normal source: edit them directly. Markup pages
  are C# and do not open in the designer. Build the project after adding a control so the designer sees it.

## Themes

Set `ThemeMode` on the Application:

```xml
<Application xmlns="http://schemas.microsoft.com/dotnet/2021/maui" x:Class="MyApp.App" ThemeMode="Fluent">
```

Families: `Fluent`, `Material`, `iOS`, `Bootstrap`, `Breeze`, `Aero2`; each follows the system's light or dark
setting, and `.Light` or `.Dark` fixes it (`Material.Dark`). `Native` picks the platform's family (Material on
Android, iOS on Apple systems, Breeze on KDE, Fluent elsewhere), `light` and `dark` are `Native.Light` and
`Native.Dark`, `None` applies no theme. At run time: `Application.Current.ThemeMode = "Material.Dark";`.
`MAUINT_THEME` overrides the theme at startup.

A theme puts `Nt.<Token>` colors and brushes (`Nt.Accent`, `Nt.WindowBackground`, ...), metrics (`Nt.FontSize`,
`Nt.CornerRadius`, ...), implicit styles and keyed styles (`AccentButtonStyle`, `SubtleButtonStyle`,
`TitleTextStyle`, `CaptionTextStyle`, `CardStyle`, ...) first in the application's merged dictionaries, so the
app's own resources win. Use them with `{DynamicResource}` so a theme switch updates them. A custom theme is a
`.theme.json` file that extends a family (the `maui-nt-theme` template, or the theme builder):
`ThemeMode="Themes/Theme1.theme.json"`. The project copies `Themes/**/*.json` next to the app. The format is shared
with WPF NT.

## Modern controls

Every app references them; they are in MAUI's default XAML namespace, no prefix (also
`xmlns:m="http://schemas.iceteagroup.com/maui-nt/modern"`): `ChipLabel`, `ChipGroup`, `Avatar`, `AvatarGroup`,
`SegmentedButton`, `MeterBar`, `RadialGauge`, `Sparkline`, `KpiPanel`, `HeatmapCalendar`, `ChartView`, `EmptyState`,
`ProgressStepper` (Wisej's Stepper: MAUI already has a `Stepper`), `ActivityTimeline`, `KanbanBoard`, `GanttView`,
`SchedulerView`, `OrgChart`, `InfoBar`, `Notifications`
(`Notifications.Show(this, "Saved", severity: InfoBarSeverity.Success)`), `RatingControl`, `ColorPicker`,
`NumericUpDown`, `AutoSuggestBox`, `ActionCard`, `ApprovalTrail`, `DiffViewer`, `DropZone`, `QueryBuilder`,
`MapView`, `CommandPalette`, `ModernOverlay`. They follow the theme's tokens; a `Color` or `SolidColorBrush`
resource keyed by a palette name (`"ChipLabel.Success"`) restyles a control. Look up a control's members with the
docs server.

## Fluent markup

Pages can be C# expressions instead of XAML (namespace `MauiNt.Markup`; the markup template adds the usings,
including `using static MauiNt.Markup.GridSize`):

```csharp
this.Content(
    new VerticalStackLayout()
        .Padding(24)
        .Spacing(16)
        .Children(
            new Label().Text("Hello, MAUI NT").Font(size: 28, bold: true),
            new Button().Text("Click me").OnClicked(_ => Count++)));
```

Every property has a setter method, every collection an adder, every event `.OnClicked(b => ...)`; grids take
`.Columns(Auto, Star)`, `.Rows(...)` and `.Cell(row, column)`, bindings `.Bind(path)`. A page that implements
`IMarkupView` puts its tree in `Build()`, which `dotnet watch` runs again after a code change.

## Build and run

```sh
dotnet build
dotnet run                                         # the desktop window: Windows, macOS, Linux (X11 or Wayland)
MAUINT_PLATFORM=Headless dotnet run                # no window: for tests, CI and agents
dotnet build -f net10.0-android -t:Run             # Android (the android workload, a device or an emulator)
dotnet build -f net10.0-ios -r iossimulator-arm64  # iOS, on a Mac with Xcode and the ios workload
```

- The browser head needs the `wasm-tools` workload (`dotnet workload install wasm-tools`; HarfBuzz is linked into
  the native wasm): `dotnet publish MyApp.Browser -c Release`, then serve `bin/Release/net10.0/publish/wwwroot` with
  any static file server that serves `.wasm` as `application/wasm`. The package generates `Main`, which loads the
  fonts in `wwwroot/fonts` (the browser has no system fonts). Chrome and Edge 137 and later run MAUI's loop in the
  page; other browsers run too, since MAUI's dialogs and pickers are asynchronous.
- `MAUINT_PLATFORM` picks the backend (`Headless`, `X11`, `Wayland`, `Sdl`, `Windows`, `MacOS`, `Remote`); without it
  the native backend of the session is used. The "Remote (browser)" profile serves the app to a web browser on
  http://127.0.0.1:8090/.
- `maui-nt run --platform headless --theme Material.Dark MyApp.dll` runs a build on any backend and theme.

To check a change in the running app, enable MCP (`Application.EnableMcp()` from the template, or `MAUINT_MCP=1`),
then use the `maui-nt` server's `apps_launch`, `tree`, `invoke`, `screenshot` and `exceptions`. Apps also run
scripts of their own: `MyApp --script smoke.mcs --out shots/`.

## Common errors

- A `Main`, `MainActivity` or `AppDelegate` of your own clashes with the generated one: remove it, or set
  `MauiNtGenerateEntryPoint=false` and call `MauiNt.MauiNtHost.Run(MauiProgram.CreateMauiApp, args)` yourself.
  `MauiNtProgram` names another class than `<RootNamespace>.MauiProgram`.
- Native platform code copied from a native MAUI project (`Platforms/` folders with UIKit, Android views or WinUI,
  handler mappers that touch native views) has nothing to work on: every control is drawn. Use MAUI's
  cross-platform API and Essentials (search the docs for "device").
- Text is missing in the browser: the page has no system fonts; it uses the fonts under `wwwroot/fonts`
  (`MauiNtBrowserFont` items add others).
- The designer shows an old control or none: build the project; the designer loads the project's build output.
