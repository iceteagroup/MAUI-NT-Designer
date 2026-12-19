#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# The designer's release version, from one place: MAUINT_DESIGNER_VERSION (a release sets it from the tag or the
# workflow's input, .github/workflows/release.yml), else the repository's VERSION file. eng/Version.props reads the
# same for the .NET projects. Each package gets the form it accepts (docs/CI.md, "Versions"):
#
#   eng/version.sh [full]     1.0.0-preview.1   NuGet, .NET (Version, AssemblyInformationalVersion), Rider's plugin.xml
#   eng/version.sh base       1.0.0             VS Code's package.json (vsce takes no prerelease tag); 1.0.<build> in a release
#                                               build (MAUINT_BUILD_NUMBER, the workflow's run number), like WinForms NT's
#   eng/version.sh suffix     preview.1         empty for a release
#   eng/version.sh prerelease true / false
#   eng/version.sh vsix       1.0.0.1           Visual Studio's VSIX manifest: four numbers; preview.N -> N,
#                                               rc.N -> 500 + N, a release -> 1000, so later builds have higher versions;
#                                               1.0.<build> in a release build (MAUINT_BUILD_NUMBER)
#   eng/version.sh --check    fail if package.json or the VSIX manifest disagree with VERSION (CI)
#   eng/version.sh --stamp    write the version into package.json and the VSIX manifest (a release build)
#
# A version is MAJOR.MINOR.PATCH, optionally followed by -preview.N or -rc.N (N from 1 to 499).
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
package_json="$root/hosts/vscode/package.json"
manifest="$root/hosts/visualstudio/MauiNT.Designer.VisualStudio/source.extension.vsixmanifest"

version="${MAUINT_DESIGNER_VERSION:-$(tr -d ' \r\n' < "$root/VERSION")}"
version="${version#v}"
if [[ ! "$version" =~ ^([0-9]+\.[0-9]+\.[0-9]+)(-(preview|rc)\.([0-9]+))?$ ]]; then
  echo "error: '$version' is not a designer version (MAJOR.MINOR.PATCH, optionally -preview.N or -rc.N)." >&2
  exit 1
fi
base="${BASH_REMATCH[1]}"
label="${BASH_REMATCH[3]}"
number="${BASH_REMATCH[4]}"
if [ -n "$label" ] && { [ "$((10#$number))" -lt 1 ] || [ "$((10#$number))" -gt 499 ]; }; then
  echo "error: the prerelease number of '$version' is not between 1 and 499." >&2
  exit 1
fi
case "$label" in
  preview) vsix="$base.$((10#$number))" ;;
  rc) vsix="$base.$((500 + 10#$number))" ;;
  *) vsix="$base.1000" ;;
esac
suffix="${version#"$base"}"
# A release build gives each IDE package its own version, MAJOR.MINOR.<build>, as WinForms NT's do: VS Code and Visual Studio
# keep an installed extension of the same version, and show this one.
if [ -n "${MAUINT_BUILD_NUMBER:-}" ]; then
  if [[ ! "$MAUINT_BUILD_NUMBER" =~ ^[0-9]+$ ]]; then
    echo "error: MAUINT_BUILD_NUMBER '$MAUINT_BUILD_NUMBER' is not a number." >&2
    exit 1
  fi
  base="${base%.*}.$((10#$MAUINT_BUILD_NUMBER))"
  vsix="$base"
fi
suffix="${suffix#-}"

json_version() { node -p "require(process.argv[1]).version" "$1"; }
manifest_version() { sed -n 's/.*<Identity [^>]*Version="\([^"]*\)".*/\1/p' "$manifest"; }

case "${1:-full}" in
  full) echo "$version" ;;
  base) echo "$base" ;;
  suffix) echo "$suffix" ;;
  prerelease) if [ -n "$suffix" ]; then echo true; else echo false; fi ;;
  vsix) echo "$vsix" ;;
  --check)
    status=0
    if [ "$(json_version "$package_json")" != "$base" ]; then
      echo "error: hosts/vscode/package.json has version $(json_version "$package_json"), not $base (VERSION $version)." >&2
      status=1
    fi
    if [ "$(manifest_version)" != "$vsix" ]; then
      echo "error: the VSIX manifest has version $(manifest_version), not $vsix (VERSION $version)." >&2
      status=1
    fi
    if [ $status -eq 0 ]; then echo "package.json and the VSIX manifest match version $version"; fi
    exit $status
    ;;
  --stamp)
    # shellcheck disable=SC2016 # JavaScript, not shell.
    node -e '
      const fs = require("fs");
      const [file, version] = process.argv.slice(1);
      const text = fs.readFileSync(file, "utf8");
      fs.writeFileSync(file, text.replace(/("version":\s*")[^"]*(")/, `$1${version}$2`));
    ' "$package_json" "$base"
    sed -i.bak "s/\(<Identity [^>]*Version=\"\)[^\"]*\"/\1$vsix\"/" "$manifest" && rm -f "$manifest.bak"
    echo "stamped $version: package.json $base, VSIX manifest $vsix"
    ;;
  *)
    echo "usage: eng/version.sh [full|base|suffix|prerelease|vsix|--check|--stamp]" >&2
    exit 1
    ;;
esac
