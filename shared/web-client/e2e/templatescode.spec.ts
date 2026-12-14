// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 16q: Edit Additional Templates, the ContextMenu designer and the binding editor's Ancestor members, through
// the UI. The saved source is the spec.
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                WidthRequest="500" HeightRequest="400">
    <CollectionView x:Name="list" AbsoluteLayout.LayoutBounds="20,20,150,100"/>
    <Button x:Name="ok" Text="OK" AbsoluteLayout.LayoutBounds="250,20,80,24"/>
    <VerticalStackLayout x:Name="panel" AbsoluteLayout.LayoutBounds="20,200,200,AutoSize">
        <Entry x:Name="box" WidthRequest="120"/>
    </VerticalStackLayout>
</AbsoluteLayout>
`;
let server: RunningServer;
let file: string;

test.beforeEach(async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-16q-')), 'View.xaml');
  writeFileSync(file, VIEW);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1300, height: 820 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '5');
});

test.afterEach(async () => {
  await server?.stop();
});

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

async function rightClick(page: Page, x: number, y: number): Promise<void> {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + x, box.y + y, { button: 'right' });
  await expect(page.locator('.context-menu')).toBeVisible();
}

const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}$`) }) });

// e0 AbsoluteLayout, e1 CollectionView "list", e2 Button "ok", e3 VerticalStackLayout "panel", e4 Entry "box".
const IDS: Record<string, string> = { list: 'e1', ok: 'e2', box: 'e4' };

/** Selects an element through the document outline. */
async function select(page: Page, name: string): Promise<void> {
  if (await page.locator('#outline').isHidden()) await page.click('#tb-outline');
  await page.locator(`.outline-row[data-id="${IDS[name]}"]`).click();
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', IDS[name]!);
}

test('Edit Additional Templates: an items view\'s submenu writes the resource and enters the item template', async ({ page }) => {
  // A Button has no additional templates: the submenu is disabled.
  await rightClick(page, 290, 32);
  await expect(item(page, 'Edit Additional Templates')).toHaveAttribute('aria-disabled', 'true');
  await page.keyboard.press('Escape');

  // A CollectionView: Generated Items, Empty View, Header and Footer, each with the three commands.
  await rightClick(page, 90, 70);
  await item(page, 'Edit Additional Templates').hover();
  await expect(item(page, 'Edit Empty View (EmptyViewTemplate)')).toBeVisible();
  await expect(item(page, 'Edit Header (HeaderTemplate)')).toBeVisible();
  await expect(item(page, 'Edit Footer (FooterTemplate)')).toBeVisible();
  await item(page, 'Edit Generated Items (ItemTemplate)').hover();
  await expect(item(page, 'Edit Current')).toBeVisible();
  await expect(item(page, 'Edit a Copy…')).toBeVisible();
  await item(page, 'Create Empty…').click();
  await expect(page.locator('dialog.resource-dialog')).toBeVisible();
  await page.click('#resource-ok');

  // As Visual Studio does, the new DataTemplate is edited in place, on a sample item (the view has none).
  await expect(page.locator('#scope-bar')).toBeVisible();
  await expect(page.locator('#scope-control')).toHaveText('list (CollectionView)');
  await expect(page.locator('.outline-row', { hasText: 'Grid' })).toHaveCount(1);
  const text = await saved(page);
  expect(text).toContain('<DataTemplate x:Key="CollectionViewItemTemplate1">\n            <Grid/>\n        </DataTemplate>');
  expect(text).toContain('<CollectionView x:Name="list" AbsoluteLayout.LayoutBounds="20,20,150,100" ItemTemplate="{StaticResource CollectionViewItemTemplate1}"/>');
});

test('Edit Additional Templates: a ListView\'s ItemTemplate is a ViewCell, edited in place on a sample item', async ({ page }) => {
  await server.stop();
  writeFileSync(file, `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                WidthRequest="500" HeightRequest="400">
    <ListView x:Name="rows" AbsoluteLayout.LayoutBounds="20,20,150,100"/>
</AbsoluteLayout>
`);
  server = await startServer(['--file', file]);
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);

  // A ListView: Generated Items, Header and Footer (no Empty View), each with the three commands.
  await rightClick(page, 90, 70);
  await item(page, 'Edit Additional Templates').hover();
  await expect(item(page, 'Edit Header (HeaderTemplate)')).toBeVisible();
  await expect(item(page, 'Edit Footer (FooterTemplate)')).toBeVisible();
  await expect(item(page, 'Edit Empty View (EmptyViewTemplate)')).toHaveCount(0);
  await item(page, 'Edit Generated Items (ItemTemplate)').hover();
  await item(page, 'Create Empty…').click();
  await expect(page.locator('dialog.resource-dialog')).toBeVisible();
  await page.click('#resource-ok');

  // The cell's view (the Grid) is the template's part on the surface; the ViewCell has no view of its own.
  await expect(page.locator('#scope-bar')).toBeVisible();
  await expect(page.locator('#scope-control')).toHaveText('rows (ListView)');
  await expect(page.locator('.outline-row', { hasText: 'Grid' })).toHaveCount(1);
  const text = await saved(page);
  expect(text).toContain('<DataTemplate x:Key="ListViewItemTemplate1">\n            <ViewCell>\n                <Grid/>\n            </ViewCell>\n        </DataTemplate>');
  expect(text).toContain('<ListView x:Name="rows" AbsoluteLayout.LayoutBounds="20,20,150,100" ItemTemplate="{StaticResource ListViewItemTemplate1}"/>');
});

// MAUI's context menu is the attached FlyoutBase.ContextFlyout, a MenuFlyout: shown open on the surface by a stand-in.
test('a ContextFlyout added with "New" is shown open while its owner is selected, and gets items from the Items editor', async ({ page }) => {
  await select(page, 'ok');
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveText('ok (Button)');
  // FlyoutBase.ContextFlyout is in the Miscellaneous drawer: the search finds it.
  await page.fill('#prop-filter', 'contextflyout');
  const contextFlyout = page.locator('#prop-list > .prop-row[data-name="FlyoutBase.ContextFlyout"]');
  await contextFlyout.locator('.prop-new').click();
  await page.locator('.new-picker .new-type[data-type="MenuFlyout"]').click();
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" AbsoluteLayout.LayoutBounds="250,20,80,24">\n        <FlyoutBase.ContextFlyout>\n            <MenuFlyout/>\n        </FlyoutBase.ContextFlyout>\n    </Button>');

  // Its owner selected, the menu is on the surface: the outline lists it under the button.
  await expect(page.locator('.outline-row', { hasText: 'MenuFlyout' })).toHaveCount(1);
  await page.locator('.outline-row', { hasText: 'MenuFlyout' }).click();
  await page.fill('#prop-filter', '');

  // The Items editor of the MenuFlyout adds a MenuFlyoutItem.
  const items = page.locator('#prop-list > .prop-row[data-name="Items"]');
  await items.locator('.prop-editor').click();
  const frame = page.locator('#editor-frame');
  await expect(frame).toHaveAttribute('data-frames', /^[1-9]/);
  const box = (await frame.boundingBox())!;
  await page.mouse.click(box.x + 100, box.y + 20);
  await page.keyboard.type('Copy');
  await page.mouse.click(box.x + 264, box.y + 20);
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.click('#editor-close');
  expect(await saved(page)).toContain('<MenuFlyout>\n                <MenuFlyoutItem Text="Copy"/>\n            </MenuFlyout>');

  // The menu is still shown (the MenuFlyout is selected): its new item is on the surface and can be selected.
  const itemRow = page.locator('.outline-row', { hasText: 'MenuFlyoutItem' });
  await expect(itemRow).toHaveCount(1);
  await itemRow.click();
  await page.fill('#prop-filter', 'text');
  await expect(page.locator('#prop-list > .prop-row[data-name="Text"] input')).toHaveValue('Copy');

  // Another element selected: the menu closes, and its rows leave the outline.
  await select(page, 'list');
  await expect(itemRow).toHaveCount(0);
});

test('the binding editor lists the members of an ancestor type, and picking one writes the path', async ({ page }) => {
  await select(page, 'box');
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveText('box (Entry)');
  await page.locator('#prop-list > .prop-row[data-name="Text"] button.prop-source').click();
  await page.locator('.context-menu-item[data-command="binding"]').click();
  await expect(page.locator('#binding-dialog')).toBeVisible();

  await page.selectOption('#binding-source', 'ancestor');
  await page.fill('#binding-ancestor', 'VerticalStackLayout');
  await page.locator('#binding-ancestor').press('Tab');
  const member = page.locator('.binding-member[data-path="Spacing"]');
  await expect(member).toBeVisible();
  await expect(page.locator('#binding-where')).toContainText('VerticalStackLayout');
  await member.click();
  await expect(page.locator('#binding-path')).toHaveValue('Spacing');
  // MAUI writes the relative source as the binding's Source, with the type as x:Type.
  await expect(page.locator('#binding-preview')).toHaveText('{Binding Spacing, Source={RelativeSource AncestorType={x:Type VerticalStackLayout}}}');
  // The options are written too.
  await page.selectOption('#binding-mode', 'OneWay');
  await expect(page.locator('#binding-preview')).toHaveText('{Binding Spacing, Source={RelativeSource AncestorType={x:Type VerticalStackLayout}}, Mode=OneWay}');
  await page.click('#binding-ok');
  // Closed first: by design Ctrl+S does nothing while a modal dialog is open (its edit is applied as it closes).
  await expect(page.locator('#binding-dialog')).toHaveCount(0);
  expect(await saved(page)).toContain('<Entry x:Name="box" WidthRequest="120" Text="{Binding Spacing, Source={RelativeSource AncestorType={x:Type VerticalStackLayout}}, Mode=OneWay}"/>');
});
