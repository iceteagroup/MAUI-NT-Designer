// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { PNG } from 'pngjs';
import { startServer, type RunningServer } from './server';

// M5: the MAUI preview. The toolbar's Preview menu shows every document on a device (its screen, platform and idiom:
// OnPlatform, OnIdiom), in an app theme and a MAUI NT theme. The server restarts the surface host with them, keeps them
// per user and tells every page; the source never changes. The modern controls are in the toolbox.
const PAGE = `<ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
    <VerticalStackLayout>
        <BoxView HeightRequest="40" Color="{OnPlatform Default=Gray, Android=Green, iOS=Blue}"/>
        <BoxView HeightRequest="40" Color="{OnIdiom Default=Gray, Phone=Red, Tablet=Teal, Desktop=Navy}"/>
        <Button Text="Accent" Margin="20"/>
    </VerticalStackLayout>
</ContentPage>
`;
const GRAY = [0x80, 0x80, 0x80];
const GREEN = [0x00, 0x80, 0x00];
const BLUE = [0x00, 0x00, 0xff];
const RED = [0xff, 0x00, 0x00];
const TEAL = [0x00, 0x80, 0x80];
const NAVY = [0x00, 0x00, 0x80];

let server: RunningServer | undefined;
let file: string;

async function open(page: Page, text: string, nodes: string): Promise<void> {
  file = join(mkdtempSync(join(tmpdir(), 'designer-preview-')), 'Page.xaml');
  writeFileSync(file, text);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', nodes);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
}

test.afterEach(async () => {
  await server?.stop();
  server = undefined;
});

// The colour of the surface at a point in design units, at zoom 1.
async function pixel(page: Page, x: number, y: number): Promise<number[]> {
  const box = (await page.locator('#overlay').boundingBox())!;
  const data = PNG.sync.read(await page.screenshot({ clip: { x: box.x + x, y: box.y + y, width: 1, height: 1 } })).data;
  return [data[0]!, data[1]!, data[2]!];
}

function luminance([r, g, b]: number[]): number {
  return 0.2126 * r! + 0.7152 * g! + 0.0722 * b!;
}

async function choose(page: Page, submenu: string, command: string): Promise<void> {
  const button = page.locator('#tb-preview');
  await button.click();
  await page.locator('.context-menu-item', { hasText: submenu }).first().click();
  await page.locator(`.context-menu-item[data-command="${command}"]`).click();
  await expect(page.locator('body')).not.toHaveAttribute('data-reloading', 'true');
  await expect(button).not.toHaveAttribute('data-busy', 'true');
}

test('the Preview menu shows the page on a device, with its platform, idiom and themes', async ({ page, context }) => {
  await open(page, PAGE, '5');
  await page.selectOption('#zoom-select', '1');
  await expect(page.locator('#surface')).toHaveAttribute('data-zoom', '1');
  const button = page.locator('#tb-preview');
  const surface = page.locator('#surface');
  await expect(button).toHaveAttribute('data-device', 'desktop');
  await expect(surface).toHaveAttribute('data-root-size', '1024x768');
  await expect.poll(() => pixel(page, 10, 10)).toEqual(GRAY);
  await expect.poll(() => pixel(page, 10, 50)).toEqual(NAVY);

  // A second page of the same server follows every change.
  const other = await context.newPage();
  await other.setViewportSize({ width: 1200, height: 800 });
  await other.goto(server!.url);
  await expect(other.locator('#tb-preview')).toHaveAttribute('data-device', 'desktop');

  // An Android phone: its screen, its platform and its idiom.
  await choose(page, 'Device', 'device:phone-android');
  await expect(button).toHaveAttribute('data-device', 'phone-android');
  await expect(button).toHaveAttribute('data-platform', 'Android');
  await expect(button).toHaveAttribute('data-idiom', 'Phone');
  await expect(button).toHaveAttribute('title', /Android phone/);
  await expect(surface).toHaveAttribute('data-root-size', '412x915');
  // B22: the size box shows the device's size, not Auto; the device sizes the page, so it is not changed there.
  await expect(page.locator('#size-select')).toHaveValue('412x915');
  await expect(page.locator('#size-select')).toBeDisabled();
  await expect(other.locator('#size-select')).toHaveValue('412x915');
  await expect.poll(() => pixel(page, 10, 10)).toEqual(GREEN);
  await expect.poll(() => pixel(page, 10, 50)).toEqual(RED);
  await expect(other.locator('#tb-preview')).toHaveAttribute('data-device', 'phone-android');

  // The platform and the idiom on their own, on the same screen.
  await choose(page, 'Platform', 'platform:iOS');
  await expect.poll(() => pixel(page, 10, 10)).toEqual(BLUE);
  await choose(page, 'Idiom', 'idiom:Tablet');
  await expect.poll(() => pixel(page, 10, 50)).toEqual(TEAL);
  await expect(surface).toHaveAttribute('data-root-size', '412x915');

  // The app theme: the theme's window background turns dark; then another MAUI NT theme.
  expect(luminance(await pixel(page, 200, 400))).toBeGreaterThan(200);
  await choose(page, 'App theme', 'appTheme:Dark');
  await expect.poll(async () => luminance(await pixel(page, 200, 400))).toBeLessThan(60);
  const fluentButton = await pixel(page, 30, 110);
  await choose(page, 'MAUI NT theme', 'ntTheme:Material');
  await expect(button).toHaveAttribute('data-nt-theme', 'Material');
  await expect(button).toHaveAttribute('data-app-theme', 'Dark');
  await expect.poll(() => pixel(page, 30, 110)).not.toEqual(fluentButton);
  await expect(other.locator('#tb-preview')).toHaveAttribute('data-nt-theme', 'Material');

  // The menu marks the current choices.
  await button.click();
  await page.locator('.context-menu-item', { hasText: 'MAUI NT theme' }).first().click();
  await expect(page.locator('.context-menu-item[data-command="ntTheme:Material"]')).toHaveAttribute('aria-checked', 'true');
  await page.keyboard.press('Escape');

  // Only the surface changed.
  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).toBe(PAGE);
  await other.close();
});

test('the preview is kept for the next page of the server', async ({ page, context }) => {
  await open(page, PAGE, '5');
  await choose(page, 'Device', 'device:tablet-ios');
  await expect(page.locator('#surface')).toHaveAttribute('data-root-size', '820x1180');
  const next = await context.newPage();
  await next.goto(server!.url);
  await expect(next.locator('#outline-tree')).toHaveAttribute('data-nodes', '5');
  await expect(next.locator('#tb-preview')).toHaveAttribute('data-device', 'tablet-ios');
  await expect(next.locator('#tb-preview')).toHaveAttribute('data-platform', 'iOS');
  await expect(next.locator('#surface')).toHaveAttribute('data-root-size', '820x1180');
  await next.close();
});

test('a modern control from the toolbox is written without a prefix and drawn', async ({ page }) => {
  const view = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui" WidthRequest="400" HeightRequest="300" BackgroundColor="White"/>
`;
  await open(page, view, '1');
  await page.selectOption('#zoom-select', '1');
  await expect(page.locator('#surface')).toHaveAttribute('data-zoom', '1');
  const item = page.locator('.toolbox-item[data-item="maui:MeterBar"]');
  await item.scrollIntoViewIfNeeded();
  await expect(item).toHaveAttribute('title', /MauiNt\.Modern/);
  const from = (await item.boundingBox())!;
  const o = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.move(from.x + 10, from.y + from.height / 2);
  await page.mouse.down();
  for (let i = 1; i <= 10; i++) {
    await page.mouse.move(from.x + 10 + (o.x + 40 - from.x - 10) * i / 10, from.y + from.height / 2 + (o.y + 40 - from.y - from.height / 2) * i / 10);
    await page.waitForTimeout(16);
  }

  await page.mouse.up();
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toMatch(/<MeterBar Value="60" AbsoluteLayout.LayoutBounds="40,40,AutoSize,AutoSize"\/>/);

  // Drawn by MAUI NT: the bar's filled part is not the white background.
  await expect.poll(async () => {
    const data = PNG.sync.read(await page.screenshot({ clip: { x: o.x + 40, y: o.y + 40, width: 200, height: 24 } })).data;
    let painted = 0;
    for (let i = 0; i < data.length; i += 4) if (luminance([data[i]!, data[i + 1]!, data[i + 2]!]) < 200) painted++;
    return painted;
  }).toBeGreaterThan(200);
});
