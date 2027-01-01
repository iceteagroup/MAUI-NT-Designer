# How the MAUI-NT Designer works, and how it is extended

A brief for the documentation writer. It explains the designer's architecture end to end and its extensibility
model, and notes where the WinForms-NT and WPF-NT designers differ. Every statement points at the source that backs
it (paths are relative to this repository unless they name another one). The vendor-facing reference stays
[EXTENSIBILITY.md](EXTENSIBILITY.md); this document is the "how it works" companion and should not duplicate its API
table.

Checked against `main` at `2d33ca1` (December 2026). Extensibility API 1.1 (frozen 1.x surface). The change notifications
in section 9.3 are part of 1.1 and on `main` since `2d33ca1`. Protocol version 1
(`src/MauiNT.Designer.Protocol/ProtocolInfo.cs`).

**Lineage.** The MAUI-NT Designer started as a copy of the WPF-NT Designer, renamed, and keeps its
framework-agnostic projects textually close to it so fixes can be ported both ways (`docs/UPSTREAM.md`, which lists
every project and how it differs). Most of the architecture is therefore the WPF designer's. This document describes
it as it is here and calls out what is MAUI-only.

---

## 1. The idea in one paragraph

The real MAUI-NT views are loaded from the XAML and laid out in a headless MAUI-NT application, in a separate
**surface host** process. It records each document's scene and plays it into managed pixels (System.Drawing.Managed),
then sends only the tiles that changed. The **designer server** owns the document text and every decision but never
loads MAUI (`Editing/Preview.cs`: "The server does not load MAUI"). It forwards frames over a WebSocket to a **web
client** that draws them on a canvas; selection, handles, snap lines, Grid rails, the property grid, the toolbox and
the outline are drawn in TypeScript on top. Each IDE (Visual Studio, VS Code, Rider) embeds the page and keeps the
file's text. Edits are minimal text edits on the original XAML.

```
 IDE host                       Designer server (.NET, no MAUI)          MauiNT.Designer.SurfaceHost (.NET)
 ┌──────────────────────┐       ┌───────────────────────────────┐        ┌──────────────────────────────────┐
 │ text buffer, undo,   │bridge │ DesignerSession (JSON-RPC)     │ named  │ MAUI-NT app on the headless       │
 │ save                 │◄─────►│ DocumentEditor, TextHistory,  │ pipe   │ platform, UI loop (MauiUi)        │
 │ ┌──────────────────┐ │       │ TextRebase (owns the text)    │◄──────►│ project code (shadow copy),       │
 │ │ web client       │ │ WS    │ GlyphBuilder, SnapLineBuilder │ Host-  │ App.xaml resources                │
 │ │ canvas + overlay │◄┼───────┤ FrameStreamer, Preview, MCP   │ Channel│ MauiXamlLoader → live views       │
 │ └──────────────────┘ │       └───────────────────────────────┘        │ LayoutCapture, SurfaceRenderer    │
 └──────────────────────┘                                                │ DirtyRegion → FrameEncoder (LZ4)  │
                                                                         │ Model + Design + design assemblies│
                                                                         │ AdornerLayer, EditorSurface       │
                                                                         └──────────────────────────────────┘
```

## 2. Repository map

| Path | What it is |
|---|---|
| `src/MauiNT.Designer.Server` | The server: `Rpc/`, `Editing/` (text, undo, rebase, toolbox, completion, preview, Shell checks, page files), `Streaming/` (flow control), `SurfaceHost/` (the server's handle on the host process: `SurfaceHostProcess.cs`, `SurfaceHostManager.cs`), `Mcp/`. |
| `src/MauiNT.Designer.SurfaceHost` | The host process (MAUI-only project): `MauiUi.cs`, `MauiXamlLoader.cs`, `SurfaceRenderer.cs`, `LayoutCapture.cs`, `HostDesign*.cs`, `AdornerLayer.cs`, `EditorSurface.cs`, `PageRoots.cs`, `PageParts.cs`, `AppResources.cs`, `MarkupPolicy.cs`, `ProjectAssemblies.cs`. |
| `src/MauiNT.Designer.Core` | Shared by server and host: `Hosting/HostChannel.cs`, `HostMessages.cs`; `Rendering/DirtyRegion.cs`, `PixelBuffer.cs`; `Streaming/FrameProducer.cs`, `FrameEncoder.cs`; `Editing/` (glyphs, layout snapshot, snap lines). No MAUI reference (checked by `tests/MauiNT.Designer.Architecture.Tests`). |
| `src/MauiNT.Designer.Serialization` | The lossless XAML text model only (the WPF loader is not here; loading is in the surface host). |
| `src/MauiNT.Designer.Model` | `XamlModelService`, `XamlModelItem` over MAUI types, `FeatureHost.cs` (provider lookup and fault isolation), `DesignAssemblyLocator.cs`. |
| `src/MauiNT.Designer.Design` | Built-in designers on the public API, including `PageDesigners.cs` (Shell, TabbedPage, FlyoutPage, toolbar and menu bar items: MAUI-only). |
| `src/MauiNT.Designer.Extensibility` | The public API, `IceTeaGroup.MAUI-NT.Designer.Extensibility`. |
| `shared/`, `hosts/` | The TypeScript client and the IDE hosts (`hosts/common/MauiNtProjects.cs` decides which XAML files are designable). |

## 3. Process model

- **Server.** One per project, started by the IDE host; binds to 127.0.0.1 and requires a token. It holds the text,
  the history and the decisions, and does not load MAUI.
- **Surface host.** `MauiNT.Designer.SurfaceHost`, started with `dotnet exec` (`docs/UPSTREAM.md`). Requests and
  responses go over a **named pipe** from the server (`Server/SurfaceHost/SurfaceHostProcess.cs`,
  `NamedPipeServerStream`), or stdin and stdout without one, as length-prefixed JSON with an optional binary frame
  (`Core/Hosting/HostChannel.cs`). Logs go to stderr. The host exits when the channel closes.
- **MAUI in the host.** `MauiUi.cs` runs an `NtMauiApplication` on the headless platform with its UI loop on its own
  thread. Every document is a window of it. The project's `App.xaml` is loaded into the designer's own
  `Application.Current` without running the project's App class, so `{StaticResource}` and implicit styles resolve
  (`AppResources.cs`).
- **Project code** is shadow-copied so the IDE can rebuild while the designer shows it. There is one MAUI in the
  process: the project's MAUI-NT, since the published host ships none (`ProjectFramework.cs`, `ProjectAssemblies.cs`).
  The host restarts when the project's output or its `<Name>.Design.dll` is rebuilt (`docs/EXTENSIBILITY.md`).
- **Robustness.** A host that does not answer in time is killed and a new one started; documents follow across
  restarts (`SurfaceHostManager.cs`).
- **Contrast:** WPF-NT runs the same split but its host is the server executable with `--surface-host` over
  stdin/stdout; WinForms-NT is one process.

## 4. Loading a document

1. **Text model**: the lossless `XamlDocument` (exact text, encoding, node spans), shared with the WPF designer.
   Elements are identified by their index in the document on both sides.
2. **Live views** (`MauiXamlLoader.cs`): the parsed text plus the objects MAUI created for its elements.
   `MarkupPolicy.cs` refuses markup that would reach the machine (processes, files, reflection, network).
3. **Images**: `Source="logo.png"` is found among the project's images, `Resources/Images` first; MAUI-NT also tries
   the `.svg` (`ProjectImageFiles.cs`).
4. **Page roots** (`PageRoots.cs`, `PageParts.cs`): a Shell, FlyoutPage, TabbedPage or NavigationPage needs things the
   designer makes up (pages behind a `ShellContent.ContentTemplate`). Shell items, toolbar items and tabs are drawn as
   chrome, and `PageParts` makes them selectable.
5. **Preview** (`Server/Editing/Preview.cs`, MAUI-only): device, platform, idiom and theme. MAUI-NT reads them from
   the host's environment (`MAUINT_DEVICE_PLATFORM`, `MAUINT_DEVICE_IDIOM`, `MAUINT_THEME`,
   `MAUINT_DESIGNER_DEVICE_SIZE`), so changing one restarts the host with new values.
6. **Layout capture** (`LayoutCapture.cs`): the host measures every element in design units; the server computes
   glyphs, hit tests, snap lines and placements from that snapshot. The host only measures.
7. **View state** that is never written: a ScrollView's offset, the Shell tab shown, a flyout open, an open context
   flyout (`HostDesign.ViewState.cs`, `HostDesign.Menus.cs`). Elements whose source sets `IsVisible="False"` are shown
   by default (the designer shadows the property).

## 5. Rendering and streaming

- **Renderer** (`SurfaceHost/SurfaceRenderer.cs`): the scene is recorded at the viewport's scale (zoom × device pixel
  ratio), moved by the scroll position, and played into SDM pixels. The window is laid out at 100% in design units, so
  zooming never moves a control.
- **Dirty tiles** (`Core/Rendering/DirtyRegion.cs`): two renders compared in **64-pixel tiles**, merged into runs and
  rectangles.
- **Encoding** in the host (`Core/Streaming/FrameEncoder.cs`, `FrameProducer.cs`): BGRA8 premultiplied payloads, LZ4
  when it saves at least 10%. Only encoded frames cross the pipe.
- **Flow control** (`Server/Streaming/FrameStreamer.cs`): at most **2 frames** unacknowledged; while the client is
  behind, the next frame is produced from the latest state.
- **Glyph layer** (`SurfaceHost/AdornerLayer.cs`): extension adorners of the primary selection are placed on a
  transparent absolute layout as large as the document, in a headless window of their own, and rendered with the
  document's viewport. The frame carries the glyph-layer flag and the client draws it above the surface.
- **Client decoding**: small partial frames on the main thread, full and large ones in a Web Worker (shared with the
  WPF designer).

## 6. The web client

The same TypeScript client as the WPF designer (`shared/web-client/src`), renamed and with MAUI additions
(`docs/UPSTREAM.md`): a compact toolbar, Open Page, the preview controls, rejoining after a reload. Layers: the frame
canvas, the server-rendered glyph layer, and the overlay with selection, handles, snap lines, drop indicators and Grid
rails. The color picker, the font editor and the Thickness drop-down (Margin, Padding) are drawn by the page and are
shared with the other NT designers.

## 7. Interaction: selection, drag, resize, drop

- **Selection** and hit tests are on the server, from the layout snapshot.
- **The user's snap lines**: placed and removed on the rulers, dragged there or on the surface (`usersnaplines.ts`;
  `snapLines/list`, `snapLines/set`, `snapLines/move`) and kept on the root as `d:SnapLines="V120;H48"` (`DocumentSnapLines`), which the
  built application ignores. Every drag package has them. A moved line takes the elements on it along, or resizes
  those whose opposite edge is on another line (`Core/Editing/SnapLineMove.cs`); each change is one undo step.
- **A move**: `drag/begin` returns the drag package (snap lines with WinForms `SnapLine` semantics). The client copies
  the moved views' pictures from the current frame, and the host makes them **transparent** (`Opacity = 0`, not
  `IsVisible`, so layout does not change; `HostDesign.ViewOptions.cs`, `HideForDrag`). The drag and snapping run in
  the client with no round trips. `drag/commit` restores and runs the move as **one edit**.
- **Placement is per layout**, through `PlacementAdapter`s (`Design/Placement.cs`): an `AbsoluteLayout` writes
  `LayoutBounds` (keeping AutoSize and proportional flags), a `Grid` its row and column, stacks and `FlexLayout` the
  order. Sizes are written as `WidthRequest` / `HeightRequest`, alignment as `HorizontalOptions` / `VerticalOptions`
  (alignment pins, `Design/AlignmentPins.cs`). `ParentAdapter`s (`Design/Parenting.cs`) decide what takes children.
- **Where the web view gives the page no drags back** (Avalonia's on Linux: its window takes the drop), the host adds
  `drags=pointer` to the page's address (or `drags: 'pointer'` to its configuration), and the pointer does the
  outline's drags (`pointerdrag.ts`).

## 8. Editing, source and undo

- **Edits run in the host and come back as text** (`HostOperation.Edit` through Model and Design). Model changes are
  minimal text edits that follow the file's conventions.
- **The server owns the text and undo** (`Editing/DocumentEditor.cs`, `TextHistory.cs`), and **rebases** IDE edits
  made against an older text through the designer's steps (`Editing/TextRebase.cs`).
- **The IDE keeps the buffer** (VS Code's `TextDocument`, Visual Studio and Rider through `hosts/common`), so its
  undo, dirty state, save and git see every change.
- **Reloading the live views: always a full reload.** `SurfaceHostMain.cs` handles `HostOperation.Reload` by
  replacing the window's page with a new tree and answers `InPlace = false` (comment: "incremental reload comes in
  M3"). The WPF designer's `IncrementalReload` has no counterpart here. Note for the writer: `docs/PLAN.md` marks M3,
  including incremental reload, as done, which the code does not match. Describe the code's behaviour, or check with
  the team first.

### 8.1 Visual inheritance

A document's root can be a class with XAML of its own (`<local:BaseView x:Class="App.DerivedView">`); MAUI NT does the
same at run time (its `docs/VISUAL-INHERITANCE.md`). The designer lists, marks, selects and edits the named elements of the
base class like the document's own:

- **Only differences are written.** An edit of an inherited element adds an element with its `x:Name` and the changed
  properties; resetting the last one takes the element out again. A move in a stack or flow panel writes
  `x:ChildIndex`.
- **Loading.** MAUI NT's own loader changes the inherited elements (`SurfaceHost/MauiXamlLoader.Inheritance.cs` finds them), so the
  project needs a MAUI NT version with visual inheritance; with an older one nothing is listed as inherited.
- **Indexes.** Elements that the document does not mention have the indexes after its last one, on both sides. The server's
  document has them without text (`XamlDocument.WithInherited`, `XamlElement.IsUnwritten`); the host works on the text
  extended with an empty element for each (`InheritedElements.Extend`) and takes the untouched ones out of the result
  (`InheritedElements.Reduce`).
- **Refused.** Deleting, cutting, copying, renaming, moving to another parent or changing the type of an inherited
  element, and any change of one that its class keeps private.
- **Limits.** Elements without a name are shown but cannot be selected. The rows and columns of an inherited Grid, the
  alignment pins, order and group commands work only in the base class. Only visual
  elements are listed, not menu, toolbar or Shell items. The base class is the built one: build the project to see
  changes of it.

## 9. Extensibility model

The vendor guide is [EXTENSIBILITY.md](EXTENSIBILITY.md). It is the WPF-NT designer's API on MAUI types: `View`
where WPF has `FrameworkElement`, `VisualElement` for `UIElement`, `Microsoft.Maui.Graphics.Point`, `Size` and `Rect`,
`Microsoft.Maui.Thickness`, and `ModelService.MauiQualifier` for `WpfQualifier`. It follows Visual Studio's **XAML
designer** model, not the WinForms designer model.

### 9.1 Design assemblies and registration

`<Name>.Design.dll` next to `<Name>.dll` or in the package's `design/` folder (`Model/DesignAssemblyLocator.cs`),
loaded in the surface host from a shadow copy. A design assembly registers with
`[assembly: ProvideMetadata(typeof(...))]` and attribute tables (`[Feature]`, `[PropertyValueEditor]`,
`[CategoryEditor]`). Lookup walks the type hierarchy; at the same type, project design assemblies win over the
built-ins (`Design/Metadata.cs` registers the built-ins the same way). The toolbox icon may come from the design
assembly (`Namespace.Type.Icon.svg`), which is MAUI-first (`docs/UPSTREAM.md`: "worth porting").

### 9.2 Feature providers

| Provider | What it does |
|---|---|
| `PlacementAdapter` | How a layout positions children (AbsoluteLayout bounds, Grid cell) |
| `ParentAdapter` | Which elements take children, and in which order |
| `AdornerProvider` + `AdornerPanel`, `AdornerPlacement` | MAUI-NT views drawn above the selected element on the glyph layer |
| `ContextMenuProvider` + `MenuAction` | Context-menu entries for the selection, one editing scope per action |
| `ActionProvider` + `DesignerAction*` | Smart-tag panel entries (built-ins for every view, stacks, FlexLayout, Grid) |
| `DefaultInitializer` | Values on drop (MAUI defaults; MAUI-NT modern controls' toolbox defaults) |
| `SelectionBehavior` | Live-view changes that follow the selection (a ScrollView scrolling it into view, a Shell showing the selected tab) |
| `SnapLineProvider` (1.1) | Extra snap lines, or a baseline that replaces the measured one |

All of them run in the surface host (`HostDesign.Actions.cs`, `HostDesign.Context.cs`, `HostDesign.Selection.cs`).

### 9.3 The model and the context

- `ModelItem`, `ModelProperty`, `ModelItemCollection`, `ModelFactory`, `ModelService` read and change the **XAML**.
  `ModelProperty.SetValue` writes a new `ModelItem` as a property element and refuses a value that has no text form.
  A `ModelEditingScope` is one undo step, reverted if disposed without `Complete()`.
- `EditingContext.Services` (`GetService<T>`, `Publish<T>`) and `Items` (`Selection`, `Tool`, `DesignView`,
  `Subscribe<T>`). The host publishes the server's selection, the tool and the view, and carries them over a reload
  (`HostDesign.Context.cs`). The context belongs to one load: since every edit is a full reload here (section 8),
  providers get a new context after **every** edit.
- **Change notifications (1.1).** `ModelService.ModelChanged` (`ModelChangedEventArgs`: the items
  added and removed and the properties changed) and `ModelItem.PropertyChanged` fire once per outermost editing scope,
  the user's own edits included. `ServiceManager.Subscribe<T>` / `Unsubscribe<T>` call back when a service is
  published (at once if it already is), and `ServiceManager.CallbackFailed` reports a subscriber that throws. The
  document is loaded again after each change, so a provider subscribes from the context it is given. On `main` none
  of these exist.

### 9.4 Property editors

`PropertyValueEditor`, `ExtendedPropertyValueEditor` (opens inline below its row and can pop out into a dialog),
`DialogPropertyValueEditor` (a dialog of its `DialogSize`), `CategoryEditor`, `ItemTypeCatalog`. Editors are ordinary
MAUI-NT views in a headless window of their own (`SurfaceHost/EditorSurface.cs`, `HostDesign.Editors.cs`), streamed,
with the client's pointer and keyboard injected. `EditorTheming.cs` themes the designer's own editors; a third-party
editor stays on the light surface it was written for, whatever the IDE's theme. After a document reloads, an open
editor is rebuilt on the new model (`SurfaceHostMain.cs`, `RebuildEditors`).

### 9.5 Fault isolation and versioning

`Model/FeatureHost.cs`: a provider that throws has its changes reverted, the next less specific provider is used, and
a `designer-extension` warning is reported with the stack trace. After **3 failures** it is disabled for the session.
A design assembly that cannot load, or whose metadata provider throws, is reported on every document; documents still
open. The API is **frozen at 1.x** (M8): `PublicAPI.Shipped.txt`, public API analyzers, assembly version `1.0.0.0`;
1.1 added snap lines, and the change notifications of 9.3. There is no vendor analyzer like WinForms-NT's WFDA rules.

## 10. Porting existing designer code

There is no stock MAUI designer extensibility API to port from (Visual Studio's MAUI tooling is XAML Hot Reload and
Live Preview, not a design surface with vendor extensions). Two realistic sources:

- **A WPF-NT design assembly**: the concepts and names are the same, so a port is a change of types (`View`,
  `VisualElement`, MAUI graphics types, `MauiQualifier`). `samples/ThirdPartyControl` (a `GraphicsView` gauge) and
  `samples/CustomControls/Design` (an `AbsoluteLayout` panel) are ports of the WPF samples.
- **A Visual Studio WPF designer extension**: the same mapping as for the WPF-NT designer (see the WPF-NT-Designer
  repo's `docs/DESIGNER-ARCHITECTURE.md`, section 10), then to MAUI types. Tasks and custom tools are not available;
  model-changed events exist from 1.1.

## 11. Agents (MCP)

`src/MauiNT.Designer.Server/Mcp/` serves MCP tools that read and edit the open designers, including the MAUI-only
`maui_set_preview` for device, platform, idiom and theme (`DesignerBridge.Preview.cs`).

## 12. The three stacks compared

| Aspect | WinForms-NT | WPF-NT | MAUI-NT (this) |
|---|---|---|---|
| Source | `InitializeComponent` (C#, VB) + `.resx` | XAML | XAML (C# code-behind only) |
| Processes | One server, project in a collectible ALC | Server + `--surface-host` over stdin/stdout | Server (no MAUI) + `MauiNT.Designer.SurfaceHost` over a named pipe |
| Rendering | Headless WinForms-NT reports dirty rectangles | `RenderTargetBitmap`, 64 px tile diff | Scene recorded and played into SDM pixels, 64 px tile diff |
| Pixels | RGBA straight | BGRA premultiplied | BGRA premultiplied |
| Hide while dragging | Empty `Control.Region` | `Opacity = 0` | `Opacity = 0` |
| After an edit | Full reload from text | In place when possible | Full reload every time |
| Extensibility | WinForms designer model (declarative `ControlDesigner`, input adorners, drop slots, `PropertyEditor`) | XAML designer model | Same as WPF, on MAUI types |
| Design-time services | `System.ComponentModel.Design` interfaces, change events, menu commands, event binding | `EditingContext`; `ModelChanged`, `PropertyChanged` and service subscriptions in 1.1 | Same as WPF |
| API versioning | Levels 1 to 3 | Frozen 1.x | Frozen 1.x |
| Vendor analyzer | WFDA001 to 006 | None | None |
| Stack-specific | Component tray, inheritance, localizable forms, VB | Template scope, resources panel, `d:` values, rotate/skew | Preview (device, platform, idiom, theme), Shell and page roots, App.xaml resources, Shell route checks |

## 13. Suggested outline for the published documentation

1. Overview, and the relationship to the WPF-NT designer.
2. Architecture: server, surface host, pipe, frames, client (sections 3 to 6).
3. Pages: Shell, tabbed, flyout and navigation roots; the preview (4).
4. A gesture end to end: a drag (7) and a property edit (8).
5. Writing a design assembly (9.1), feature providers (9.2), the model (9.3).
6. Property editors (9.4).
7. Robustness and versioning (9.5).
8. Porting from a WPF-NT or Visual Studio WPF design assembly (10).
9. Agents and MCP (11).
10. Differences in the WinForms-NT and WPF-NT designers (12), linking to their own `docs/DESIGNER-ARCHITECTURE.md`.
