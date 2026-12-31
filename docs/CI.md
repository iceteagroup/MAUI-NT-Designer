# CI and releases

Two GitHub Actions workflows build the designer: `.github/workflows/ci.yml` and `.github/workflows/release.yml`,
which releases a version once (below). Neither runs on a push to a branch or on a pull request: start them by hand
(Actions > Run workflow); `release.yml` also runs on a pushed `v*` tag. Both
build in package mode: MAUI NT is the `IceTeaGroup.MAUI-NT` package from nuget.org (formerly `MAUI-NT`: the NT packages are published under the
IceTeaGroup.* prefix on nuget.org).

## MAUI NT from nuget.org

The designer gets MAUI NT in one of two modes (`eng/MauiNt.props`):

| Mode | When | MAUI NT |
| --- | --- | --- |
| `source` | locally, when a MAUI-NT checkout is at `MauiNtRoot` (`MAUINT_ROOT`, by default `../MAUI-NT`) | MAUI-NT's projects, built from source (MAUI-NT's designer hooks, its docs/PATCHES.md, are developed this way) |
| `package` | CI and releases, and anywhere without a MAUI-NT checkout | the `IceTeaGroup.MAUI-NT` NuGet package at `MauiNtVersion`, as an application references it (MAUI-NT's docs/PACKAGING.md) |

`-p:MauiNtSource=package` or the environment variable `MAUINT_SOURCE=package` picks package mode beside a checkout
(the variable also reaches the builds the tests start); `MAUINT_VERSION` overrides the version. The samples reference
`IceTeaGroup.MAUI-NT` with `<PackageReference Include="IceTeaGroup.MAUI-NT" Version="$(MauiNtVersion)" />`; in source mode
`samples/MauiNt.Source.targets` swaps that for MAUI-NT's in-tree references. The designer's own projects
(`UsesMauiNt=true`) take the package's assemblies only, not its application build files.

MAUI-NT's workflow `publish.yml` pushes the package to nuget.org when run by hand with a release version and
"nuget.org" checked (`1.0.0-preview.1`, `1.0.0-preview.2`, ...), or on a pushed tag `v<version>`; its other runs push nothing and leave the package as
the run's artifact. There is no private feed: `nuget.config` has nuget.org only, and no credentials or
`packages` permissions are needed. Before building, `.github/actions/setup-designer` reads MAUI-NT's versions from
nuget.org (`https://api.nuget.org/v3-flatcontainer/iceteagroup.maui-nt/index.json`); when nuget.org has no IceTeaGroup.MAUI-NT yet the job
stops with "No IceTeaGroup.MAUI-NT package on nuget.org". A package pushed a moment ago can take a few minutes to appear.

To build in package mode locally: `MAUINT_SOURCE=package dotnet build MauiNT.Designer.slnx -c Release`.

To try a locally packed MAUI-NT (MAUI-NT's `eng/NT/sdk/pack-sdk.sh --version 0.0.0-local.1 --no-android`), add the
folder as a source mapped to `IceTeaGroup.MAUI-NT` in `nuget.config` (`<add key="local" value="<MAUI-NT>/artifacts/packages/NT" />`
and `<packageSource key="local"><package pattern="IceTeaGroup.MAUI-NT" /></packageSource>`), build with
`MAUINT_SOURCE=package MAUINT_VERSION=0.0.0-local.1`, and restore `nuget.config` afterwards. NuGet keeps a package
version once restored (`~/.nuget/packages/iceteagroup.maui-nt/<version>`): repack with a new version, or delete that folder, to
restore a changed package.

### The MAUI NT version: the newest, not pinned

`MauiNtVersion` is not pinned: `eng/MauiNt.props` sets it to `*-*`, the newest IceTeaGroup.MAUI-NT on nuget.org with
prereleases (MAUI-NT publishes `1.0.0-preview.N`), as WinForms-NT-Designer does for WinForms NT.
`Directory.Packages.props` (with `CentralPackageFloatingVersionsEnabled`) and the samples use it. The setup action
resolves the version a job builds with, and the run's summary shows it:

1. the workflow's `maui-nt-version` input (manual runs), else the repository variable **`MAUINT_VERSION`**
   (Settings > Secrets and variables > Actions > Variables); a version that is not on nuget.org fails the job;
2. else the newest version on nuget.org.

The job then builds with that exact version throughout, so its build, tests and packages agree. A new MAUI-NT release
reaches the designer's next run without a designer commit; to hold the designer on one release for a while, set
`MAUINT_VERSION`.

## CI (`ci.yml`)

| Job | Runner | What it does |
| --- | --- | --- |
| `dotnet` | ubuntu-24.04 | web client build (the server serves it), `dotnet build MauiNT.Designer.slnx -c Release`, `dotnet test` (net10.0); TRX results uploaded on failure |
| `web` | ubuntu-24.04 | `shared/`: typecheck, build, vitest; `eng/shared-manifest.sh --check`; `eng/version.sh --check`. Needs no MAUI-NT |
| `e2e` | ubuntu-24.04 | the solution, Chromium (`npx playwright install --with-deps chromium`), the Playwright suite against the built server (`DESIGNER_SERVER`); the HTML report and traces uploaded on failure |
| `vscode` | ubuntu-24.04 | the server, the extension (`npm run pretest`), its @vscode/test-electron suite under `xvfb-run` (`MAUINT_DESIGNER_SERVER`); VS Code's download is cached |
| `rider` | ubuntu-24.04 | Java 25 (Temurin), `./gradlew test` in hosts/rider (rd model, ReSharper backend, Kotlin frontend). Needs no MAUI-NT; Gradle and the Rider platform are cached by `gradle/actions/setup-gradle` |
| `windows` | windows-latest | the solution, the Visual Studio VSIX (MSBuild with Microsoft.VSSDK.BuildTools), `dotnet test` for both frameworks: the named-pipe channel between the server and the surface host, Windows paths |
| `macos` | macos-latest | the solution, the surface host's and the server's tests: the Unix socket channel on macOS |

Rider's Gradle build reaches Maven Central directly; `eng/gradle-central-mirror.gradle` is only for proxies that
answer Central with 429 and is not used in CI.

## Versions

The version comes from one place: the **`VERSION`** file (`1.0.0-preview.3`), or, in a release from a pushed tag or a
manual run, the tag (`v1.0.0-preview.1`) or the workflow's `version` input, passed to every build as
`MAUINT_DESIGNER_VERSION`.
`eng/Version.props` reads it for the .NET projects (`Version`, hence `AssemblyInformationalVersion` and the server's
`serverVersion`); `eng/version.sh` gives each other package the form it accepts. A version is `MAJOR.MINOR.PATCH`,
optionally `-preview.N` or `-rc.N` (N from 1 to 499).

| Package | `1.0.0-preview.1` becomes | Why |
| --- | --- | --- |
| .NET assemblies (server, surface host, the hosts' backends) | Version and InformationalVersion `1.0.0-preview.1`, AssemblyVersion and FileVersion `1.0.0.0` | |
| Server zips | `mauint-designer-server-1.0.0-preview.1-net10.0.zip` | |
| NuGet `IceTeaGroup.MAUI-NT.Designer.Extensibility` | `1.0.0-preview.1` | the API keeps its own 1.x version (docs/EXTENSIBILITY.md); a designer prerelease adds its suffix. AssemblyVersion stays `1.0.0.0`, FileVersion `1.0.0.0` |
| VS Code | package.json `1.0.0`, packaged with `vsce --pre-release`, file `mauint-designer-1.0.0-preview.1.vsix` | `vsce package` (4.1) accepts a prerelease tag in `version`, but `vsce publish` refuses it ("The VS Marketplace doesn't support prerelease versions"); pre-release is a flag instead; the Marketplace takes one upload per `MAJOR.MINOR.PATCH`, so a second preview there needs a new patch number |
| Visual Studio | manifest `1.0.0.1`, file `MauiNT.Designer.VisualStudio-1.0.0-preview.1.vsix`; Help > About shows `1.0.0-preview.1` | the manifest takes four numbers: `preview.N` is `N`, `rc.N` is `500 + N`, a release is `1000` (`1.0.0` is `1.0.0.1000`), so every later build has a higher version |
| Rider | plugin.xml and Gradle `1.0.0-preview.1`, file `mauint-designer-rider-1.0.0-preview.1.zip` | the IntelliJ Platform Gradle plugin and the JetBrains Marketplace take any version text; `-PPluginVersion` still overrides it |

`hosts/vscode/package.json` and the VSIX manifest are committed in their forms of `VERSION`; CI's `web` job checks
them (`eng/version.sh --check`). A release with another version stamps them first (`eng/version.sh --stamp`). To
change the repository's version, edit `VERSION` and run `eng/version.sh --stamp`.

A release build (`release.yml`) also sets `MAUINT_BUILD_NUMBER` to the workflow's run number: VS Code's package.json and
the Visual Studio manifest then get `1.0.<run>` (for example `1.0.42`) in place of the forms above, as the WinForms NT
designer's do, so each released extension has its own, higher version and the IDE shows it (an IDE keeps an installed
extension of the same version). The file names, the .NET, NuGet and Rider versions stay `1.0.0-preview.1`.

## Tests before a release

A release needs passing tests: run `eng/test-release.sh` on Linux with everything committed and merge the record it writes
(`eng/release-tests.txt`) with the pull request. The job `tested` of `release.yml` and `publish.yml` looks for the record of exactly this source and runs no
tests itself, so any later change needs a new run. A manual run can go without in an emergency ("Publish without
tests"); a tag can not. `--no-record` only runs the tests; `eng/release-tests.sh` lists them.

## Releases (`release.yml`)

A manual run (`workflow_dispatch`, Actions > Release > Run workflow) uses its `version` input, else the `VERSION`
file's. Its first job checks whether the GitHub Release `v<version>` exists (`gh release view`): if it does, every
other job is skipped and the run takes seconds; if not, the run builds every package and creates the release with
`gh release create v<version> --target <commit> --latest`: the latest release also for a suffixed version, so
`releases/latest/download/maui-nt-designer-{visualstudio.vsix,vscode.vsix,rider.zip}` serve the newest extensions. That creates the tag on
GitHub with the workflow's `GITHUB_TOKEN` (`contents: write`): nobody has to push a tag. To release the next version,
edit `VERSION` (and run `eng/version.sh --stamp`), commit, push to `main` and run the workflow; a push alone releases
nothing.

A pushed `v*` tag also releases that version (`--verify-tag`); both skip a version that is released already. Runs queue one at a time (one
concurrency group), so two runs in a row release once. A tag created with `GITHUB_TOKEN` starts no workflow of its
own, so the release's tag does not run the workflow again.

| Job | Runner | Output |
| --- | --- | --- |
| `version` | ubuntu-24.04 | the version from the tag or the input (else `VERSION`), validated; whether `v<version>` is released already |
| `tested` | ubuntu-24.04 | whether the tests passed for this source (above) |
| `server` | ubuntu-24.04 | `eng/publish-server.sh` (framework-dependent, one build for every OS; net10.0, with its surface host and web client), zipped; `dotnet pack` of the Extensibility API; MAUI NT from the package on nuget.org |
| `vscode` | ubuntu-24.04 | `eng/package-hosts.sh … vscode` with the published server bundled |
| `rider` | ubuntu-24.04 | `eng/package-hosts.sh … rider` (Java 25) |
| `visualstudio` | windows-latest | `eng/package-hosts.sh … visualstudio` (MSBuild, VSSDK) |
| `release` | ubuntu-24.04 | a GitHub Release `v<version>` with every package attached, the IDE extensions as `maui-nt-designer-visualstudio.vsix`, `-vscode.vsix`, `-rider.zip`, its notes naming the IceTeaGroup.MAUI-NT package version; made the latest release (`contents: write`) |

The same steps run locally (Linux builds everything but the Visual Studio VSIX; MAUI NT in the mode of
`eng/MauiNt.props`):

```bash
export MAUINT_DESIGNER_VERSION=1.0.0-preview.1      # or leave it out for VERSION's
(cd shared && npm ci && npm run build)
eng/publish-server.sh /tmp/designer-server
dotnet pack src/MauiNT.Designer.Extensibility -c Release -o /tmp/release
MAUINT_SERVER_PUBLISH=/tmp/designer-server eng/package-hosts.sh /tmp/release vscode rider
```

## nuget.org (`publish.yml`)

`IceTeaGroup.MAUI-NT.Designer.Extensibility` goes to nuget.org from `publish.yml` only, run by hand (Actions > Publish > Run
workflow) or by a pushed `v*` tag (the same that starts `release.yml`; the tag's prerelease part is the suffix, `none`
without one), with trusted publishing: no API key; the NuGet/login action trades the run's OIDC token for a short-lived
key. nuget.org's trusted publishing policy for this repository names the workflow file `publish.yml` and the
environment `nuget`; the repository variable `NUGET_USER` is the nuget.org account that owns the policy. Its inputs:
`version-suffix` (empty for the `VERSION` file's suffix, as the release has; `none` for a release version) and
`pack-only` (upload the package as an artifact, push nothing). The WinForms NT and WPF NT designers publish
`IceTeaGroup.WinForms-NT.Designer.Extensibility` and `IceTeaGroup.WPF-NT.Designer.Extensibility` with a `publish.yml` of the same shape.
