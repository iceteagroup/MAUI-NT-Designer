// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { copyFileSync, mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { writeFileSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';
import { PNG } from 'pngjs';
import { startServer, type RunningServer } from './server';

// Phase 15b end to end: Edit Style, Edit Template and the property marker's resource commands, on the editing form
// (a 600x400 AbsoluteLayout: Rectangle "box" 20,20 100x60, Button "ok" 20,100 80x24, ..., Border "frame" 20,250
// 150x100). MAUI's controls are drawn by handlers, not templates: only a templated view (a ContentView) has a
// ControlTemplate, and only one written in XAML can be copied.

const here = dirname(fileURLToPath(import.meta.url));
const FORM = resolve(here, '../../../tests/MauiNT.Designer.Server.Tests/Editing/Form.xaml');

let server: RunningServer;
let file: string;

test.afterEach(async () => {
  await server?.stop();
});

async function rightClick(page: Page, x: number, y: number): Promise<void> {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + x, box.y + y, { button: 'right' });
  await expect(page.locator('.context-menu')).toBeVisible();
}

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}$`) }) });

test.describe('Edit Style, Edit Template and the property marker (Phase 15b)', () => {
  test.beforeEach(async ({ page }) => {
    file = join(mkdtempSync(join(tmpdir(), 'designer-res-')), 'Form.xaml');
    copyFileSync(FORM, file);
    server = await startServer(['--file', file]);
    await page.setViewportSize({ width: 1200, height: 800 });
    await page.goto(server.url);
    await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
    await expect(page.locator('#outline-tree [role="treeitem"]')).toHaveCount(9);
  });

  test('Edit Template is only offered for templated views', async ({ page }) => {
    // A Rectangle and a Button have no template.
    await rightClick(page, 60, 50);
    await expect(item(page, 'Edit Template')).toHaveAttribute('aria-disabled', 'true');
    await page.keyboard.press('Escape');
    await rightClick(page, 60, 112);
    await expect(item(page, 'Edit Template')).toHaveAttribute('aria-disabled', 'true');
    await page.keyboard.press('Escape');
  });

  test('Edit Style > Create Empty can apply to all', async ({ page }) => {
    await rightClick(page, 60, 112);
    await item(page, 'Edit Style').hover();
    await item(page, 'Create Empty…').click();
    await expect(page.locator('#resource-key')).toHaveValue('ButtonStyle1');
    await page.locator('#resource-apply-all').check();
    await expect(page.locator('#resource-key')).toBeDisabled();
    await page.click('#resource-ok');
    const text = await saved(page);
    expect(text).toContain('<AbsoluteLayout.Resources>\n        <Style TargetType="Button"/>\n    </AbsoluteLayout.Resources>');
    expect(text).toContain('<Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,100,80,24" Text="OK"/>');
  });

  test('the property marker converts a value to a resource and picks a local resource', async ({ page }) => {
    // The Border "frame" (20,250 150x100), empty: a click inside selects it.
    await page.locator('#overlay').click({ position: { x: 90, y: 300 } });
    await page.click('#tb-properties');
    await expect(page.locator('#prop-target')).toHaveText('frame (Border)');
    // The rows the Layout and Appearance blocks take over are listed with Show all properties on (Phase 16d).
    await page.click('#prop-show-all');

    await page.locator('.prop-row[data-name="StrokeThickness"] button.prop-source').click();
    await expect(page.locator('.context-menu-item[data-command="reset"]')).not.toHaveAttribute('aria-disabled', 'true');
    await page.locator('.context-menu-item[data-command="convert"]').click();
    await expect(page.locator('.resource-dialog h2')).toHaveText('Create Resource');
    // B19: the "Name (Key)" label is shown whole.
    const label = page.locator('.resource-row span', { hasText: 'Name (Key)' });
    expect(await label.evaluate(e => e.scrollWidth <= e.clientWidth && e.clientWidth > 30)).toBe(true);
    await page.fill('#resource-key', 'FrameThickness');
    await page.click('#resource-ok');
    await expect(page.locator('.prop-row[data-name="StrokeThickness"] input')).toHaveValue('{StaticResource FrameThickness}');

    // Opacity is a number too: the local resource is offered for it.
    await page.locator('.prop-row[data-name="Opacity"] button.prop-source').click();
    // Local Resource offers StaticResource or DynamicResource (Phase 16n).
    await item(page, 'Local Resource').hover();
    await item(page, 'StaticResource').hover();
    await page.locator('.context-menu-item[data-command="use:StaticResource:FrameThickness"]').click();
    const text = await saved(page);
    expect(text).toContain('<AbsoluteLayout.Resources>\n        <x:Double x:Key="FrameThickness">1</x:Double>\n    </AbsoluteLayout.Resources>');
    expect(text).toContain('<Border x:Name="frame" AbsoluteLayout.LayoutBounds="20,250,150,100" Stroke="Black" StrokeThickness="{StaticResource FrameThickness}" Opacity="{StaticResource FrameThickness}"/>');
  });
});

// Edit Template on a templated view: a copy of the ControlTemplate it uses (written in the document) becomes a resource
// of its own, and the view uses it.
const TEMPLATED_VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                WidthRequest="400" HeightRequest="300" BackgroundColor="White">
    <AbsoluteLayout.Resources>
        <ControlTemplate x:Key="Card">
            <Border Stroke="Black">
                <ContentPresenter/>
            </Border>
        </ControlTemplate>
    </AbsoluteLayout.Resources>
    <ContentView x:Name="card" AbsoluteLayout.LayoutBounds="20,100,80,40" ControlTemplate="{StaticResource Card}"/>
</AbsoluteLayout>
`;

test('Edit Template > Edit a Copy writes the template of a ContentView and uses it', async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-res-')), 'View.xaml');
  writeFileSync(file, TEMPLATED_VIEW);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);

  await rightClick(page, 60, 120);
  await item(page, 'Edit Template').hover();
  await item(page, 'Edit a Copy…').click();
  const dialog = page.locator('.resource-dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog.locator('h2')).toHaveText('Create ControlTemplate Resource');
  await expect(page.locator('#resource-key')).toHaveValue('ContentViewTemplate1');
  await expect(page.locator('#resource-apply-all')).toBeHidden();
  await page.click('#resource-ok');
  await expect(dialog).toHaveCount(0);

  const text = await saved(page);
  expect(text).toContain('\n        <ControlTemplate x:Key="ContentViewTemplate1">\n            <Border Stroke="Black">');
  expect(text).toContain('<ContentView x:Name="card" AbsoluteLayout.LayoutBounds="20,100,80,40" ControlTemplate="{StaticResource ContentViewTemplate1}"/>');
});

// Phase 16s: the Resources panel (the Data button's side panel, Resources tab), on an AbsoluteLayout with a resource of each kind
// and a Button "ok" at 40,40 160x60 without content (its background fills it).
const PANEL_VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                WidthRequest="400" HeightRequest="300" BackgroundColor="White">
    <AbsoluteLayout.Resources>
        <SolidColorBrush x:Key="Accent" Color="#FF00B000"/>
        <Style x:Key="OkStyle" TargetType="Button">
            <Setter Property="Background" Value="{StaticResource Accent}"/>
        </Style>
        <x:String x:Key="Caption">Hello</x:String>
    </AbsoluteLayout.Resources>
    <Button x:Name="ok" AbsoluteLayout.LayoutBounds="40,40,160,60"/>
</AbsoluteLayout>
`;
async function pixel(page: Page, x: number, y: number): Promise<number[]> {
  const data = PNG.sync.read(await page.screenshot({ clip: { x, y, width: 1, height: 1 } })).data;
  return [data[0]!, data[1]!, data[2]!];
}

test.describe('the Resources panel (Phase 16s)', () => {
  test.beforeEach(async ({ page }) => {
    file = join(mkdtempSync(join(tmpdir(), 'designer-respanel-')), 'View.xaml');
    writeFileSync(file, PANEL_VIEW);
    server = await startServer(['--file', file]);
    // Wide enough for the whole toolbar beside the toolbox and the side panel.
    await page.setViewportSize({ width: 1500, height: 800 });
    await page.goto(server.url);
    await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
    await page.click('#tb-data');
    await page.click('#side-tab-resources');
    await expect(page.locator('#resources')).toBeVisible();
    await expect(page.locator('#data')).toBeHidden();
  });

  test('the panel lists the resources by scope, with swatches and values', async ({ page }) => {
    const rows = page.locator('#res-list .res-row');
    await expect(rows).toHaveCount(3);
    await expect(page.locator('#res-list')).toHaveAttribute('data-scopes', 'document');
    await expect(page.locator('.res-scope-name')).toHaveText(['This document']);
    expect(await rows.evaluateAll(r => r.map(e => (e as HTMLElement).dataset.key))).toEqual(['Accent', 'OkStyle', 'Caption']);
    await expect(rows.nth(0).locator('.res-swatch')).toHaveCSS('--swatch', 'rgba(0, 176, 0, 1)');
    await expect(rows.nth(2).locator('.res-preview')).toHaveText('Hello');

    // The filter keeps matching keys and types.
    await page.fill('#res-filter', 'style');
    await expect(rows).toHaveCount(1);
    await expect(rows.first()).toHaveAttribute('data-key', 'OkStyle');
    await page.fill('#res-filter', '');

    // The "+" menu adds a brush with a fresh key, ready to be named.
    await page.locator('.res-scope[data-kind="document"] .res-add').click();
    await page.locator('.context-menu-item[data-command="solidColorBrush"]').click();
    await expect(rows).toHaveCount(4);
    await expect(page.locator('.res-rename')).toHaveValue('Brush1');
    await page.keyboard.press('Escape');
  });

  test('dragging a brush swatch onto a Button changes its background on the surface, and editing the brush repaints it', async ({ page }) => {
    const surface = (await page.locator('#overlay').boundingBox())!;
    const inside = { x: surface.x + 60, y: surface.y + 60 };
    // The Button's own background before the drop.
    expect(await pixel(page, inside.x, inside.y)).not.toEqual([0, 176, 0]);

    const row = page.locator('.res-row[data-key="Accent"]');
    const from = (await row.boundingBox())!;
    await page.mouse.move(from.x + 30, from.y + from.height / 2);
    await page.mouse.down();
    await page.mouse.move(surface.x + 100, surface.y + 70, { steps: 8 });
    await expect(page.locator('.resource-drag')).toBeVisible();
    await page.mouse.move(surface.x + 120, surface.y + 70, { steps: 2 });
    await page.mouse.up();
    await expect(page.locator('.resource-drag')).toHaveCount(0);

    await expect.poll(() => pixel(page, inside.x, inside.y), { timeout: 10_000 }).toEqual([0, 176, 0]);

    // Edit: double-click opens the brush editor on the definition; a colour typed there repaints the Button.
    await page.locator('.res-row[data-key="Accent"]').dblclick();
    await expect(page.locator('.res-editor .color-picker')).toBeVisible();
    const box = page.locator('#res-edit-Accent');
    await box.fill('#FF0000C0');
    await box.press('Enter');
    await expect.poll(() => pixel(page, inside.x, inside.y), { timeout: 10_000 }).toEqual([0, 0, 192]);
    await expect(page.locator('.res-row[data-key="Accent"] .res-swatch')).toHaveCSS('--swatch', 'rgba(0, 0, 192, 1)');

    // Keys pressed on a row stay in the panel: Delete with the Button selected asks about the resource, and the
    // Button stays.
    await page.locator('#overlay').click({ position: { x: 60, y: 60 } });
    await expect(page.locator('#surface')).toHaveAttribute('data-selection', /^e\d+$/);
    await page.locator('.res-row[data-key="OkStyle"]').focus();
    await page.keyboard.press('Delete');
    await expect(page.locator('.res-row[data-key="OkStyle"]')).toHaveCount(0);
    // Still selected (its id moved up with the style gone), still there.
    await expect(page.locator('#surface')).toHaveAttribute('data-selection', /^e\d+$/);
    await expect.poll(() => pixel(page, inside.x, inside.y)).toEqual([0, 0, 192]);

    await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
    await page.keyboard.press('Control+S');
    await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
    const saved = readFileSync(file, 'utf8');
    expect(saved).toContain('<Button x:Name="ok" AbsoluteLayout.LayoutBounds="40,40,160,60" Background="{StaticResource Accent}"/>');
    expect(saved).toContain('<SolidColorBrush x:Key="Accent" Color="#FF0000C0"/>');
    expect(saved).not.toContain('OkStyle');
  });

  test('a rename in the panel changes the XAML pane, and a referenced resource asks before it goes', async ({ page }) => {
    await page.click('#tb-split');
    const xaml = page.locator('#xaml-text');
    await expect(xaml).toHaveValue(PANEL_VIEW);

    const row = page.locator('.res-row[data-key="Accent"]');
    await row.focus();
    await page.keyboard.press('F2');
    await page.locator('.res-rename').fill('Brand');
    await page.keyboard.press('Enter');
    await expect(xaml).toHaveValue(PANEL_VIEW
      .replace('x:Key="Accent"', 'x:Key="Brand"')
      .replace('{StaticResource Accent}', '{StaticResource Brand}'));
    await expect(page.locator('.res-message')).toContainText('1 reference updated');
    await expect(page.locator('.res-row[data-key="Brand"]')).toHaveCount(1);

    // Delete: refused while the style refers to it, with the count; confirming removes the definition only.
    await page.locator('.res-row[data-key="Brand"]').focus();
    await page.keyboard.press('Delete');
    await expect(page.locator('.res-message')).toContainText('still referenced 1 time');
    await expect(page.locator('.res-message')).toContainText('may fail to load');
    await expect(xaml).toHaveValue(/x:Key="Brand"/);
    await page.click('.res-confirm');
    await expect(page.locator('.res-row[data-key="Brand"]')).toHaveCount(0);
    await expect(xaml).not.toHaveValue(/x:Key="Brand"/);
    await expect(xaml).toHaveValue(/\{StaticResource Brand\}/);
  });
});
