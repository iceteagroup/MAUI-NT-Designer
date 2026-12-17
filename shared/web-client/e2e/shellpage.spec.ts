// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { copyFileSync, mkdirSync, mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';
import { PNG } from 'pngjs';
import { startServer, type RunningServer } from './server';

// M6: a Shell document (AppShell.xaml) on the surface: its items, tabs, flyout and routes, each edit checked against a
// golden source file (e2e/golden/shellpage.*.xaml).
//
// The 600x400 Shell of shellpage.input.xaml, in surface coordinates: the navigation bar (0..56, the flyout button at
// 28,28), the Tab's top tabs All and Open (56..104, split at 300), the FlyoutItem's bottom tabs Lists and Archive
// (336..400, split at 300). The open flyout is 300 wide: a row per item, Orders at 30, About at 74, Refresh at 118.
const here = dirname(fileURLToPath(import.meta.url));
const golden = (name: string): string => readFileSync(resolve(here, 'golden', name), 'utf8');

// Pictures of the Shell designer for a person to look at; SHELL_SHOTS names a folder for them.
const shots = process.env.SHELL_SHOTS;

let server: RunningServer | undefined;
let file: string;

async function open(page: Page, width = 1200): Promise<void> {
  file = join(mkdtempSync(join(tmpdir(), 'designer-shell-')), 'AppShell.xaml');
  copyFileSync(resolve(here, 'golden', 'shellpage.input.xaml'), file);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width, height: 700 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
  await page.click('#tb-outline');
}

test.afterEach(async () => {
  await server?.stop();
  server = undefined;
});

async function origin(page: Page): Promise<{ x: number; y: number }> {
  const box = (await page.locator('#overlay').boundingBox())!;
  return { x: box.x, y: box.y };
}

async function click(page: Page, x: number, y: number, options: { button?: 'left' | 'right' } = {}): Promise<void> {
  const o = await origin(page);
  await page.mouse.click(o.x + x, o.y + y, options);
}

const selection = (page: Page) => page.locator('#surface');
const row = (page: Page, id: string) => page.locator(`.outline-row[data-id="${id}"]`);
const menuItem = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label}$`) }) });

async function select(page: Page, id: string): Promise<void> {
  await row(page, id).click();
  await expect(selection(page)).toHaveAttribute('data-selection', id);
}

/** The darkest pixel (0..255) in a part of the surface: text drawn there is dark. */
async function darkest(page: Page, x: number, y: number, width: number, height: number): Promise<number> {
  const o = await origin(page);
  const png = PNG.sync.read(await page.screenshot({ clip: { x: o.x + x, y: o.y + y, width, height } }));
  let min = 255;
  for (let i = 0; i < png.data.length; i += 4) min = Math.min(min, (png.data[i]! + png.data[i + 1]! + png.data[i + 2]!) / 3);
  return min;
}

async function shot(page: Page, name: string): Promise<void> {
  if (!shots) return;
  mkdirSync(shots, { recursive: true });
  await page.waitForTimeout(1500);
  await page.screenshot({ path: join(shots, name) });
}

/** Waits for the edit, saves and compares the whole file with a golden file. */
async function expectSaved(page: Page, name: string): Promise<void> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toBe(golden(name));
}

test('the Shell\'s tabs and flyout rows select their items and show them, without changing the source', async ({ page }) => {
  await open(page);
  // Only the shown page's elements are laid out: the first tab's Label, not the Archive page's.
  await expect(row(page, 'e5')).toHaveCount(1);
  await expect(row(page, 'e11')).toHaveCount(0);

  // A bottom tab: the Archive page is shown, its Label listed.
  await click(page, 450, 368);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e9');
  await expect(row(page, 'e11')).toHaveCount(1);
  await expect(row(page, 'e5')).toHaveCount(0);
  // The page is drawn at once, not faded in (the designer draws no animation frames).
  await expect.poll(() => darkest(page, 0, 56, 200, 24)).toBeLessThan(100);
  await page.waitForTimeout(300);
  expect(await darkest(page, 0, 56, 200, 24)).toBeLessThan(100);
  await shot(page, 'shell-tab-selected.png');

  // The Lists tab again, then its second top tab.
  await click(page, 150, 368);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e2');
  await expect(row(page, 'e5')).toHaveCount(1);
  await click(page, 450, 80);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e6');
  await expect(row(page, 'e8')).toHaveCount(1);

  // Selecting the content of a page that is not shown, in the outline, shows it.
  await select(page, 'e3');
  await expect(row(page, 'e5')).toHaveCount(1);
  await expect(row(page, 'e8')).toHaveCount(0);

  // The menu item is in the flyout: selecting it opens the flyout, whose rows select their items.
  await select(page, 'e16');
  await expect(page.locator('#selection-info')).toHaveAttribute('data-bounds', /^0 \d+ 300 \d+/);
  await shot(page, 'shell-flyout-open.png');
  await click(page, 150, 74);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e12');
  await expect(row(page, 'e15')).toHaveCount(1);

  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).toBe(golden('shellpage.input.xaml'));
});

test('the Shell smart tag adds a FlyoutItem and the context menu moves it up', async ({ page }) => {
  await open(page);
  await select(page, 'e0');
  await page.waitForTimeout(100);
  // The smart-tag button: 4 px right of the Shell's top-right corner (600, 0).
  await click(page, 600 + 4 + 7, 7);
  await expect(page.locator('#smart-tag')).toBeVisible();
  await expect(page.locator('#smart-tag h4').first()).toHaveText('Shell');
  await page.locator('#smart-tag .action-method', { hasText: 'Add FlyoutItem' }).click();
  await expect(page.locator('#smart-tag')).toBeHidden();
  await expectSaved(page, 'shellpage.item-added.xaml');

  // The new item (after the menu item, e17) is selected and shown: its page is listed. Move Up from its context menu
  // puts it before the menu item; Move Down is the way back.
  await expect(selection(page)).toHaveAttribute('data-selection', 'e17');
  await expect(row(page, 'e19')).toHaveCount(1);
  await row(page, 'e17').click({ button: 'right' });
  await expect(selection(page)).toHaveAttribute('data-selection', 'e17');
  await expect(menuItem(page, 'Move Down')).toHaveAttribute('aria-disabled', 'true');
  await menuItem(page, 'Move Up').click();
  await expectSaved(page, 'shellpage.item-moved.xaml');
});

test('the route editor sets the routes of the whole Shell and shows what is wrong with them', async ({ page }) => {
  await open(page);
  await select(page, 'e1');
  await page.click('#tb-properties');
  await page.fill('#prop-filter', 'route');
  await page.locator('.prop-row[data-name="Route"] .prop-editor').click();
  // The dialog is titled by the editor (M6 left it as "Route — e1"), with the element it was opened from.
  await expect(page.locator('#editor-dialog header span')).toHaveText('Routes — orders (FlyoutItem)');
  const frame = page.locator('#editor-frame');
  await expect(frame).toHaveAttribute('data-frames', /^[1-9]/);
  const box = (await frame.boundingBox())!;
  // Two lines per item, 54 apart from 8 down, so the editor fits a 290 px side bar: the name, then the route box 24
  // below it. The Tab (row 1) has none: give it one.
  await page.mouse.click(box.x + 120, box.y + 8 + 54 + 24 + 12);
  await page.keyboard.type('lists');
  await page.keyboard.press('Enter');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  // The About page's content (row 6) gets a route the All page already has.
  await page.mouse.click(box.x + 120, box.y + 8 + (6 * 54) + 24 + 12);
  await page.keyboard.type('all');
  await page.keyboard.press('Enter');
  await shot(page, 'shell-route-editor.png');
  await page.click('#editor-close');
  await expectSaved(page, 'shellpage.routes.xaml');

  // The route used twice is a problem of the document, on each element that has it.
  await expect(page.locator('#problems')).toBeVisible();
  await expect(page.locator('#problems-summary')).toHaveText('2 problems');
  await page.click('#problems-toggle');
  await expect(page.locator('#problems-list .problem-row')).toHaveCount(2);
  await expect(page.locator('#problems-list .problem-row').first()).toContainText("'all'");
});

test('the toolbox lists the Shell\'s items; a double-click adds one to the selected item', async ({ page }) => {
  await open(page);
  if (!(await page.locator('#toolbox-items').isVisible())) await page.click('#tb-toolbox');
  const content = page.locator('#toolbox-items .toolbox-item[data-item="maui:ShellContent"]');
  await expect(page.locator('#toolbox-items .toolbox-item[data-item="maui:FlyoutItem"]')).toBeVisible();
  await expect(page.locator('#toolbox-items .toolbox-item[data-item="maui:TabBar"]')).toBeVisible();
  await expect(page.locator('#toolbox-items .toolbox-item[data-item="maui:MenuItem"]')).toBeVisible();
  await select(page, 'e2');
  await content.dblclick();
  await expectSaved(page, 'shellpage.content-added.xaml');
});

test('dragging a bottom tab reorders the FlyoutItem\'s items', async ({ page }) => {
  await open(page);
  const o = await origin(page);
  await click(page, 450, 368);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e9');
  await page.mouse.move(o.x + 450, o.y + 368);
  await page.mouse.down();
  for (let i = 1; i <= 10; i++) {
    await page.mouse.move(o.x + 450 - (i * 38), o.y + 368);
    await page.waitForTimeout(16);
  }

  await page.mouse.up();
  await expectSaved(page, 'shellpage.tab-reordered.xaml');
});

test('Flyout Open in Designer opens and closes the flyout without changing the source', async ({ page }) => {
  await open(page);
  await row(page, 'e0').click({ button: 'right' });
  await expect(menuItem(page, 'Flyout Open in Designer')).not.toHaveAttribute('aria-checked', 'true');
  await menuItem(page, 'Flyout Open in Designer').click();
  // Open: the Refresh row is where the page was.
  await click(page, 150, 118);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e16');
  await row(page, 'e0').click({ button: 'right' });
  await expect(menuItem(page, 'Flyout Open in Designer')).toHaveAttribute('aria-checked', 'true');
  await menuItem(page, 'Flyout Open in Designer').click();
  // Closed: the same point is the page's first top tab again.
  await click(page, 150, 80);
  await expect(selection(page)).toHaveAttribute('data-selection', 'e3');
  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
});
