#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Publishes the designer server (framework-dependent, portable: one build for every OS) with its surface host
# (surface-host/) and the web client (wwwroot/) for each framework the designer is built for, into
# <output-folder>/net10.0 and <output-folder>/net11.0. The IDE packages bundle the folder as server/ (hosts/vscode,
# hosts/rider, hosts/visualstudio) and start the server of the project's framework (hosts/common/MauiNtProjects.cs,
# hosts/vscode/src/projects.ts). MAUI NT comes from where the designer's own build takes it
# (eng/MauiNt.props): the MAUI-NT checkout (MAUINT_ROOT, by default ../MAUI-NT), else the IceTeaGroup.MAUI-NT package.
# Usage: eng/publish-server.sh <output-folder> [framework...]   (default: net10.0 net11.0)
set -euo pipefail
out="${1:?usage: eng/publish-server.sh <output-folder> [framework...]}"
shift
frameworks=("$@")
if [ ${#frameworks[@]} -eq 0 ]; then frameworks=(net10.0 net11.0); fi
root="$(cd "$(dirname "$0")/.." && pwd)"
if [ ! -f "$root/shared/web-client/dist/main.js" ]; then
  echo "The web client is not built: run 'npm ci && npm run build' in shared/ first." >&2
  exit 1
fi
rm -rf "$out"
for tfm in "${frameworks[@]}"; do
  dotnet publish "$root/src/MauiNT.Designer.Server/MauiNT.Designer.Server.csproj" -c Release -f "$tfm" -o "$out/$tfm" --nologo -v quiet
  find "$out/$tfm" \( -name '*.pdb' -o -name '*.map' \) -delete
  test -f "$out/$tfm/MauiNT.Designer.Server.dll" && test -f "$out/$tfm/wwwroot/main.js" \
    && test -f "$out/$tfm/surface-host/MauiNT.Designer.SurfaceHost.dll"
done
echo "designer server published to $out (${frameworks[*]}; $(du -sh "$out" | cut -f1))"
