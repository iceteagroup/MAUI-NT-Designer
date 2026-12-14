# CI and releases

Two GitHub Actions workflows build the designer: `.github/workflows/ci.yml` and `.github/workflows/release.yml`,
which releases a version once (below). Neither runs on a push to a branch or on a pull request: start them by hand
(Actions > Run workflow); `release.yml` also runs on a pushed `v*` tag. Both
build in package mode: MAUI NT is the `MAUI-NT` package from GitHub Packages.

## MAUI NT from GitHub Packages

The designer gets MAUI NT in one of two modes (`eng/MauiNt.props`):

| Mode | When | MAUI NT |
| --- | --- | --- |
| `source` | locally, when a MAUI-NT checkout is at `MauiNtRoot` (`MAUINT_ROOT`, by default `../MAUI-NT`) | MAUI-NT's projects, built from source (MAUI-NT's designer hooks, its docs/PATCHES.md, are developed this way) |
| `package` | CI and releases, and anywhere without a MAUI-NT checkout | the `MAUI-NT` NuGet package at `MauiNtVersion`, as an application references it (MAUI-NT's docs/PACKAGING.md) |

`-p:MauiNtSource=package` or the environment variable `MAUINT_SOURCE=package` picks package mode beside a checkout
(the variable also reaches the builds the tests start); `MAUINT_VERSION` overrides the version. The samples reference
`MAUI-NT` with `<PackageReference Include="MAUI-NT" Version="$(MauiNtVersion)" />`; in source mode
`samples/MauiNt.Source.targets` swaps that for MAUI-NT's in-tree references. The designer's own projects
(`UsesMauiNt=true`) take the package's assemblies only, not its application build files.

MAUI-NT's workflow `publish-package.yml` publishes the package, when run by hand, to iceteagroup's GitHub
Packages feed, `https://nuget.pkg.github.com/iceteagroup/index.json`, as the run's version input for a release
(`1.0.0-preview.1`, `1.0.0-preview.2`, ...), else `<MAUI-NT's eng/NT/sdk/VERSION>-ci.<run number>` (`1.0.0-ci.1`, ...). `nuget.config` has the feed as the source `maui-nt`, with package
source mapping: only `MAUI-NT` comes from it, everything else from nuget.org, so a source-mode build never asks it for
anything. No credentials are committed; the feed needs them even for reading.

### The one manual step: let the designer read the package

GitHub Packages gives a workflow's `GITHUB_TOKEN` access to a package only when the package allows its repository.
Once MAUI-NT's workflow has published `MAUI-NT` the first time:

1. Open the package's settings: <https://github.com/orgs/iceteagroup/packages/nuget/MAUI-NT/settings>
   (Your profile > Packages > MAUI-NT > Package settings).
2. **Manage Actions access** > **Add repository** > `iceteagroup/MAUI-NT-Designer`, role **Read**.

That is all: no secret, no token to renew. The jobs that build the designer have `permissions: packages: read`, and
`.github/actions/setup-designer` gives NuGet the job's token as the `maui-nt` source's credentials in the runner's
user-level NuGet.Config (`dotnet nuget add source <feed> --name maui-nt --username <actor> --password <GITHUB_TOKEN>
--store-password-in-clear-text`; NuGet applies credentials by source name, and the checkout stays as committed). Before building it asks the feed for MAUI-NT's versions; when the feed answers 401,
403 or 404 the job stops with "MAUI-NT package not readable" and these steps. That means one of: the package is not
published yet, the package does not grant this repository access (above), or the job lacks `packages: read`. Pull
requests from forks get a read-only token without access to the package, so their package-mode jobs fail there.

To build in package mode locally against the feed, give NuGet a personal access token (classic) with `read:packages`
for the source `maui-nt` in your user-level NuGet.Config, as CI does (not in the repository's `nuget.config`):

```bash
dotnet nuget add source https://nuget.pkg.github.com/iceteagroup/index.json --name maui-nt \
  --username <you> --password <token> --store-password-in-clear-text
MAUINT_SOURCE=package dotnet build MauiNT.Designer.slnx -c Release
```

To try a locally packed MAUI-NT (MAUI-NT's `eng/NT/sdk/pack-sdk.sh --version 0.0.0-local.1 --no-android`), point the
source at the folder the same way (`dotnet nuget update source maui-nt --source <MAUI-NT>/artifacts/packages/NT
--configfile nuget.config`), build with `MAUINT_SOURCE=package MAUINT_VERSION=0.0.0-local.1`, and restore
`nuget.config` afterwards. NuGet keeps a package version once restored (`~/.nuget/packages/maui-nt/<version>`): repack
with a new version, or delete that folder, to restore a changed package.

### The MAUI NT version: pinned, with an override

`MauiNtVersion` is pinned in one place, `eng/MauiNt.props` (`1.0.0-preview.1`, MAUI-NT's first release). `Directory.Packages.props` and the samples use it. The setup action resolves the version a job builds
with, and the run's summary shows it:

1. the workflow's `maui-nt-version` input (manual runs), else the repository variable **`MAUINT_VERSION`**
   (Settings > Secrets and variables > Actions > Variables); `latest` there means the newest version on the feed;
   a version that is not on the feed fails the job;
2. else the pin. When the feed does not have the pinned version (MAUI-NT's first publish run failed and a later one
   published `-ci.2`, say), the job builds with the newest version and says so in a warning, rather than not at all.

Pinned, not floating, so that a commit builds the same way every time, and a new MAUI-NT build reaches the designer
through a reviewed change. A floating default (always the newest, or `0.1.0-ci.*` in the package reference) would
need no bumps but would let any MAUI-NT push change, or break, the designer's next build and release without a
designer commit. `MAUINT_VERSION=latest` gives that behavior when wanted, for one run (the input) or until the
variable is removed.

To move to a newer MAUI-NT build: take the version from the summary of MAUI-NT's publish run (or the package page),
set it in `eng/MauiNt.props`, and push; CI tests the designer against it.

## CI (`ci.yml`)

| Job | Runner | What it does |
| --- | --- | --- |
| `dotnet` | ubuntu-24.04 | web client build (the server serves it), `dotnet build MauiNT.Designer.slnx -c Release`, `dotnet test` for net10.0 and net11.0; TRX results uploaded on failure |
| `web` | ubuntu-24.04 | `shared/`: typecheck, build, vitest; `eng/shared-manifest.sh --check`; `eng/version.sh --check`. Needs no MAUI-NT |
| `e2e` | ubuntu-24.04 | the solution, Chromium (`npx playwright install --with-deps chromium`), the Playwright suite against the built server (`DESIGNER_SERVER`); the HTML report and traces uploaded on failure |
| `vscode` | ubuntu-24.04 | the server, the extension (`npm run pretest`), its @vscode/test-electron suite under `xvfb-run` (`MAUINT_DESIGNER_SERVER`); VS Code's download is cached |
| `rider` | ubuntu-24.04 | Java 25 (Temurin), `./gradlew test` in hosts/rider (rd model, ReSharper backend, Kotlin frontend). Needs no MAUI-NT; Gradle and the Rider platform are cached by `gradle/actions/setup-gradle` |
| `windows` | windows-latest | the solution, the Visual Studio VSIX (MSBuild with Microsoft.VSSDK.BuildTools), `dotnet test` for both frameworks: the named-pipe channel between the server and the surface host, Windows paths |
| `macos` | macos-latest | the solution, the surface host's and the server's tests (net11.0): the Unix socket channel on macOS |

Rider's Gradle build reaches Maven Central directly; `eng/gradle-central-mirror.gradle` is only for proxies that
answer Central with 429 and is not used in CI.

## Versions

The version comes from one place: the **`VERSION`** file (`1.0.0-preview.1`), or, in a release from a pushed tag or a
manual run, the tag (`v1.0.0-preview.1`) or the workflow's `version` input, passed to every build as
`MAUINT_DESIGNER_VERSION`.
`eng/Version.props` reads it for the .NET projects (`Version`, hence `AssemblyInformationalVersion` and the server's
`serverVersion`); `eng/version.sh` gives each other package the form it accepts. A version is `MAJOR.MINOR.PATCH`,
optionally `-preview.N` or `-rc.N` (N from 1 to 499).

| Package | `1.0.0-preview.1` becomes | Why |
| --- | --- | --- |
| .NET assemblies (server, surface host, the hosts' backends) | Version and InformationalVersion `1.0.0-preview.1`, AssemblyVersion and FileVersion `1.0.0.0` | |
| Server zips | `mauint-designer-server-1.0.0-preview.1-net10.0.zip`, `-net11.0.zip` | |
| NuGet `MAUI-NT.Designer.Extensibility` | `1.1.0-preview.1` | the API keeps its own 1.x version (docs/EXTENSIBILITY.md); a designer prerelease adds its suffix. AssemblyVersion stays `1.0.0.0`, FileVersion `1.1.0.0` |
| VS Code | package.json `1.0.0`, packaged with `vsce --pre-release`, file `mauint-designer-1.0.0-preview.1.vsix` | `vsce package` (4.1) accepts a prerelease tag in `version`, but `vsce publish` refuses it ("The VS Marketplace doesn't support prerelease versions"); pre-release is a flag instead; the Marketplace takes one upload per `MAJOR.MINOR.PATCH`, so a second preview there needs a new patch number |
| Visual Studio | manifest `1.0.0.1`, file `MauiNT.Designer.VisualStudio-1.0.0-preview.1.vsix`; Help > About shows `1.0.0-preview.1` | the manifest takes four numbers: `preview.N` is `N`, `rc.N` is `500 + N`, a release is `1000` (`1.0.0` is `1.0.0.1000`), so every later build has a higher version |
| Rider | plugin.xml and Gradle `1.0.0-preview.1`, file `mauint-designer-rider-1.0.0-preview.1.zip` | the IntelliJ Platform Gradle plugin and the JetBrains Marketplace take any version text; `-PPluginVersion` still overrides it |

`hosts/vscode/package.json` and the VSIX manifest are committed in their forms of `VERSION`; CI's `web` job checks
them (`eng/version.sh --check`). A release with another version stamps them first (`eng/version.sh --stamp`). To
change the repository's version, edit `VERSION` and run `eng/version.sh --stamp`.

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
| `server` | ubuntu-24.04 | `eng/publish-server.sh` (framework-dependent, one build for every OS; net10.0 and net11.0, each with its surface host and web client), zipped per framework; `dotnet pack` of the Extensibility API; MAUI NT from the package (`packages: read`) |
| `vscode` | ubuntu-24.04 | `eng/package-hosts.sh … vscode` with the published server bundled |
| `rider` | ubuntu-24.04 | `eng/package-hosts.sh … rider` (Java 25) |
| `visualstudio` | windows-latest | `eng/package-hosts.sh … visualstudio` (MSBuild, VSSDK) |
| `release` | ubuntu-24.04 | a GitHub Release `v<version>` with every package attached, the IDE extensions as `maui-nt-designer-visualstudio.vsix`, `-vscode.vsix`, `-rider.zip`, its notes naming the MAUI-NT package version; made the latest release (`contents: write`) |
| `publish` | ubuntu-24.04 | only with the `publish` input: `MAUI-NT.Designer.Extensibility` to the same GitHub Packages feed as MAUI-NT (`packages: write`, `--skip-duplicate`); optional: `vsce publish` when `VSCE_PAT` exists. nuget.org gets the package from `publish.yml` (below). JetBrains Marketplace and the Visual Studio Marketplace uploads are by hand |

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

`MAUI-NT.Designer.Extensibility` goes to nuget.org from `publish.yml` only, run by hand (Actions > Publish > Run
workflow), with trusted publishing: no API key; the NuGet/login action trades the run's OIDC token for a short-lived
key. nuget.org's trusted publishing policy for this repository names the workflow file `publish.yml` and the
environment `nuget`; the repository variable `NUGET_USER` is the nuget.org account that owns the policy. Its inputs:
`version-suffix` (empty for the `VERSION` file's suffix, as the release has; `none` for a release version) and
`pack-only` (upload the package as an artifact, push nothing). The WinForms NT and WPF NT designers publish
`WinForms-NT.Designer.Extensibility` and `WPF-NT.Designer.Extensibility` with a `publish.yml` of the same shape.
