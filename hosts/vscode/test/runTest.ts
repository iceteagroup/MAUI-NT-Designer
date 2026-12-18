// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdtempSync } from 'node:fs';
import { createServer } from 'node:net';
import { homedir, tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { runTests } from '@vscode/test-electron';

// Runs the extension's tests in a real VS Code (downloaded once into .vscode-test/). On Linux without a display, run
// under xvfb (`xvfb-run -a npm test`). MAUINT_DESIGNER_SERVER points at the built MauiNT.Designer.Server.dll; without it
// the tests use the server bundled in server/ (`npm run package`), which tests the package as shipped.
async function main(): Promise<void> {
  const root = resolve(__dirname, '..', '..');
  const server = process.env.MAUINT_DESIGNER_SERVER;
  if (!server && !['net10.0'].every(f => existsSync(join(root, 'server', f, 'MauiNT.Designer.Server.dll')))) {
    throw new Error('Set MAUINT_DESIGNER_SERVER to the built MauiNT.Designer.Server.dll, or bundle it with npm run package.');
  }


  // A copy of the fixture, so the tests' edits and saves never touch the repository.
  const workspace = mkdtempSync(join(tmpdir(), 'mauint-vscode-'));
  cpSync(join(root, 'test', 'fixture'), workspace, { recursive: true });
  // The App folder is a project with App.xaml (Phase 16g): its design-time build needs the restore's assets file.
  execFileSync('dotnet', ['restore', join(workspace, 'App', 'App.csproj'), '-v', 'q'], { stdio: 'inherit' });
  // The designer's settings (Choose Items, toolbox.json) in a folder of the tests' own, so the results never depend
  // on (or change) the toolbox chosen on this machine.
  const settings = mkdtempSync(join(tmpdir(), 'mauint-vscode-settings-'));
  // A home folder of the tests' own: the designer server registers its MCP launcher and agent skill in the agents'
  // user configs (~/.claude.json, ~/.copilot/mcp-config.json, ~/.claude/skills), which must not be the user's. NuGet
  // keeps its real package folder, so the fixture's restore is used as is.
  const home = mkdtempSync(join(tmpdir(), 'mauint-vscode-home-'));
  const isolatedHome = {
    HOME: home,
    USERPROFILE: home,
    NUGET_PACKAGES: process.env.NUGET_PACKAGES ?? join(homedir(), '.nuget', 'packages'),
    // The .NET CLI's home too: Install Templates writes the template engine's ~/.templateengine there.
    DOTNET_CLI_HOME: home,
  };
  // A DevTools port on 127.0.0.1, so a test can drive the designer's webview as a user would (keys in the page).
  const debugPort = await new Promise<number>(resolve => {
    const probe = createServer().listen(0, '127.0.0.1', () => {
      const { port } = probe.address() as { port: number };
      probe.close(() => resolve(port));
    });
  });
  await runTests({
    version: process.env.VSCODE_TEST_VERSION ?? '1.101.2',
    extensionDevelopmentPath: root,
    extensionTestsPath: join(__dirname, 'suite', 'index.js'),
    launchArgs: [workspace, '--disable-extensions', '--disable-workspace-trust', '--skip-welcome', '--skip-release-notes', `--remote-debugging-port=${debugPort}`],
    extensionTestsEnv: { ...(server ? { MAUINT_DESIGNER_SERVER: server } : {}), ...isolatedHome, MAUINT_DESIGNER_SETTINGS_DIR: settings, MAUINT_TEST_DEBUG_PORT: String(debugPort) },
  });
}

main().catch(e => {
  console.error(e instanceof Error ? e.message : e);
  process.exit(1);
});
