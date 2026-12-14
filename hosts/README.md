# hosts

Thin IDE adapters that launch the designer server and show the shared web client.

| Folder | Contents | Milestone |
| --- | --- | --- |
| `vscode/` | VS Code extension, `CustomTextEditorProvider` (see its README); its @vscode/test-electron suite runs under xvfb | M1 (read-only), editing with M3, M7 |
| `visualstudio/` | VSIX (editor factory, WebView2, tool windows), from the WPF-NT Designer: ported, type-checked on Linux, the VSIX built on Windows only, not yet run in Visual Studio | M7 |
| `common/` | Shared C# of the IDE hosts: server launcher, MAUI NT project detection and server choice (`MauiNtProjects`), text sync, host log, snap mirror, tool-window follow; tested in tests/MauiNT.Designer.Server.Tests | M7 |
| `rider/` | ReSharper backend plugin + Kotlin frontend (JCEF), from the WPF-NT Designer (`./gradlew test buildPlugin`) | M7 |

Every host offers the designer only for MAUI XAML (the root element in MAUI's XAML namespace) of a MAUI NT project,
or of no project, so it does not take WPF, WinUI or stock MAUI files from their own designers (the WPF NT designer can
be installed beside it).

## Packages

`eng/package-hosts.sh [folder] [vscode|rider|visualstudio…]` publishes the designer server for net10.0 and net11.0
(`eng/publish-server.sh`: each with its surface host and the web client) and builds the packages with it bundled as
`server/net10.0` and `server/net11.0`; a host starts the server of the project's framework (the newest it targets;
the newest installed runtime without a project). The VSIX needs Windows (see visualstudio/README.md).
