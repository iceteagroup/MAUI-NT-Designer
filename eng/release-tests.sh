# The release tests of MAUI-NT-Designer, run by test-release.sh: the web client, the .NET tests and the VS Code
# extension (in VS Code itself, which the test downloads; on Linux with xvfb).
npm_ci() { step "npm-$1" npm ci --prefix "$2" --no-audit --no-fund; }
in_dir() { (cd "$1" && shift && "$@"); }
# As the release is built: against the IceTeaGroup.MAUI-NT package, also with a MAUI-NT checkout next to this one.
export MAUINT_SOURCE=package

step shared-files eng/shared-manifest.sh --check
step versions eng/version.sh --check
npm_ci shared shared
npm_ci vscode hosts/vscode
step web-typecheck npm run typecheck --prefix shared
step web-build npm run build --prefix shared
step build dotnet build MauiNT.Designer.slnx -c Release -clp:ErrorsOnly
step build-sample dotnet build samples/MauiNtApp -c Release -clp:ErrorsOnly
step vscode-typecheck npm run typecheck --prefix hosts/vscode
step vscode-build npm run pretest --prefix hosts/vscode

failed=
js_test web in_dir shared npx vitest run || failed=1
for p in tests/*/*.Tests.csproj; do
	dotnet_test "$(basename "$p" .csproj)" "$p" -c Release --no-build --blame-hang-timeout 10m --blame-hang-dump-type none || failed=1
done
export MAUINT_DESIGNER_SERVER="$PWD/src/MauiNT.Designer.Server/bin/Release/net10.0/MauiNT.Designer.Server.dll"
[ "$SYSTEM" != Linux ] || display="xvfb-run -a"
js_test vscode in_dir hosts/vscode ${display:-} node out/test/runTest.js || failed=1
[ -z "$failed" ]
