#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Builds the IDE packages (M7), each with the designer server for net10.0 (its surface host and web client
# included; eng/publish-server.sh) bundled as server/:
#   vscode        hosts/vscode: mauint-designer-<version>.vsix (vsce; a prerelease is packaged with --pre-release)
#   rider         hosts/rider: mauint-designer-rider-<version>.zip (./gradlew buildPlugin; Java 25)
#   visualstudio  hosts/visualstudio: MauiNT.Designer.VisualStudio-<version>.vsix (MSBuild with Microsoft.VSSDK.BuildTools).
#                 Windows only: the VSSDK's VSCT and CreatePkgDef tools are .NET Framework programs. Elsewhere the
#                 extension's C# is only compiled (dotnet build) and the VSIX is reported as skipped.
# The packages are copied to <output-folder> (default artifacts/packages). The server is published to
# artifacts/designer-server unless MAUINT_SERVER_PUBLISH names a published one. Extra Gradle arguments (an init
# script, --offline) can be passed in RIDER_GRADLE_ARGS; MSBUILD names msbuild.exe when it is not on the PATH (Git
# Bash on Windows, e.g. from a Developer Command Prompt or vswhere).
# The version is eng/version.sh's (VERSION, or MAUINT_DESIGNER_VERSION): package.json and the VSIX manifest must carry
# it in their forms (eng/version.sh --check; a release runs eng/version.sh --stamp first).
# Usage: eng/package-hosts.sh [output-folder] [host...]   (default hosts: vscode rider visualstudio)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$root/artifacts/packages}"
shift || true
hosts=("$@")
if [ ${#hosts[@]} -eq 0 ]; then hosts=(vscode rider visualstudio); fi
mkdir -p "$out"
out="$(cd "$out" && pwd)"
version="$("$root/eng/version.sh" full)"
"$root/eng/version.sh" --check

server="${MAUINT_SERVER_PUBLISH:-}"
if [ -z "$server" ]; then
  server="$root/artifacts/designer-server"
  "$root/eng/publish-server.sh" "$server"
fi
for tfm in net10.0; do
  test -f "$server/$tfm/MauiNT.Designer.Server.dll" || { echo "$server/$tfm has no published server." >&2; exit 1; }
done
export MAUINT_SERVER_PUBLISH="$server"

skipped=()
for host in "${hosts[@]}"; do
  case "$host" in
    vscode)
      # The Marketplace takes no prerelease tag in package.json's version: a prerelease is 1.0.0 marked --pre-release, the file
      # carries the full version.
      pre=()
      if [ "$("$root/eng/version.sh" prerelease)" = true ]; then pre=(--pre-release); fi
      # The template pack the extension installs (hosts/vscode/templates, src/templates.ts): the newest on nuget.org.
      python3 "$root/hosts/visualstudio/fetch-templates.py" --out "$root/hosts/vscode/templates"
      (cd "$root/hosts/vscode" && { [ -d node_modules ] || npm ci; } && npm run -s package -- ${pre[@]+"${pre[@]}"})
      cp "$root/hosts/vscode/mauint-designer.vsix" "$out/mauint-designer-$version.vsix"
      ;;
    rider)
      # shellcheck disable=SC2086 # RIDER_GRADLE_ARGS is a list of arguments.
      # The template pack the plugin installs (hosts/rider/templates, Templates.kt): the newest on nuget.org.
      python3 "$root/hosts/visualstudio/fetch-templates.py" --out "$root/hosts/rider/templates"
      (cd "$root/hosts/rider" && ./gradlew buildPlugin --no-daemon --console=plain ${RIDER_GRADLE_ARGS:-})
      zip="$root/hosts/rider/build/distributions/mauint-designer-rider-$version.zip"
      test -f "$zip" || { echo "$zip was not built." >&2; exit 1; }
      # The listing first: grep -q stops reading early, and pipefail would take unzip's SIGPIPE for a failure.
      listing="$(unzip -l "$zip")"
      if ! grep -q 'templates/IceTeaGroup.MAUI-NT.Templates\.' <<< "$listing"; then
        echo "$zip does not bundle the template pack." >&2
        exit 1
      fi
      if ! grep -q 'server/net10.0/MauiNT.Designer.Server.dll' <<< "$listing"; then
        echo "$zip does not bundle the server." >&2
        exit 1
      fi
      cp "$zip" "$out/"
      ;;
    visualstudio)
      project="$root/hosts/visualstudio/MauiNT.Designer.VisualStudio/MauiNT.Designer.VisualStudio.csproj"
      msbuild="${MSBUILD:-$(command -v msbuild.exe || command -v msbuild || true)}"
      if [ "${OS:-}" = "Windows_NT" ] && [ -n "$msbuild" ]; then
        "$msbuild" "$project" -restore -p:Configuration=Release -p:DeployExtension=false -v:minimal  # "-" switches: Git Bash turns "/p:..." into paths
        vsix=$(find "$root/hosts/visualstudio/MauiNT.Designer.VisualStudio/bin/Release" -name '*.vsix' | head -1)
        test -n "$vsix" || { echo "No .vsix was built." >&2; exit 1; }
        cp "$vsix" "$out/MauiNT.Designer.VisualStudio-$version.vsix"
      else
        dotnet build "$project" -c Release -nologo -v:q
        skipped+=("visualstudio: the VSIX needs Windows (MSBuild with Microsoft.VSSDK.BuildTools); its C# compiled")
      fi
      ;;
    *)
      echo "Unknown host '$host' (vscode, rider, visualstudio)." >&2
      exit 1
      ;;
  esac
done

echo "packages in $out:"
ls -l "$out"
for note in ${skipped[@]+"${skipped[@]}"}; do echo "skipped $note"; done
