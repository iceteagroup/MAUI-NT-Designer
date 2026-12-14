// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { execFileSync } from 'node:child_process';
import { copyFileSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 16r: a third-party design assembly's ContextMenuProvider adds entries to the surface's context menu, after
// the designer's own under a separator; choosing one runs it on the server as one undo step. The vendor sample
// (samples/ThirdPartyControl) comes from a package-shaped folder, as in ThirdPartyTests.
const repo = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const root = join(repo, 'artifacts', 'test-projects', `e2e-vendor-${process.pid}`);
const consumer = join(root, 'consumer');
const project = join(consumer, 'Consumer.csproj');
const file = join(consumer, 'GaugeView.xaml');
const samples = join(repo, 'samples', 'ThirdPartyControl');
let server: RunningServer;

test.beforeAll(() => {
  // Two builds of MAUI NT projects: more than the default 60 s.
  test.setTimeout(600_000);
  rmSync(root, { recursive: true, force: true });
  // The sample's projects, built with the samples' build files (against the MAUI-NT checkout), as ThirdPartyTests does.
  const copies: [string, string][] = [['Vendor.Gauge', 'Vendor.Gauge'], ['Vendor.Gauge.Design', 'Vendor.Gauge.Design'], ['Consumer', 'consumer']];
  for (const [from, to] of copies) {
    mkdirSync(join(root, to), { recursive: true });
    for (const name of readdirSync(join(samples, from)).filter(n => /\.(cs|csproj|xaml|svg)$/.test(n))) copyFileSync(join(samples, from, name), join(root, to, name));
  }
  for (const name of ['Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props']) {
    writeFileSync(join(root, name), `<Project>\n  <Import Project="${join(repo, 'samples', name)}" />\n</Project>\n`);
  }
  copyFileSync(join(repo, 'samples', 'nuget.config'), join(root, 'nuget.config'));
  execFileSync('dotnet', ['build', join(root, 'Vendor.Gauge.Design', 'Vendor.Gauge.Design.csproj'), '-c', 'Debug', '-nologo', '-v:q'], { stdio: 'inherit' });

  // The package as NuGet lays it out: the runtime assembly in lib/<tfm>, the design assembly in design/.
  const lib = join(root, 'package', 'lib', 'net10.0');
  const design = join(root, 'package', 'design');
  for (const dir of [lib, design]) mkdirSync(dir, { recursive: true });
  copyFileSync(join(root, 'Vendor.Gauge', 'artifacts', 'bin', 'Vendor.Gauge', 'Debug', 'net10.0', 'Vendor.Gauge.dll'), join(lib, 'Vendor.Gauge.dll'));
  copyFileSync(join(root, 'Vendor.Gauge.Design', 'artifacts', 'bin', 'Vendor.Gauge.Design', 'Debug', 'net10.0', 'Vendor.Gauge.Design.dll'), join(design, 'Vendor.Gauge.Design.dll'));
  execFileSync('dotnet', ['build', project, '-c', 'Debug', '-nologo', '-v:q'], { stdio: 'inherit' });
});

test.afterAll(() => {
  rmSync(root, { recursive: true, force: true });
});

test.beforeEach(async ({ page }) => {
  test.setTimeout(120_000);
  copyFileSync(join(samples, 'Consumer', 'GaugeView.xaml'), file);
  server = await startServer(['--project', project, '--file', file]);
  await page.setViewportSize({ width: 1300, height: 820 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '4');
});

test.afterEach(async () => {
  await server?.stop();
});

const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label}$`) }) });

async function rightClick(page: Page, x: number, y: number): Promise<void> {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + x, box.y + y, { button: 'right' });
  await expect(page.locator('.context-menu')).toBeVisible();
}

test('the vendor\'s "Reset needle" is appended under a separator and runs as one undo step', async ({ page }) => {
  // The gauge (e1) at 20,20 200x16.
  await rightClick(page, 100, 28);
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', 'e1');
  const labels = await page.locator('.context-menu[data-depth="0"] > *').evaluateAll(items =>
    items.map(i => (i.classList.contains('context-menu-separator') ? '---' : i.querySelector('.context-menu-label')?.textContent ?? '')));
  expect(labels.slice(-3)).toEqual(['View Source', '---', 'Reset needle']);
  // The built-in Edit Additional Templates stays in its place, disabled for a gauge.
  await expect(item(page, 'Edit Additional Templates')).toHaveAttribute('aria-disabled', 'true');

  await item(page, 'Reset needle').click();
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toContain('<v:Gauge x:Name="gauge" AbsoluteLayout.LayoutBounds="20,20,200,16"/>');

  // Nothing left to reset: disabled.
  await rightClick(page, 100, 28);
  await expect(item(page, 'Reset needle')).toHaveAttribute('aria-disabled', 'true');
  await page.keyboard.press('Escape');

  // One undo step brings the value back.
  await page.locator('#overlay').click({ position: { x: 380, y: 280 } });
  await page.keyboard.press('Control+Z');
  await page.keyboard.press('Control+S');
  await expect.poll(() => readFileSync(file, 'utf8')).toContain('AbsoluteLayout.LayoutBounds="20,20,200,16" Value="30"/>');
});
