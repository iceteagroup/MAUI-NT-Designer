<p align="center">
<a href="https://maui-nt.org/designer"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/banner-dark.svg"><img src="docs/images/banner/banner-light.svg" alt="MAUI-NT Designer: one designer, every IDE, every OS. Visual Studio, VS Code and Rider." width="100%"></picture></a>
</p>

# MAUI-NT Designer

**Website, samples and docs of MAUI-NT: [maui-nt.org](https://maui-nt.org)**

Visual XAML designer for [MAUI-NT](https://github.com/iceteagroup/MAUI-NT), built from the [WPF-NT Designer](https://github.com/iceteagroup/WPF-NT-Designer): one .NET designer
server, a web client (shared/) and hosts for Visual Studio, VS Code and Rider. The server owns the document and
every decision; the client draws the surface.

Status: preview. The designer renders and edits MAUI XAML, standalone and in Visual Studio, VS Code and Rider: the
toolbox, move and resize per layout, delete, copy and paste, undo, the properties and their editors, Grid rails,
bindings, resources and events, snap lines of your own from the rulers, the outline, the MAUI preview (device, platform, idiom, themes), Shell and every page
root, a project's own custom controls (XAML and code) rendered with its App.xaml resources, design extensions and MCP
tools for agents. The plan and milestones (M3 to M8 are done): [docs/PLAN.md](docs/PLAN.md). What came from the WPF-NT Designer and how to keep it in step:
[docs/UPSTREAM.md](docs/UPSTREAM.md).

## Screenshots

The designer in VS Code on Linux, showing the Dashboard page of the MAUI NT Gallery sample.

The design surface:

![Design surface](docs/images/vscode/01-design-surface.png)

The built-in split XAML view, vertical and horizontal:

![Split XAML view, vertical](docs/images/vscode/02-split-xaml-vertical.png)

![Split XAML view, horizontal](docs/images/vscode/03-split-xaml-horizontal.png)

Show XAML Source opens the XAML in an editor beside the designer:

![XAML source beside the designer](docs/images/vscode/04-vscode-side-by-side.png)

## Extending the designer: the IceTeaGroup.MAUI-NT.Designer.Extensibility package

Control vendors give their controls metadata, adorners, context menus, initializers, smart tag actions and property
editors with the NuGet package `IceTeaGroup.MAUI-NT.Designer.Extensibility`, built from
[src/MauiNT.Designer.Extensibility](src/MauiNT.Designer.Extensibility). The designers go in a separate design assembly (`<Name>.Design.dll`) that
applications never ship.

- The package's own page: [src/MauiNT.Designer.Extensibility/README.md](src/MauiNT.Designer.Extensibility/README.md).
- The guide: [docs/EXTENSIBILITY.md](docs/EXTENSIBILITY.md); a complete vendor sample: [samples/ThirdPartyControl](samples/ThirdPartyControl).
- The package goes to nuget.org with the Publish workflow (`.github/workflows/publish.yml`, run by hand or by a pushed `v<version>` tag).

## Build and test

Needs the .NET SDK named in global.json, the runtime of each target framework the projects build for, and Node.js.
Build the web client first: the server copies `shared/web-client/dist` into its `wwwroot` when it builds, and a server
built without it has no web client (rebuild the server after the web client changes):

```bash
cd shared && npm ci && npm run build && cd ..
dotnet build MauiNT.Designer.slnx -c Release
dotnet test  MauiNT.Designer.slnx -c Release
```

MAUI NT is built from source when there is a MAUI-NT checkout in `MauiNtRoot` (or `MAUINT_ROOT`), by default
`../MAUI-NT`: projects that set `UsesMauiNt=true` reference its projects. Without one (or with `MAUINT_SOURCE=package`)
they reference the `IceTeaGroup.MAUI-NT` package from nuget.org at its newest version (`*-*`, not pinned: `eng/MauiNt.props`), as CI does
(docs/CI.md). At design time the surface host loads the MAUI NT the user's project references.

global.json repeats MAUI-NT's `msbuild-sdks` (Arcade): MSBuild resolves those SDKs from the solution's
global.json, so keep the versions in step with MAUI-NT's.

CI and releases (GitHub Actions, MAUI NT from nuget.org, the version in `VERSION`, releases
started by hand or by a pushed `v*` tag): [docs/CI.md](docs/CI.md).

samples/MauiNtApp is a MAUI NT application as the MAUI template makes it (App.xaml merging Resources/Styles),
referencing the `IceTeaGroup.MAUI-NT` package; in source mode it is built like MAUI-NT's own samples against the MAUI-NT checkout
(samples/ has its own Directory.Build.* and nuget.config for that). Build it once (`dotnet build samples/MauiNtApp`) before the tests; then:

```bash
dotnet src/MauiNT.Designer.Server/bin/Release/net10.0/MauiNT.Designer.Server.dll \
  --project samples/MauiNtApp/MauiNtApp.csproj --file samples/MauiNtApp/MainPage.xaml
```

Documents are designed with their project's App.xaml resources (from the manifest, else the App.xaml next to the
nearest project file), loaded into the designer's own application without running the project's App class.

The server and the surface host are two processes: the server starts the host built for its own
framework from `surface-host/` next to it, or from `MAUINT_DESIGNER_SURFACE_HOST`. Only the host loads MAUI NT: the designer ships none, and the
published host loads the MAUI NT of the project being designed (its copy-local files), so a XAML file outside a MAUI NT
project is not designed.

```bash
dotnet src/MauiNT.Designer.Server/bin/Release/net10.0/MauiNT.Designer.Server.dll --file sample:basic   # or a .xaml file
dotnet src/MauiNT.Designer.Server/bin/Release/net10.0/MauiNT.Designer.Server.dll --file View.xaml --render-out view.png
```

End-to-end tests (Playwright, after a Release build):

```bash
cd shared && DESIGNER_SERVER=$PWD/../src/MauiNT.Designer.Server/bin/Release/net10.0/MauiNT.Designer.Server.dll \
  npx playwright test web-client/e2e/rendering.spec.ts web-client/e2e/zoom.spec.ts web-client/e2e/standalone.spec.ts --workers=1
```

One worker: the frame-time test has a 50 ms budget that parallel servers can exceed. The other e2e specs still open WPF XAML and are ported with the milestones that bring their features.

Web client and protocol types (shared/, one npm package):

```bash
cd shared && npm ci && npm run typecheck && npm test && npm run build
eng/shared-manifest.sh   # after any change under shared/
```

Protocol changes: edit src/MauiNT.Designer.Protocol, then

```bash
dotnet run --project tools/MauiNT.Designer.ProtocolTsGen -- shared/protocol-ts/src/protocol.ts
MAUINT_UPDATE_GOLDEN=1 dotnet test tests/MauiNT.Designer.Protocol.Tests   # rewrite fixtures, review the diff
```

The designer uses no P/Invoke or Win32 (enforced by tests/MauiNT.Designer.Architecture.Tests).

## The NT family

| Project | What it is | Website | Source |
|---|---|---|---|
| SystemDrawing-NT | System.Drawing, fully managed: the drawing engine under the other three | [systemdrawing-nt.org](https://systemdrawing-nt.org) | [iceteagroup/System.Drawing.Managed](https://github.com/iceteagroup/System.Drawing.Managed) |
| WinForms-NT | Windows Forms on every platform | [winforms-nt.org](https://winforms-nt.org) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) |
| WPF-NT | WPF on every platform | [wpf-nt.org](https://wpf-nt.org) | [iceteagroup/WPF-NT](https://github.com/iceteagroup/WPF-NT) |
| MAUI-NT | .NET MAUI on every platform, every control drawn | [maui-nt.org](https://maui-nt.org) | [iceteagroup/MAUI-NT](https://github.com/iceteagroup/MAUI-NT) |

Tools for each framework:

| | WinForms-NT | WPF-NT | MAUI-NT |
|---|---|---|---|
| Visual designer | [WinForms-NT-Designer](https://github.com/iceteagroup/WinForms-NT-Designer) | [WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer) | **MAUI-NT-Designer** (this repository) |
| PDF viewer | [WinForms-NT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer) | [WPF-NT.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer) | [MAUI-NT.PdfViewer](https://github.com/iceteagroup/MAUI-NT.PdfViewer) |

Benchmarks of the drawing engine: [SDM-Benchmarks](https://github.com/iceteagroup/SDM-Benchmarks).

## Authors

Created by **Gianluca Pivato** and **Alaa Trigui** ([Ice Tea Group](https://iceteagroup.com)), developed together with
**Claude** (Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE](LICENSE). Third-party code and assets: see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
