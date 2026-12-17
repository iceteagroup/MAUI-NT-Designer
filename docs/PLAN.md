# MAUI-NT Designer: plan

Visual XAML designer for **MAUI NT**, built from the WPF-NT Designer (iceteagroup/WPF-NT-Designer). Same shape:
one .NET designer server that owns the document and every decision, a surface host process that loads MAUI NT
and renders, a web client (shared/) that draws the surface, and IDE hosts.

## Decisions

| Topic | Decision |
|---|---|
| Reuse | Fork and adapt the WPF-NT Designer (`WpfNT.Designer.*` → `MauiNT.Designer.*`). Framework-agnostic files stay textually close to upstream and are listed in docs/UPSTREAM.md, so fixes can be ported both ways and a shared core extracted later. |
| Target frameworks | The designer builds for **net10.0**, the framework of MAUI NT (the IceTeaGroup.MAUI-NT package). |
| MAUI NT in the designer | No prebuilt package. The surface host loads the MAUI NT assemblies the **user's project references** (its IceTeaGroup.MAUI-NT package). The designer's own build and tests build MAUI NT from source (a sibling MAUI-NT checkout, `MauiNtRoot` / `MAUINT_ROOT`). |
| MAUI-NT changes | Allowed: designer hooks (object-created callback with line info, public load-exception handler, `InternalsVisibleTo`, a designer application entry point, Grid track geometry, …), each listed in MAUI-NT's docs/PATCHES.md. |
| Hosts | Visual Studio and VS Code first, then Rider. |
| Languages | C# code-behind only (MAUI does not support Visual Basic). |
| Designer UI | The designer's own editors, adorners and dialogs may be MAUI NT views (as in the WPF NT designer). |
| Shell and page roots | Full depth: Shell (flyout, tabs, items, routes, title view, search handler), TabbedPage, NavigationPage, FlyoutPage, ContentPage, ContentView, ResourceDictionary, App.xaml, all designable and editable. |

## What is reused, what is rewritten

| WPF-NT Designer | MAUI-NT Designer |
|---|---|
| Protocol, ProtocolTsGen, golden fixtures | Copy; add MAUI messages (device, idiom, platform, app theme, NT theme) |
| Serialization: XamlParser, XamlDocument, XamlNodes, XamlEditor, PathRules | Copy; audit attached properties, property elements, MAUI implicit xmlns |
| Core: Editing (GlyphBuilder, LayoutSnapshot, SnapLineBuilder), Hosting (HostChannel, HostMessages), Rendering (DirtyRegion, PixelBuffer, RenderViewport) | Copy; extend `HostContainerKind` with MAUI layouts |
| ProjectSystem | Copy; MAUI project items (`MauiXaml`, App.xaml) |
| Server shell, Rpc, Streaming, Mcp, Documents, DocumentEditor, TextHistory, TextRebase | Copy |
| shared/ web client and protocol-ts | Copy; rebrand; MAUI colour table; device/theme toolbar |
| hosts (VS, VS Code, Rider) | Copy; rename ids; per-project detection so `.xaml` does not collide with the WPF designer |
| XamlLoader, SurfaceRenderer, UiThread, LayoutCapture, IncrementalReload | Rewrite on MAUI NT (headless platform, `MgRoot`, `MgView.BoundsInRoot()`) |
| Model (PropertyGrid, DataBindings, DesignCommands, XamlModelItem/Service) | Rewrite for BindableObject / BindableProperty |
| Design (GridDesign, Placement, Parenting, ControlDesigners, …) | Rewrite for MAUI layouts |
| Extensibility | Same API shape, MAUI types |
| Toolbox, CodeBehind (C# only), HostCompletions, ResourcePanel host side | Adapt |

## Rendering (surface host)

1. Start a designer-owned MAUI NT application on the headless platform, UI loop on a dedicated thread.
2. One headless window per document, sized to the selected device.
3. Load with MAUI's runtime XAML loader through MAUI-NT's `DesignXamlLoader` (design properties on, errors collected
   instead of thrown): it returns every element's object with its line and column, which the host matches to the
   text model's elements. Event handlers and the designer's own `d:` attributes are blanked first (same length).
4. Frames from `MgRoot.RecordViewport(scale, x, y, w, h)` (zoom and scroll) rasterized into `PixelBuffer`; the frame
   encoder and streamer are unchanged.
5. Layout from `MgView.BoundsInRoot()`; container kinds Grid, AbsoluteLayout, Stack, Flex, content hosts. A Grid's
   column and row edges (and so its children's cells) from `DesignXamlLoader.TryGetGridEdges`, as its last arrange
   placed them. Unqualified `clr-namespace:` names resolve in the project's assembly while the designer loads a page.
6. Full reload first, then incremental reload through `BindableObject.SetValue` and children/content changes.
7. Preview (M5): the toolbar's Preview menu (`preview/options`, `preview/set`, `preview/changed`) picks a device (a
   page fills its screen), the platform and idiom the XAML sees (OnPlatform, OnIdiom, `DeviceInfo`), the app theme and
   the MAUI NT theme family. MAUI NT reads them from its environment when it starts (`MAUINT_DEVICE_PLATFORM`,
   `MAUINT_DEVICE_IDIOM`, `MAUINT_THEME`; the host's own `MAUINT_DESIGNER_DEVICE_SIZE`), so a change restarts the surface
   host, which loads every document again with its view state; the server keeps the settings per user. `--render-out`
   takes the same settings (`--device`, `--platform`, `--idiom`, `--app-theme`, `--nt-theme`): the screenshot matrix
   (Server.Tests' PreviewMatrixTests) renders a page on four devices in the six families, light and dark. The view
   options shadow `IsVisible` (show hidden elements, `d:IsVisible` first) and turn shadows off (effects rendering).
   MAUI NT's modern controls (MauiNt.Modern) are loaded in the host and listed in the toolbox under their `[Category("Modern")]`: the toolbox is read from the project's assemblies (the controls of MAUI's XAML namespace by their
   `[XmlnsDefinition]`, then the project's references and its own controls, by `[ToolboxItem]` and `[ToolboxItemFilter]`), with categories, descriptions (XML
   documentation) and drop sizes from the types, never from a list in the designer.
8. Page roots (M6): ContentPage, NavigationPage, TabbedPage, FlyoutPage and Shell (MAUI 10 has no CarouselPage) are
   laid out at the chrome MAUI NT draws for them (MAUI-NT's designer hooks: `MgTabBar.TabBounds`,
   `MgShellFlyoutList.RowBounds`, `MgNavigationBar.ToolbarItemView`, `MgMenuBarView.TitleBounds`): a Shell's items,
   sections and contents at their flyout rows and tabs, a TabbedPage's pages at their tabs, toolbar and menu bar
   items at their buttons and titles. Selecting one shows it (the `Shown` and `FlyoutOpen` view state, kept across
   reloads; the source is not changed); smart tags and the context menu add, move and convert items, open the flyout
   and open the page behind a ShellContent; the Routes editor edits every route of the Shell and the problems list
   duplicate and invalid routes and contents without a page; the toolbox lists Shell's items in a Shell document;
   tabs drag among their siblings. A standalone page that reloads takes its document over (unsaved edits and undo
   history): the server keeps a document with unsaved edits two minutes after the connection closed. The toolbar gets
   compact (no zoom slider) before commands go to its overflow menu.
9. Hosts and packages (M7): Visual Studio (VSIX), VS Code and Rider offer the designer only for MAUI XAML of a MAUI NT
   project, or of none (hosts/common/MauiNtProjects.cs; hosts/vscode/src/projects.ts; Rider's XamlGate), so WPF NT,
   WinUI and stock MAUI tooling keep their files. Each package bundles the server for net10.0 (with its
   surface host and the web client; eng/publish-server.sh).
   eng/package-hosts.sh builds the packages; the VSIX needs Windows (the VSSDK build tools are .NET Framework
   programs). A kept document closes at once when no reload can take it over (the page could not store itself, or
   opened another file), so panels attached to it are told; an editor dialog is titled by its editor (Routes).
10. Extensibility and MCP (M8): the surface host loads the project's assemblies from a shadow copy (one MAUI in the
   process: the host's assemblies are never taken from the project) and its design assemblies (`Name.Design.dll` next
   to `Name.dll`, or in a package's `design/` folder), reporting a design assembly that fails to load as a problem; the
   server reloads the project when either is rebuilt. Vendor metadata, initializers, smart-tag actions, context menu
   entries, inline and extended property editors, toolbox icons and adorners work as upstream's: the context items
   (Selection, Tool, DesignView) are published, and the adorners of extension providers are rendered by MAUI NT
   (MAUI-NT's designer hook `MgRoot.PaintsBackground`) into the glyph layer. The extensibility API is frozen at 1.0.0
   (PublicAPI.Shipped.txt; docs/EXTENSIBILITY.md); samples/ThirdPartyControl and samples/CustomControls/Design are the
   vendor and project samples. The MCP server adds `maui_set_preview` (first `maui_set_device` and
   `maui_set_theme`, since merged), which drives the M5 preview (device, platform, idiom, app theme, NT theme) and the
   document's design size.

## Milestones

| # | Milestone | Done when |
|---|---|---|
| M0 ✓ | Scaffold: solution, net10+net11, agnostic projects copied and renamed, MAUI NT source reference, shared/ | Protocol, Serialization-text, Core, ProjectSystem tests and `npm test` green on both TFMs; architecture test (no P/Invoke, text assemblies reference no MAUI) |
| M0b ✓ | MAUI-NT builds for net10.0 as well as net11.0 | MAUI-NT's NT projects and Core.UnitTests build and pass on net10.0 |
| M1 ✓ | A ContentPage renders end to end (standalone and VS Code, read-only) | Golden PNG via RenderOnce; Playwright e2e; HelloMauiNt with App.xaml resources |
| M2 ✓ | Selection, layout capture, outline, project loading | Correct hit testing in nested layouts; custom control from a sample project renders |
| M3 ✓ | Editing: move/resize per layout, toolbox drop, delete/copy/paste, undo, text sync, incremental reload | Edit golden tests on a MAUI corpus (gallery XAML round-trips byte for byte) |
| M4 ✓ | Panels: properties and editors, Grid rails, bindings (`x:DataType`), resources, completion, events | Ported panel tests |
| M5 ✓ | MAUI preview: device/idiom/platform bar, AppTheme, NT themes, Modern controls toolbox | Screenshot matrix (device × theme) |
| M6 ✓ | Shell and all page roots, fully editable | Shell items, tabs, flyout, routes editable with golden diffs |
| M7 ✓ | Hosts: Visual Studio, VS Code, then Rider; packaging | Ported host suites; VSIX, VS Code and Rider packages |
| M8 ✓ | Extensibility API frozen, ThirdPartyControl sample, MCP tools (+ set_preview) | Ported ThirdParty and MCP tests |

## Risks

- The object ↔ XAML map needs the MAUI NT hook; without it the designer would need its own object builder.
- MAUI NT's UI loop is private: a designer entry point is needed (several windows, pumped on request).
- MAUI NT on net10.0: MAUI 11 sources may use .NET 11 APIs; each needs a polyfill or `#if`.
- Loading the project's MAUI NT copy: the host must match its TFM and keep exactly one MAUI in the process.
- Pages whose constructors need DI services or `Shell.Current` fail to instantiate; placeholders matter.
- OnPlatform/OnIdiom preview depends on overriding device info per document.
- VS Code: both designers claim `*.xaml`; detect MAUI NT projects (SDK or root xmlns).

## Known limits

- Implicit namespaces: the designer knows MAUI's own implicit prefixes (the global default namespace, `x`, `d` and
  `maui`; `XamlNamespaces.Implicit`), not the prefixes a project or its references add with `[XmlnsPrefix]`. MAUI
  binds those too, so `<controls:Card/>` without an `xmlns:controls` builds; in the designer the element's type is
  unknown (`object`), its attached properties do not resolve, and an edit that needs the namespace declares it again.
  Declare such prefixes in the document. Resolving them would need the project's prefixes in every namespace lookup,
  which the text layers (Serialization, the parser's scope) take from the document alone.
