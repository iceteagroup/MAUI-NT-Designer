// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 9e: an image source property offers the image files around the document (with thumbnails) and writes the
// chosen one's file name, as MAUI finds an image among the app's images; an SVG is named as the PNG MAUI's build makes.
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=', 'base64');
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        WidthRequest="400" HeightRequest="300">
    <Image x:Name="picture" AbsoluteLayout.LayoutBounds="20,20,64,64"/>
</AbsoluteLayout>
`;

let server: RunningServer;
let file: string;

test.beforeEach(async ({ page }) => {
  const dir = mkdtempSync(join(tmpdir(), 'designer-images-'));
  file = join(dir, 'View.xaml');
  writeFileSync(file, VIEW);
  mkdirSync(join(dir, 'Images', 'icons'), { recursive: true });
  writeFileSync(join(dir, 'Images', 'logo.png'), PNG);
  writeFileSync(join(dir, 'Images', 'icons', 'save.png'), PNG);
  writeFileSync(join(dir, 'Images', 'icons', 'back.svg'), '<svg xmlns="http://www.w3.org/2000/svg" width="8" height="8"/>');
  mkdirSync(join(dir, 'bin'));
  writeFileSync(join(dir, 'bin', 'copy.png'), PNG);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '2');
  await page.click('#tb-outline');
  await page.locator('#outline .outline-row[data-id="e1"]').click();
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveText('picture (Image)');
});

test.afterEach(async () => {
  await server?.stop();
});

test('the image picker lists the images around the document and writes the file name', async ({ page }) => {
  const row = page.locator('.prop-row[data-name="Source"]');
  await expect(row).toHaveAttribute('data-editor', 'image');
  await row.locator('.prop-browse').click();
  const list = row.locator('.image-list');
  await expect(list).toHaveAttribute('data-items', '3');
  await expect(list.locator('.image-option .image-name')).toHaveText(['logo.png', 'back.svg', 'save.png']);
  await expect(list.locator('.image-option[data-path="logo.png"] img')).toHaveAttribute('src', /^data:image\/png;base64,/);
  await expect(list.locator('.image-option[data-path="back.png"] img')).toHaveAttribute('src', /^data:image\/svg\+xml;base64,/);

  // The picker is wider than the value column: it moves inside the panel, which does not scroll sideways.
  const picker = (await row.locator('.image-picker').boundingBox())!;
  const panel = (await page.locator('#properties').boundingBox())!;
  expect(picker.x).toBeGreaterThanOrEqual(panel.x);
  expect(picker.x + picker.width).toBeLessThanOrEqual(panel.x + panel.width);
  expect(await page.locator('#properties').evaluate(p => [p, ...p.querySelectorAll('*')].filter(e => e.tagName !== 'INPUT' && e.scrollLeft > 0).length)).toBe(0);

  await row.locator('.image-filter').fill('save');
  await expect(list).toHaveAttribute('data-items', '1');
  await list.locator('.image-option[data-path="save.png"]').click();
  await expect(row.locator('.image-picker')).toHaveCount(0);
  await expect(page.locator('#prop-Source')).toHaveValue('save.png');

  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toContain('<Image x:Name="picture" AbsoluteLayout.LayoutBounds="20,20,64,64" Source="save.png"/>');
});
