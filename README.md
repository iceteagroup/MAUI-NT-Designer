# MAUI-NT Designer

Visual XAML designer for **MAUI NT** (lucapivato/MAUI-NT), built from the WPF-NT Designer: one .NET designer
server, a web client (shared/) and hosts for Visual Studio, VS Code and Rider. The server owns the document and
every decision; the client draws the surface.

Status: M0 (scaffold), M0b (MAUI-NT for net10.0) and M1 (render read-only, standalone and VS Code) are done. M2 is
done as far as read-only work goes: selection (Alt+click under, the Select submenu, Ctrl+click), panning, the outline,
Grid column, row and cell edges from MAUI NT's layout, and a project's own custom controls (XAML and code) rendering with
its App.xaml resources. Editing comes in M3. The plan and milestones: [docs/PLAN.md](docs/PLAN.md). What came from the WPF-NT
Designer and how to keep it in step: [docs/UPSTREAM.md](docs/UPSTREAM.md).

## Screenshots

The designer in VS Code on Linux, showing the Dashboard page of the MAUI NT Gallery sample.

The design surface:

![Design surface](docs/images/vscode/01-design-surface.png)

The built-in split XAML view, vertical and horizontal:

![Split XAML view, vertical](docs/images/vscode/02-split-xaml-vertical.png)

![Split XAML view, horizontal](docs/images/vscode/03-split-xaml-horizontal.png)

Show XAML Source opens the XAML in an editor beside the designer:

![XAML source beside the designer](docs/images/vscode/04-vscode-side-by-side.png)

## Build and test

Needs the .NET 11 SDK (global.json) and the .NET 10 runtime: everything builds for net10.0 and net11.0.

```bash
dotnet build MauiNT.Designer.slnx -c Release
dotnet test  MauiNT.Designer.slnx -c Release
```

MAUI NT is built from source when there is a MAUI-NT checkout in `MauiNtRoot` (or `MAUINT_ROOT`), by default
`../MAUI-NT`: projects that set `UsesMauiNt=true` reference its projects. Without one (or with `MAUINT_SOURCE=package`)
they reference the `MAUI-NT` package from GitHub Packages at the version pinned in `eng/MauiNt.props`, as CI does
(docs/CI.md). At design time the surface host loads the MAUI NT the user's project references. global.json repeats MAUI-NT's `msbuild-sdks` (Arcade): MSBuild resolves those SDKs from the solution's
global.json, so keep the versions in step with MAUI-NT's.

CI and releases (GitHub Actions, MAUI NT from GitHub Packages, the version in `VERSION`, a release per new
`VERSION` on `main`): [docs/CI.md](docs/CI.md).

samples/MauiNtApp is a MAUI NT application as the MAUI template makes it (App.xaml merging Resources/Styles),
referencing the `MAUI-NT` package; in source mode it is built like MAUI-NT's own samples against the MAUI-NT checkout
(samples/ has its own Directory.Build.* and nuget.config for that). Build it once (`dotnet build samples/MauiNtApp`) before the tests; then:

```bash
dotnet src/MauiNT.Designer.Server/bin/Release/net11.0/MauiNT.Designer.Server.dll \
  --project samples/MauiNtApp/MauiNtApp.csproj --file samples/MauiNtApp/MainPage.xaml
```

Documents are designed with their project's App.xaml resources (from the manifest, else the App.xaml next to the
nearest project file), loaded into the designer's own application without running the project's App class.

The server and the surface host are two processes: the server (net10.0 or net11.0) starts the host built for its own
framework from `surface-host/` next to it, or from `MAUINT_DESIGNER_SURFACE_HOST`. Only the host loads MAUI NT.

```bash
dotnet src/MauiNT.Designer.Server/bin/Release/net11.0/MauiNT.Designer.Server.dll --file sample:basic   # or a .xaml file
dotnet src/MauiNT.Designer.Server/bin/Release/net11.0/MauiNT.Designer.Server.dll --file View.xaml --render-out view.png
```

End-to-end tests (Playwright, after a Release build):

```bash
cd shared && DESIGNER_SERVER=$PWD/../src/MauiNT.Designer.Server/bin/Release/net11.0/MauiNT.Designer.Server.dll \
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
dotnet run --project tools/MauiNT.Designer.ProtocolTsGen -f net11.0 -- shared/protocol-ts/src/protocol.ts
MAUINT_UPDATE_GOLDEN=1 dotnet test tests/MauiNT.Designer.Protocol.Tests   # rewrite fixtures, review the diff
```

The designer uses no P/Invoke or Win32 (enforced by tests/MauiNT.Designer.Architecture.Tests).
