// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 16o: the controls of the project's assemblies in the toolbox (a DatePicker's drop into a Grid cell writes the
// cell and the drop point as a top-left margin; it keeps its natural size) and Choose Items from the toolbox's context
// menu.
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        WidthRequest="400" HeightRequest="300">
    <Grid x:Name="grid" AbsoluteLayout.LayoutBounds="40,40,200,150" BackgroundColor="AliceBlue">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="100"/>
            <ColumnDefinition Width="100"/>
        </Grid.ColumnDefinitions>
    </Grid>
</AbsoluteLayout>
`;

let server: RunningServer;
let file: string;
let settings: string;

test.beforeEach(async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-choose-')), 'View.xaml');
  writeFileSync(file, VIEW);
  // The designer's settings (Choose Items) in a folder of the test's own, never the user's.
  settings = mkdtempSync(join(tmpdir(), 'designer-settings-'));
  server = await startServer(['--file', file, '--settings-dir', settings]);
  await page.setViewportSize({ width: 1100, height: 700 });
  await page.goto(server.url);
  await expect(page.locator('#toolbox-items')).toHaveAttribute('data-items', /^[1-9]/);
});

test.afterEach(async () => {
  await server?.stop();
  rmSync(settings, { recursive: true, force: true });
});

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

test('the toolbox lists the new controls, the filter finds DatePicker, and a DatePicker drops into a Grid cell', async ({ page }) => {
  for (const [id, icon] of [['DatePicker', 'datepicker'], ['TimePicker', 'datepicker'], ['Editor', 'richtextbox'], ['SearchBar', 'textbox'],
    ['GraphicsView', 'inkcanvas'], ['WebView', 'frame'], ['Polygon', 'polygon'], ['Polyline', 'polyline'], ['Path', 'path']]) {
    await expect(page.locator(`.toolbox-item[data-item="maui:${id}"] svg.icon`)).toHaveAttribute('data-icon', icon!);
  }
  // Maps are not part of MAUI NT.
  await expect(page.locator('.toolbox-item[data-item="maui:Map"]')).toHaveCount(0);

  await page.fill('#toolbox-filter', 'datep');
  await expect(page.locator('#toolbox-items')).toHaveAttribute('data-items', '1');
  await expect(page.locator('#toolbox-items .toolbox-item span')).toHaveText(['DatePicker']);

  // Drag DatePicker into the Grid's second column (it starts at x = 140): the cell, the drop point as the margin.
  const item = page.locator('.toolbox-item[data-item="maui:DatePicker"]');
  const from = (await item.boundingBox())!;
  const o = (await page.locator('#overlay').boundingBox())!;
  const to = { x: o.x + 190, y: o.y + 80 };
  await page.mouse.move(from.x + 10, from.y + from.height / 2);
  await page.mouse.down();
  for (let i = 1; i <= 10; i++) {
    await page.mouse.move(from.x + 10 + (to.x - from.x - 10) * i / 10, from.y + from.height / 2 + (to.y - from.y - from.height / 2) * i / 10);
    await page.waitForTimeout(16);
  }

  await page.mouse.up();
  const text = await saved(page);
  expect(text).toContain('        </Grid.ColumnDefinitions>\n        <DatePicker Grid.Column="1" Margin="50,40,0,0" HorizontalOptions="Start" VerticalOptions="Start"/>\n    </Grid>');
});

test('Choose Items from the toolbox\'s context menu removes controls and puts them back', async ({ page }) => {
  await page.locator('.toolbox-item[data-item="maui:Button"]').click({ button: 'right' });
  await page.locator('.context-menu-item', { hasText: 'Choose Items...' }).click();
  const dialog = page.locator('#choose-dialog');
  await expect(dialog).toBeVisible();

  // Every control of the project's assemblies is checked; the filter narrows the list.
  await expect(dialog.locator('tr[data-choice="maui:Button"] input')).toBeChecked();
  await expect(dialog.locator('tr[data-choice="maui:ContentPresenter"] input')).toBeChecked();
  await expect(dialog.locator('tr[data-choice="maui:Map"]')).toHaveCount(0);
  await page.fill('#choose-filter', 'ContentPresenter');
  await expect(dialog.locator('table')).toHaveAttribute('data-shown', '1');
  await dialog.locator('tr[data-choice="maui:ContentPresenter"] input').uncheck();
  await page.fill('#choose-filter', '');
  await dialog.locator('tr[data-choice="maui:Button"] input').uncheck();
  await page.click('#choose-ok');
  await expect(dialog).toHaveCount(0);

  await expect(page.locator('.toolbox-item[data-item="maui:ContentPresenter"]')).toHaveCount(0);
  await expect(page.locator('.toolbox-item[data-item="maui:Button"]')).toHaveCount(0);

  // Cancel changes nothing.
  await page.locator('.toolbox-item[data-item="maui:CheckBox"]').click({ button: 'right' });
  await page.locator('.context-menu-item', { hasText: 'Choose Items...' }).click();
  await expect(dialog.locator('tr[data-choice="maui:Button"] input')).not.toBeChecked();
  await dialog.locator('tr[data-choice="maui:Button"] input').check();
  await page.click('#choose-cancel');
  await expect(page.locator('.toolbox-item[data-item="maui:Button"]')).toHaveCount(0);

  // A control put back is in the toolbox again.
  await page.locator('.toolbox-item[data-item="maui:CheckBox"]').click({ button: 'right' });
  await page.locator('.context-menu-item', { hasText: 'Choose Items...' }).click();
  await dialog.locator('tr[data-choice="maui:Button"] input').check();
  await page.click('#choose-ok');
  await expect(page.locator('.toolbox-item[data-item="maui:Button"]')).toHaveCount(1);
});
