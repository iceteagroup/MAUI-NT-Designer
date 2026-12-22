# MAUI NT Designer for Visual Studio

The Visual Studio host of the designer, for Visual Studio 2026
(`[18.0,19.0)`; Visual Studio 2022 is left out until it is tried). Open a `.xaml` file with **Open With… > MAUI NT Designer**; the **MAUI NT Properties**, **MAUI NT
Outline** and **MAUI NT Toolbox** tool windows open with the first designer (and from View > Other Windows).

## How it works

- `DesignerEditorFactory` registers for `.xaml` with a low priority, so the other editors stay the default and the
  designer is offered in "Open With". Its document data is the file's **text buffer** (`IVsTextLines`), shared with a
  text editor on the same file: the Running Document Table, dirty state, save and undo stay Visual Studio's.
- `DesignerPane` shows the web client in **WebView2**, loaded from the designer server (`--host vs`, like Rider) with `host=vs` and the theme (from the tool window background) in the URL, with the theme's environment
  colours in `colors` (Phase 16j: tool window background and text, `AccentMedium`, the system highlight and the tool
  window border, through `VSColorTheme.GetThemedColor`), so tinted themes colour the designer's chrome. The client
  posts messages with `chrome.webview.postMessage`; theme changes go to `designerHostApi.setTheme(theme, colors)`.
- `ServerManager` starts one server per project (`EnvDTE` finds the project) with the shared `ServerLauncher`
  (`hosts/common`), `--parent-pid` of devenv, so closing Visual Studio stops it. The server is
  `MAUINT_DESIGNER_SERVER`, else the one bundled in the VSIX (`server\net10.0`;
  `MauiNtProjects.BundledServer`, hosts/common). Its log goes to the "MAUI NT Designer" output
  pane: its stderr until it is up, then its warnings and errors from a `log/subscribe` connection of the extension's
  own (`HostLog`, hosts/common; Phase 16r).
- `BufferSync` keeps the text buffer and the server equal: designer edits become one text edit each in the
  buffer's undo history; buffer changes go back as `document/update`; the buffer wins a race. WebView2 keeps the keys,
  so the client sends Ctrl+Z / Ctrl+Y / Ctrl+S as `command` messages, which run the buffer's undo history and the
  RDT save.
- `PanelToolWindows` are panel pages of the client (Phase 9a) attached to the active designer's document.
- `DesignerOptions` are the options (Tools > Options > MAUI NT Designer). Visual Studio's Options page shows them from
  `registration.json`; `UnifiedOptions` fills `DesignerOptions` from it, follows its changes, and copies once the values the
  older Options dialog saved. With the older dialog turned on in Visual Studio, `DesignerOptions` is its page.

## Build

The C# compiles on any OS against the VS SDK reference assemblies (`dotnet build`); the VSIX itself (pkgdef,
`.vsct`, packaging) needs Windows, where `Microsoft.VSSDK.BuildTools` runs:

The server (net10.0), from the repository root in Git Bash (in WSL the folder is `/mnt/c/temp/designer-server`):

```bash
eng/publish-server.sh /c/temp/designer-server
```

Then the VSIX, in PowerShell:

```powershell
$env:MAUINT_SERVER_PUBLISH = "C:\temp\designer-server"
msbuild hosts/visualstudio/MauiNT.Designer.VisualStudio/MauiNT.Designer.VisualStudio.csproj -restore -p:Configuration=Release -p:DeployExtension=false
```

`eng/package-hosts.sh <folder> visualstudio` (Git Bash, with `MSBUILD` naming msbuild.exe when it is not on the PATH)
does the same and copies the VSIX to the folder; on Linux and macOS it compiles the C# and reports the VSIX as skipped:
the VSSDK's VSCT and CreatePkgDef are .NET Framework programs. The WPF-NT Designer builds its VSIX the same way, on a
`windows-2025` CI runner.

Open in MAUI NT Designer (Solution Explorer, M7) is offered only for MAUI XAML of a MAUI NT project (or of none;
`XamlFiles.IsDesignable`), so WPF and stock MAUI views keep their designers.

### Templates

The VSIX bundles the template pack IceTeaGroup.MAUI-NT.Templates (`ProjectTemplates\`) with `Templates.pkgdef`, which registers that folder
with Visual Studio's template engine: File > New > Project lists the MAUI NT app, class library and UI tests; Add > New Item lists content page and view (XAML or markup), resource dictionary, theme and PDF viewer page, without `dotnet new install`.
The templates are those of `dotnet new` (MAUI-NT's `templates/README.md`), with the app's options (theme, MCP, UI,
Android, iOS, browser) in the New Project dialog. Before building the VSIX, get the pack:

```bash
python hosts/visualstudio/fetch-templates.py                         # the newest on nuget.org
python hosts/visualstudio/fetch-templates.py --pack-from ../MAUI-NT     # or packed from a MAUI-NT checkout
```

It goes to `hosts/visualstudio/templates` (`MAUINT_TEMPLATES` names another folder). Without a pack the build warns and the VSIX
has no templates; `RequireTemplatePack=true` (CI) makes that an error.

## Testing (Windows)

Open a `.xaml` file with **Tools > Open in MAUI NT Designer** (or **Open in MAUI NT Designer** on the file in Solution
Explorer, or **Open With… > MAUI NT Designer**). From the Command Window or automation:
`Tools.OpeninMAUINTDesigner C:\path\View.xaml`. The designer's XAML button opens Visual Studio's text editor on the same
buffer, beside the designer.

The designer works in Visual Studio. To check it after a change, without clicking by hand, use these steps. They come
from the WPF-NT Designer, whose extension this one was ported from, and ran there in Visual Studio Professional 2026 (18.0) on Windows 11 x64:

1. Build the VSIX (above, `Debug`) and install it into the experimental instance:
   `VSIXInstaller.exe /q /rootSuffix:Exp MauiNT.Designer.VisualStudio.vsix`, then `devenv /rootsuffix Exp /updateconfiguration`.
2. Start `devenv /rootsuffix Exp` with `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333`, so the
   designer's WebView2 pages can be driven with Playwright over CDP.
3. Through DTE (the Running Object Table entry `!VisualStudio.DTE.18.0:<pid>`): run `Tools.OpeninMAUINTDesigner` on a
   copy of `samples/MauiNtApp/MainPage.xaml`.
4. Check: the server starts with `--host vs --parent-pid <devenv>`; the designer and the MAUI NT Toolbox, Outline and
   Properties tool windows load; a designer edit makes the document dirty in Visual Studio and leaves the file alone;
   Ctrl+S in the designer saves through Visual Studio; Ctrl+Z undoes it in the buffer; the XAML button opens the text
   editor beside the designer; an edit in the text editor reaches the designer; closing Visual Studio stops the server
   and its surface host.

Visual Studio 2022 (17.x) is not a target: to add it, try these steps in 2022 and widen the manifest's range to
`[17.0,19.0)`.
