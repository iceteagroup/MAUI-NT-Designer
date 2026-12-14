// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 16l: selecting what is underneath (Alt+click, the Select submenu), drag modifiers (Alt without snapping, Ctrl
// copies), panning, double-click for the default event's handler, F2 text editing and MaxWidth during a resize. The
// saved file is the spec. Coordinates are design units (CSS pixels from the surface's top-left at zoom 1):
//   e0 ContentView 500x400 > e1 AbsoluteLayout "root" > e2 Grid "grid" 20,20 200x100 > e3 Button "ok" 20,20 60x24;
//   e4 Button "limited" 260,20 80x30 (MaximumWidthRequest 120); e5 Rectangle "box" 20,200 100x60; e6 Rectangle "other"
//   300,200 50x50; e7 Label "label" 260,80.
const VIEW = `<ContentView x:Class="Sample.Views.Pointer"
             xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
             WidthRequest="500" HeightRequest="400">
    <AbsoluteLayout x:Name="root" BackgroundColor="White">
        <Grid x:Name="grid" AbsoluteLayout.LayoutBounds="20,20,200,100" BackgroundColor="AliceBlue">
            <Button x:Name="ok" WidthRequest="60" HeightRequest="24" HorizontalOptions="Start" VerticalOptions="Start" Text="OK"/>
        </Grid>
        <Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" MaximumWidthRequest="120" Text="Limited"/>
        <Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>
        <Rectangle x:Name="other" AbsoluteLayout.LayoutBounds="300,200,50,50" Fill="Orange"/>
        <Label x:Name="label" AbsoluteLayout.LayoutBounds="260,80,AutoSize,AutoSize" Text="Hello"/>
    </AbsoluteLayout>
</ContentView>
`;

const CODE = `using Microsoft.Maui.Controls;

namespace Sample.Views;

public partial class Pointer : ContentView
{
    public Pointer()
    {
        InitializeComponent();
    }
}
`;

let server: RunningServer;
let file: string;

test.beforeEach(async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-pointer-')), 'Pointer.xaml');
  writeFileSync(file, VIEW);
  writeFileSync(`${file}.cs`, CODE);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1000, height: 700 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
});

test.afterEach(async () => {
  await server?.stop();
});

const surface = (page: Page) => page.locator('#surface');
const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label.replace(/[()]/g, '\\$&')}$`) }) });

async function origin(page: Page): Promise<{ x: number; y: number }> {
  const box = (await page.locator('#overlay').boundingBox())!;
  return { x: box.x, y: box.y };
}

async function click(page: Page, x: number, y: number, options: { modifiers?: ('Alt' | 'Control' | 'Shift')[]; button?: 'right' } = {}): Promise<void> {
  const o = await origin(page);
  // page.mouse has no modifiers option: the keys are held as a user does.
  for (const key of options.modifiers ?? []) await page.keyboard.down(key);
  await page.mouse.click(o.x + x, o.y + y, { button: options.button });
  for (const key of options.modifiers ?? []) await page.keyboard.up(key);
}

async function select(page: Page, x: number, y: number, id: string): Promise<void> {
  await click(page, x, y);
  await expect(surface(page)).toHaveAttribute('data-selection', id);
  await expect(surface(page)).toHaveAttribute('data-glyphs-for', id);
}

/** Presses at a design point, moves in steps and releases; `during` runs after the first step (a key held down, say). */
async function drag(page: Page, from: [number, number], to: [number, number], options: { during?: () => Promise<void>; button?: 'left' | 'middle' } = {}): Promise<void> {
  const o = await origin(page);
  await page.mouse.move(o.x + from[0], o.y + from[1]);
  await page.mouse.down({ button: options.button ?? 'left' });
  const steps = 10;
  for (let i = 1; i <= steps; i++) {
    const t = i / steps;
    await page.mouse.move(o.x + from[0] + (to[0] - from[0]) * t, o.y + from[1] + (to[1] - from[1]) * t);
    if (i === 1 && options.during) await options.during();
    await page.waitForTimeout(16);
  }

  await page.mouse.up({ button: options.button ?? 'left' });
}

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

async function scroll(page: Page): Promise<[number, number]> {
  const text = (await surface(page).getAttribute('data-scroll')) ?? '0,0';
  return text.split(',').map(Number) as [number, number];
}

test('Alt+click selects the Grid behind the Button, then what is under it; Ctrl+click still toggles multi-select', async ({ page }) => {
  await select(page, 40, 32, 'e3');
  await click(page, 40, 32, { modifiers: ['Alt'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e2');
  await click(page, 40, 32, { modifiers: ['Alt'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e1');
  await click(page, 40, 32, { modifiers: ['Alt'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e0');
  // Wraps to the top again.
  await click(page, 40, 32, { modifiers: ['Alt'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e3');

  // Ctrl+click adds and, on a selected element, takes it out again.
  await click(page, 300, 35, { modifiers: ['Control'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e3 e4');
  await click(page, 300, 35, { modifiers: ['Control'] });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e3');
  expect(readFileSync(file, 'utf8')).toBe(VIEW);
});

test('the context menu\'s Select submenu lists the Button and everything under it, and selects the Grid', async ({ page }) => {
  await click(page, 40, 32, { button: 'right' });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e3');
  await item(page, 'Select').hover();
  const listed = page.locator('.context-menu').nth(1).locator('.context-menu-label');
  await expect(listed).toHaveText(['ok (Button)', 'grid (Grid)', 'root (AbsoluteLayout)', 'ContentView']);
  await item(page, 'grid (Grid)').click();
  await expect(surface(page)).toHaveAttribute('data-selection', 'e2');
});

test('a drag snaps to a sibling\'s edge; with Alt held it lands off the snap line', async ({ page }) => {
  // The box's top (200 + 3) is 3 units from the other rectangle's top line (200): snapped there.
  await select(page, 60, 230, 'e5');
  await drag(page, [60, 230], [110, 233]);
  let text = await saved(page);
  expect(text).toContain('<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="70,200,100,60" Fill="SteelBlue"/>');

  // Alt held from the press: a drag, not a cycle, and no snapping.
  await page.keyboard.down('Alt');
  await drag(page, [110, 230], [160, 233]);
  await page.keyboard.up('Alt');
  text = await saved(page);
  expect(text).toContain('<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="120,203,100,60" Fill="SteelBlue"/>');
  await expect(surface(page)).toHaveAttribute('data-selection', 'e5');
});

test('a drag with Ctrl held at its end leaves the original and writes a copy, one undo step', async ({ page }) => {
  await select(page, 60, 230, 'e5');
  await drag(page, [60, 230], [160, 330], { during: () => page.keyboard.down('Control') });
  await page.keyboard.up('Control');
  const text = await saved(page);
  expect(text).toContain('<Rectangle x:Name="box" AbsoluteLayout.LayoutBounds="20,200,100,60" Fill="SteelBlue"/>');
  expect(text).toContain(`        <Label x:Name="label" AbsoluteLayout.LayoutBounds="260,80,AutoSize,AutoSize" Text="Hello"/>
        <Rectangle x:Name="box1" AbsoluteLayout.LayoutBounds="120,300,100,60" Fill="SteelBlue"/>
    </AbsoluteLayout>`);
  // The copy is selected; it has a name of its own (box1).
  await expect(surface(page)).toHaveAttribute('data-selection', 'e8');

  // One Ctrl+Z takes the copy away.
  await page.keyboard.press('Control+Z');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect.poll(() => readFileSync(file, 'utf8')).toBe(VIEW);

  // Ctrl held from the press on the selected element: it is not taken out of the selection, the drag copies.
  await select(page, 300, 35, 'e4');
  await page.keyboard.down('Control');
  await drag(page, [300, 35], [300, 135]);
  await page.keyboard.up('Control');
  const twice = await saved(page);
  expect(twice).toContain('<Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" MaximumWidthRequest="120" Text="Limited"/>');
  // 100 units down, then snapped to the margin line 8 below the Grid's bottom (120).
  expect(twice).toContain('<Button x:Name="limited1" AbsoluteLayout.LayoutBounds="260,128,80,30" MaximumWidthRequest="120" Text="Limited"/>');
});

test('Space plus drag pans the view and selects nothing; so does the middle button', async ({ page }) => {
  await select(page, 450, 350, 'e1');
  const [x0, y0] = await scroll(page);
  await page.keyboard.down(' ');
  await expect(surface(page)).toHaveAttribute('data-space', 'true');
  await expect(page.locator('#overlay')).toHaveCSS('cursor', 'grab');
  await drag(page, [300, 300], [200, 250]);
  await page.keyboard.up(' ');
  const [x1, y1] = await scroll(page);
  expect([x1 - x0, y1 - y0]).toEqual([100, 50]);
  await expect(surface(page)).toHaveAttribute('data-selection', 'e1');

  // The middle button, over a control: it pans and the control is not selected.
  await drag(page, [300, 235], [350, 255], { button: 'middle' });
  const [x2, y2] = await scroll(page);
  expect([x2 - x1, y2 - y1]).toEqual([-50, -20]);
  await expect(surface(page)).toHaveAttribute('data-selection', 'e1');
  expect(readFileSync(file, 'utf8')).toBe(VIEW);
});

test('Space plus drag pans with the pointer over the surface when the zoom button kept the focus', async ({ page }) => {
  await page.locator('#zoom-in').click();
  await page.locator('#zoom-in').click();
  await expect(page.locator('#zoom-in')).toBeFocused();
  const zoom = await surface(page).getAttribute('data-zoom');
  const o = await origin(page);
  await page.mouse.move(o.x + 300, o.y + 300);
  const [x0, y0] = await scroll(page);
  await page.keyboard.down(' ');
  await expect(surface(page)).toHaveAttribute('data-space', 'true');
  await drag(page, [300, 300], [200, 250]);
  await page.keyboard.up(' ');
  const [x1, y1] = await scroll(page);
  expect(x1 - x0).toBeGreaterThan(0);
  expect(y1 - y0).toBeGreaterThan(0);
  // The button did not take the Space: the zoom is where it was.
  await expect(surface(page)).toHaveAttribute('data-zoom', zoom!);
  expect(readFileSync(file, 'utf8')).toBe(VIEW);
});

test('double-clicking a Button writes Clicked="limited_Clicked" and shows the handler in the code-behind', async ({ page }) => {
  await page.mouse.dblclick((await origin(page)).x + 300, (await origin(page)).y + 35);
  await expect(page.locator('body')).toHaveAttribute('data-last-handler', 'limited_Clicked');
  const code = page.locator('#source-dialog');
  await expect(code).toBeVisible();
  await expect(code.locator('.source-line.marked')).toContainText('private void limited_Clicked(');
  await code.locator('header button').click();
  expect(readFileSync(`${file}.cs`, 'utf8')).toContain('private void limited_Clicked(object sender, System.EventArgs e)');
  expect(await saved(page)).toContain('<Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" MaximumWidthRequest="120" Text="Limited" Clicked="limited_Clicked"/>');
});

// A double-click on a Label (no default event) writes nothing.
test('double-clicking a Label writes no handler', async ({ page }) => {
  await select(page, 275, 90, 'e7');
  await page.mouse.dblclick((await origin(page)).x + 275, (await origin(page)).y + 90);
  await expect(page.locator('#source-dialog')).toHaveCount(0);
  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).toBe(VIEW);
});

test('F2 on a Button edits its text in place: Enter writes Text, Escape leaves it unchanged; a Grid is refused', async ({ page }) => {
  await select(page, 300, 35, 'e4');
  await page.keyboard.press('F2');
  const box = page.locator('#text-edit');
  await expect(box).toBeVisible();
  await expect(box).toHaveValue('Limited');
  await expect(box).toBeFocused();
  // Over the Button's text, inside its bounds.
  const o = await origin(page);
  const b = (await box.boundingBox())!;
  expect(b.x - o.x).toBeGreaterThan(256);
  expect(b.y - o.y).toBeGreaterThan(16);
  expect(b.y - o.y).toBeLessThan(40);
  await box.fill('Changed');
  await page.keyboard.press('Enter');
  await expect(box).toHaveCount(0);
  expect(await saved(page)).toContain('<Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,80,30" MaximumWidthRequest="120" Text="Changed"/>');

  // A text that starts with a brace is text, not a markup extension: written with the attribute escape {}.
  await page.keyboard.press('F2');
  await box.fill('{Binding}');
  await page.keyboard.press('Enter');
  await expect(box).toHaveCount(0);
  expect(await saved(page)).toContain('Text="{}{Binding}"/>');
  await page.keyboard.press('F2');
  await expect(box).toHaveValue('{Binding}');
  await box.fill('Changed');
  await page.keyboard.press('Enter');
  await expect(box).toHaveCount(0);
  expect(await saved(page)).toContain('Text="Changed"/>');

  // Escape: nothing is written.
  await page.keyboard.press('F2');
  await expect(box).toHaveValue('Changed');
  await box.fill('Never');
  await page.keyboard.press('Escape');
  await expect(box).toHaveCount(0);
  // Escape in the box does not reach the surface (it would select the parent).
  await expect(surface(page)).toHaveAttribute('data-selection', 'e4');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');

  // The context menu's Edit Text on a Grid: refused with a message, no box.
  await click(page, 150, 90, { button: 'right' });
  await expect(surface(page)).toHaveAttribute('data-selection', 'e2');
  await item(page, 'Edit Text').click();
  await expect(page.locator('#status')).toHaveText('Grid has no text to edit on the surface.');
  await expect(box).toHaveCount(0);
});

test('a resize stops at MaximumWidthRequest', async ({ page }) => {
  await select(page, 300, 35, 'e4');
  // The right handle (340, 35) dragged 100 units: the Button stops at its MaximumWidthRequest of 120.
  await drag(page, [340, 35], [440, 35]);
  expect(await saved(page)).toContain('<Button x:Name="limited" AbsoluteLayout.LayoutBounds="260,20,120,30" MaximumWidthRequest="120" Text="Limited"/>');
});

const HEADERS = `<Shell x:Class="Sample.Views.PointerShell"
       xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
       xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
       xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
       xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
       mc:Ignorable="d" d:DesignWidth="600" d:DesignHeight="400">
    <TabBar>
        <ShellContent x:Name="one" Title="One">
            <ContentPage>
                <Label Text="One"/>
            </ContentPage>
        </ShellContent>
        <ShellContent x:Name="two" Title="Two">
            <ContentPage>
                <Label Text="Two"/>
            </ContentPage>
        </ShellContent>
    </TabBar>
</Shell>
`;

// M6: MAUI's headers are a Shell's (or a TabbedPage's) tabs; .NET MAUI has no Expander (WPF's half of this test).
test('double-clicking a Shell tab shows and selects it: no handler is created', async ({ page }) => {
  // Its own document: e1 TabBar with e2 "one" (shown) > e3 > e4 Label "One", and e5 "two" > e6 > e7 Label "Two".
  await server.stop();
  writeFileSync(file, HEADERS);
  server = await startServer(['--file', file]);
  await page.goto(server.url);
  await expect(surface(page)).toHaveAttribute('data-frames', /^[1-9]/);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
  await page.click('#tb-outline');
  await expect(page.locator('.outline-row[data-id="e4"]')).toHaveCount(1);
  await expect(page.locator('.outline-row[data-id="e7"]')).toHaveCount(0);

  // The second tab: the right half of the bottom tab bar of the 400 high Shell.
  const o = await origin(page);
  await page.mouse.dblclick(o.x + 450, o.y + 385);
  await expect(surface(page)).toHaveAttribute('data-selection', 'e5');
  await expect(page.locator('.outline-row[data-id="e7"]')).toHaveCount(1);
  await expect(page.locator('.outline-row[data-id="e4"]')).toHaveCount(0);
  await page.waitForTimeout(500);
  await expect(page.locator('body')).not.toHaveAttribute('data-last-handler', /.*/);
  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).toBe(HEADERS);
});
