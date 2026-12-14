// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 15g end to end: editing a template in place, as Visual Studio's Edit Template does. MAUI's controls are drawn
// by their handlers: the templated views are ContentViews ("plain" without a template, "ok" with one written inline).
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                WidthRequest="600" HeightRequest="400">
    <ContentView x:Name="plain" AbsoluteLayout.LayoutBounds="300,20,100,30" Padding="8">
        <Label Text="Plain"/>
    </ContentView>
    <ContentView x:Name="ok" AbsoluteLayout.LayoutBounds="20,100,80,24">
        <ContentView.ControlTemplate>
            <ControlTemplate>
                <Border x:Name="chrome" BackgroundColor="LightBlue" StrokeThickness="1" Padding="6">
                    <ContentPresenter/>
                </Border>
            </ControlTemplate>
        </ContentView.ControlTemplate>
        <Label Text="OK"/>
    </ContentView>
</AbsoluteLayout>
`;

let server: RunningServer;

test.beforeEach(async ({ page }) => {
  const file = join(mkdtempSync(join(tmpdir(), 'designer-tpl-')), 'View.xaml');
  writeFileSync(file, VIEW);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
  await expect(page.locator('#outline-tree [role="treeitem"]')).toHaveCount(5);
});

test.afterEach(async () => {
  await server?.stop();
});

async function rightClick(page: Page, x: number, y: number): Promise<void> {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + x, box.y + y, { button: 'right' });
  await expect(page.locator('.context-menu')).toBeVisible();
}

async function click(page: Page, x: number, y: number): Promise<void> {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + x, box.y + y);
}

const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}$`) }) });

test('Edit a Copy enters the template; Return scope and Edit Current go out and in again', async ({ page }) => {
  const scope = page.locator('#scope-bar');
  await expect(scope).toBeHidden();

  // A view without a template in this document: Edit Current says why.
  await rightClick(page, 303, 23);
  await item(page, 'Edit Template').hover();
  await item(page, 'Edit Current').click();
  await expect(page.locator('#status')).toContainText('not in this document');
  await expect(scope).toBeHidden();

  // Edit a Copy writes the template and then edits it in place, as Visual Studio does.
  await rightClick(page, 23, 103);
  await item(page, 'Edit Template').hover();
  await item(page, 'Edit a Copy…').click();
  await page.click('#resource-ok');
  await expect(scope).toBeVisible();
  await expect(page.locator('#scope-control')).toHaveText('ok (ContentView)');
  const control = await page.locator('body').getAttribute('data-template-scope');
  expect(control).toMatch(/^e\d+$/);

  // The outline is the control and its template's parts; the template's root is selected.
  const rows = page.locator('#outline-tree [role="treeitem"]');
  await expect(rows.first()).toContainText('ok');
  expect(await rows.count()).toBeGreaterThan(1);
  const selection = page.locator('#surface');
  await expect(selection).not.toHaveAttribute('data-selection', '');
  const root = await selection.getAttribute('data-selection');
  expect(root).not.toBe(control);

  // Clicks select parts of the template, and nothing outside it (a click there clears the selection).
  await click(page, 300, 350);
  await expect(selection).toHaveAttribute('data-selection', '');
  await click(page, 60, 112);
  await expect(selection).not.toHaveAttribute('data-selection', '');
  expect(await selection.getAttribute('data-selection')).not.toBe(control);

  // Return scope: back to the document with the control selected.
  await page.click('#scope-return');
  await expect(scope).toBeHidden();
  await expect(selection).toHaveAttribute('data-selection', control!);
  await expect(rows).toHaveCount(5);

  // Edit Current: in again.
  await rightClick(page, 23, 103);
  await item(page, 'Edit Template').hover();
  await item(page, 'Edit Current').click();
  await expect(scope).toBeVisible();
});

// A page opened for a template (from another file's Edit Template) enters it; once the user returns to the document,
// a reload (F5) shows the document, not the template again.
test('a reload after leaving the template the page was opened for stays in the document', async ({ page }) => {
  // A dictionary has nothing to show: the page previews its template (as App.xaml's would be opened from another file).
  const file = join(mkdtempSync(join(tmpdir(), 'designer-tpl-key-')), 'Templates.xaml');
  writeFileSync(file, `<ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
    <ControlTemplate x:Key="chrome">
        <Border BackgroundColor="LightBlue" Padding="6">
            <ContentPresenter/>
        </Border>
    </ControlTemplate>
</ResourceDictionary>
`);
  const own = await startServer(['--file', file]);
  try {
    const url = new URL(own.url);
    url.searchParams.set('template', 'chrome');
    await page.goto(url.toString());
    const scope = page.locator('#scope-bar');
    await expect(scope).toBeVisible();
    await page.click('#scope-return');
    await expect(scope).toBeHidden();

    await page.reload();
    await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
    await expect(page.locator('#status')).toHaveAttribute('data-state', 'initialized');
    await expect(scope).toBeHidden();
  } finally {
    await own.stop();
  }
});
