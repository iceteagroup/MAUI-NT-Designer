// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 7 (M4 for MAUI): the smart-tag panel (built-in layout and StackLayout actions) and the tab order view.
// e0 AbsoluteLayout; e1 Entry "a" at 20,20; e2 Entry "b" at 20,70; e3 Entry "c" at 20,120; e4 StackLayout "stack" at 200,20.
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        WidthRequest="400" HeightRequest="300" BackgroundColor="White">
    <Entry x:Name="a" AbsoluteLayout.LayoutBounds="20,20,120,40"/>
    <Entry x:Name="b" AbsoluteLayout.LayoutBounds="20,70,120,40"/>
    <Entry x:Name="c" AbsoluteLayout.LayoutBounds="20,120,120,40"/>
    <StackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="200,20,100,80" BackgroundColor="AliceBlue">
        <Button Text="One"/>
    </StackLayout>
</AbsoluteLayout>
`;

let server: RunningServer;
let file: string;

test.beforeEach(async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-tags-')), 'View.xaml');
  writeFileSync(file, VIEW);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1100, height: 700 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
});

test.afterEach(async () => {
  await server?.stop();
});

async function origin(page: Page): Promise<{ x: number; y: number }> {
  const box = (await page.locator('#overlay').boundingBox())!;
  return { x: box.x, y: box.y };
}

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

/** Selects an element by clicking it, then clicks its smart-tag button (4 px right of its top-right corner). */
async function openSmartTag(page: Page, x: number, y: number, right: number, top: number, id: string): Promise<void> {
  const o = await origin(page);
  await page.mouse.click(o.x + x, o.y + y);
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', id);
  await page.waitForTimeout(100); // glyphs/update follows selection/changed
  await page.mouse.click(o.x + right + 4 + 7, o.y + top + 7);
  await expect(page.locator('#smart-tag')).toBeVisible();
  await expect(page.locator('#smart-tag')).toHaveAttribute('data-component', id);
}

test('the smart tag runs a layout action as one edit', async ({ page }) => {
  await openSmartTag(page, 80, 40, 140, 20, 'e1');
  await expect(page.locator('#smart-tag h4').first()).toHaveText('Layout');
  await page.locator('#smart-tag .action-method', { hasText: 'Reset size' }).click();
  await expect(page.locator('#smart-tag')).toBeHidden();
  // In an AbsoluteLayout the size is in LayoutBounds: Reset size makes it AutoSize.
  expect(await saved(page)).toContain('<Entry x:Name="a" AbsoluteLayout.LayoutBounds="20,20,AutoSize,AutoSize"/>');
  // Escape closes it without doing anything.
  await openSmartTag(page, 80, 90, 140, 70, 'e2');
  await page.keyboard.press('Escape');
  await expect(page.locator('#smart-tag')).toBeHidden();
});

test('a smart-tag property is set from the panel', async ({ page }) => {
  await openSmartTag(page, 250, 90, 300, 20, 'e4');
  await expect(page.locator('#smart-tag h4')).toHaveText(['Stack layout', 'Layout']);
  const orientation = page.locator('#smart-tag .action-property', { hasText: 'Orientation' }).locator('input');
  await expect(orientation).toHaveValue('Vertical');
  await orientation.fill('Horizontal');
  await orientation.press('Enter');
  expect(await saved(page)).toContain('<StackLayout x:Name="stack" AbsoluteLayout.LayoutBounds="200,20,100,80" BackgroundColor="AliceBlue" Orientation="Horizontal">');
});

// .NET MAUI has no TabIndex: the tab order view writes MAUI NT's attached MgSemanticProperties.TabIndex, declaring its
// clr-namespace as mg on the root.
test('the tab order view sets TabIndex in click order', async ({ page }) => {
  await page.click('#tb-taborder');
  await expect(page.locator('#tb-taborder')).toHaveAttribute('aria-pressed', 'true');
  const badges = page.locator('.tab-badge');
  // The three entries (the stack's button too: it is a tab stop).
  await expect(badges).toHaveCount(4);
  await expect(page.locator('.tab-badge[data-id="e1"]')).toHaveText('–');

  for (const id of ['e3', 'e1', 'e2']) {
    await page.locator(`.tab-badge[data-id="${id}"]`).click();
    await expect(page.locator('#tab-layer')).not.toHaveAttribute('data-next', String(['e3', 'e1', 'e2'].indexOf(id)));
  }

  await expect(page.locator('.tab-badge[data-id="e3"]')).toHaveText('0');
  await expect(page.locator('.tab-badge[data-id="e1"]')).toHaveText('1');
  await expect(page.locator('.tab-badge[data-id="e2"]')).toHaveText('2');
  const text = await saved(page);
  expect(text).toContain('xmlns:mg="clr-namespace:Microsoft.Maui.Platform.MauiGraphics;assembly=MauiNt.Drawn"');
  expect(text).toContain('<Entry x:Name="a" AbsoluteLayout.LayoutBounds="20,20,120,40" mg:MgSemanticProperties.TabIndex="1"/>');
  expect(text).toContain('<Entry x:Name="b" AbsoluteLayout.LayoutBounds="20,70,120,40" mg:MgSemanticProperties.TabIndex="2"/>');
  expect(text).toContain('<Entry x:Name="c" AbsoluteLayout.LayoutBounds="20,120,120,40" mg:MgSemanticProperties.TabIndex="0"/>');

  // Turning it off hides the badges; on again restarts at 0.
  await page.click('#tb-taborder');
  await expect(badges).toHaveCount(0);
});
