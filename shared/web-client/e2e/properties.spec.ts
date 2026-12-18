// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 7: the property grid and the events tab, driven through the UI; the saved files are the spec.
// e0 ContentView, e1 Grid, e2 Grid.ColumnDefinitions, e3 and e4 ColumnDefinition, e5 Button.
const VIEW = `<ContentView x:Class="Sample.Views.MainView"
             xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
             WidthRequest="400" HeightRequest="300">
    <Grid x:Name="grid">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="100"/>
            <ColumnDefinition/>
        </Grid.ColumnDefinitions>
        <Button x:Name="ok" Text="OK" WidthRequest="80" HeightRequest="24"/>
    </Grid>
</ContentView>
`;

const CODE = `using System;
using Microsoft.Maui.Controls;

namespace Sample.Views;

public partial class MainView : ContentView
{
    public MainView()
    {
        InitializeComponent();
    }
}
`;

let server: RunningServer;
let file: string;

test.beforeEach(async ({ page }) => {
  file = join(mkdtempSync(join(tmpdir(), 'designer-props-')), 'MainView.xaml');
  writeFileSync(file, VIEW);
  writeFileSync(`${file}.cs`, CODE);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 700 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
  // Select the button through the outline, then show the properties.
  await page.click('#tb-outline');
  await page.locator('.outline-row[data-id="e5"]').click();
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', 'e5');
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveText('ok (Button)');
  // The rows the Layout and Text blocks take over are listed with Show all properties on (Phase 16d).
  await page.click('#prop-show-all');
  await expect(page.locator('#prop-show-all')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('.prop-row[data-name="Margin"]')).toBeVisible();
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

async function type(page: Page, name: string, value: string): Promise<void> {
  // The row's main text box (a Thickness row also has four side boxes).
  const input = page.locator(`#prop-${name.replace(/\W/g, '-')}`);
  await input.fill(value);
  await input.press('Enter');
  await expect(page.locator(`.prop-row[data-name="${name}"]`)).toHaveAttribute('data-source', 'local');
}

test('Margin, layout options and Grid placement edited in the property grid write the source', async ({ page }) => {
  const width = page.locator('.prop-row[data-name="WidthRequest"]');
  await expect(width).toHaveAttribute('data-source', 'local');
  await expect(width.locator('input')).toHaveValue('80');
  await expect(page.locator('.prop-row[data-name="Grid.Column"]')).toHaveAttribute('data-source', 'default');

  await type(page, 'Margin', '10,5,0,0');
  await page.locator('.prop-row[data-name="HorizontalOptions"] select').selectOption('Start');
  await expect(page.locator('.prop-row[data-name="HorizontalOptions"]')).toHaveAttribute('data-source', 'local');
  await type(page, 'Grid.Column', '1');
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" WidthRequest="80" HeightRequest="24" Margin="10,5,0,0" HorizontalOptions="Start" Grid.Column="1"/>');

  // Reset removes the attribute.
  await page.locator('.prop-row[data-name="Margin"] .prop-reset').click();
  await expect(page.locator('.prop-row[data-name="Margin"]')).toHaveAttribute('data-source', 'default');
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" WidthRequest="80" HeightRequest="24" HorizontalOptions="Start" Grid.Column="1"/>');
});

test('an invalid value is refused and the source is unchanged', async ({ page }) => {
  const input = page.locator('.prop-row[data-name="WidthRequest"] input');
  await input.fill('wide');
  await input.press('Enter');
  await expect(page.locator('#status')).toHaveAttribute('data-state', 'error');
  await expect(page.locator('#status')).toContainText("'wide' is not a valid Double for WidthRequest");
  await expect(page.locator('.prop-row[data-name="WidthRequest"] input')).toHaveValue('80');
  expect(readFileSync(file, 'utf8')).toBe(VIEW);
});

test('Ctrl+S saves from a non-modal picker\'s text box, does nothing in a modal dialog, and never reaches the browser', async ({ page }) => {
  // Whether the page took each Ctrl+S (the browser's Save page otherwise).
  await page.evaluate(() => {
    const w = window as unknown as { saveKeys: boolean[] };
    w.saveKeys = [];
    window.addEventListener('keydown', e => {
      if (e.ctrlKey && e.key.toLowerCase() === 's') w.saveKeys.push(e.defaultPrevented);
    });
  });
  const saveKeys = () => page.evaluate(() => (window as unknown as { saveKeys: boolean[] }).saveKeys);
  const dirty = page.locator('body');

  // A non-modal dialog: the brush picker's filter box has the focus.
  await type(page, 'WidthRequest', '90');
  await expect(dirty).toHaveAttribute('data-dirty', 'true');
  await prop(page, 'Background').locator('.prop-swatch').click();
  await page.locator('.color-filter').focus();
  await page.keyboard.press('Control+S');
  await expect(dirty).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toContain('WidthRequest="90"');
  await page.keyboard.press('Escape');

  // A modal dialog: its edit is not applied yet, so nothing is saved.
  await type(page, 'HeightRequest', '30');
  await expect(dirty).toHaveAttribute('data-dirty', 'true');
  await menu(page, 'Background', 'custom');
  await expect(page.locator('#custom-expression')).toBeFocused();
  await page.keyboard.press('Control+S');
  await expect.poll(saveKeys).toHaveLength(2);
  await page.waitForTimeout(300);
  await expect(dirty).toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).not.toContain('HeightRequest="30"');
  await page.keyboard.press('Escape');
  await expect(page.locator('#custom-expression-dialog')).toHaveCount(0);
  expect(await saved(page)).toContain('HeightRequest="30"');
  expect(await saveKeys()).toEqual([true, true, true]);
});

test('the search box filters properties', async ({ page }) => {
  await page.fill('#prop-filter', 'options');
  await expect(page.locator('.prop-row[data-name="HorizontalOptions"]')).toBeVisible();
  await expect(page.locator('.prop-row[data-name="WidthRequest"]')).toHaveCount(0);
});

test('double-clicking an event creates the handler in the code-behind and wires it', async ({ page }) => {
  await page.click('#prop-tab-events');
  const clicked = page.locator('.event-row[data-name="Clicked"] input');
  await clicked.dblclick();
  await expect(page.locator('#properties')).toHaveAttribute('data-last-handler', /^ok_Clicked .*MainView\.xaml\.cs:13$/);
  // Standalone shows the code-behind read-only at the new handler (Phase 16q; an IDE host opens its editor there).
  const code = page.locator('#source-dialog');
  await expect(code).toBeVisible();
  await expect(code.locator('header span')).toHaveText(/MainView\.xaml\.cs$/);
  await expect(code.locator('.source-line.marked')).toHaveAttribute('data-line', '13');
  await expect(code.locator('.source-line.marked')).toContainText('private void ok_Clicked(');
  await code.locator('header button').click();
  await expect(code).toBeHidden();
  expect(readFileSync(`${file}.cs`, 'utf8')).toContain(`        InitializeComponent();
    }

    private void ok_Clicked(object sender, EventArgs e)
    {
    }
}
`);
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" WidthRequest="80" HeightRequest="24" Clicked="ok_Clicked"/>');
  await expect(clicked).toHaveValue('ok_Clicked');
});

test('F7 and View Code show the code-behind at its class (Phase 16q)', async ({ page }) => {
  await page.locator('#overlay').click({ position: { x: 300, y: 250 } });
  await page.keyboard.press('F7');
  const code = page.locator('#source-dialog');
  await expect(code).toBeVisible();
  await expect(code.locator('header span')).toHaveText(/MainView\.xaml\.cs$/);
  await expect(code.locator('.source-line.marked')).toHaveAttribute('data-line', '6');
  await expect(code.locator('.source-line.marked')).toContainText('public partial class MainView');
  await code.locator('header button').click();

  // The same from the surface's context menu.
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + 300, box.y + 250, { button: 'right' });
  await page.locator('.context-menu-item', { hasText: 'View Code' }).click();
  await expect(code).toBeVisible();
  await expect(code.locator('.source-line.marked')).toHaveAttribute('data-line', '6');
});

// ---------------------------------------------------------------- Phase 16n: the Properties window

// e0 ContentView, e1 ContentView.Resources, e2 SolidColorBrush, e3 Color, e4 Style, e5 Setter, e6 VerticalStackLayout,
// e7 Button, e8 Border.
const RICH = `<ContentView x:Class="Sample.Views.MainView"
             xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
             WidthRequest="400" HeightRequest="300">
    <ContentView.Resources>
        <SolidColorBrush x:Key="Accent" Color="Red"/>
        <Color x:Key="Highlight">Gold</Color>
        <Style TargetType="Button">
            <Setter Property="FontSize" Value="20"/>
        </Style>
    </ContentView.Resources>
    <VerticalStackLayout>
        <Button x:Name="ok" Text="OK" Background="{StaticResource Accent}"/>
        <Border x:Name="box" WidthRequest="50" HeightRequest="50"/>
    </VerticalStackLayout>
</ContentView>
`;

// The richer document, served by a new server; the element is selected and the properties shown.
async function openRich(page: Page, id = 'e7', xaml = RICH): Promise<void> {
  await server.stop();
  writeFileSync(file, xaml);
  server = await startServer(['--file', file]);
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', /^[1-9]/);
  await page.click('#tb-outline');
  await page.locator(`.outline-row[data-id="${id}"]`).click();
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', id);
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveAttribute('data-id', id);
  // A new server is a new origin: Show all properties starts off again (Phase 16d).
  await page.click('#prop-show-all');
  await expect(page.locator('.prop-row[data-name="WidthRequest"]')).toBeVisible();
}

const prop = (page: Page, name: string) => page.locator(`#prop-list > .prop-row[data-name="${name}"]`);

async function menu(page: Page, name: string, command: string, ...submenus: string[]): Promise<void> {
  await prop(page, name).locator('button.prop-source').click();
  for (const label of submenus) await page.locator('.context-menu-item', { hasText: label }).first().click();
  await page.locator(`.context-menu-item[data-command="${command}"]`).click();
}

test('the header shows the type and a Name box that writes x:Name; several elements show "Multiple elements"', async ({ page }) => {
  await expect(page.locator('#prop-type')).toHaveText('Button');
  await expect(page.locator('#prop-icon svg')).toHaveCount(1);
  await expect(page.locator('#prop-name')).toHaveValue('ok');
  // The name is the header's box, not a row.
  await expect(page.locator('.prop-row[data-name="Name"]')).toHaveCount(0);
  await page.locator('#prop-name').fill('save');
  await page.locator('#prop-name').press('Enter');
  await expect(page.locator('#prop-target')).toHaveText('save (Button)');
  expect(await saved(page)).toContain('<Button x:Name="save" Text="OK"');

  // Emptied, the name goes; a new name is written as x:Name, first.
  await page.locator('#prop-name').fill('');
  await page.locator('#prop-name').press('Enter');
  expect(await saved(page)).toContain('<Button Text="OK" WidthRequest="80" HeightRequest="24"/>');
  await page.locator('#prop-name').fill('again');
  await page.locator('#prop-name').press('Enter');
  expect(await saved(page)).toContain('<Button x:Name="again" Text="OK" WidthRequest="80" HeightRequest="24"/>');
  await page.locator('.outline-row[data-id="e1"]').click();
  await expect(page.locator('#prop-name')).toHaveValue('grid');

  // Several: no name, "Multiple elements", only the shared properties.
  await page.locator('.outline-row[data-id="e5"]').click({ modifiers: ['Control'] });
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', /e1/);
  await expect(page.locator('#prop-type')).toHaveText('Multiple elements');
  await expect(page.locator('#prop-name')).toBeDisabled();
  await expect(page.locator('#prop-name')).toHaveValue('');
});

test('arrange by source groups local values, resources, style and default ones', async ({ page }) => {
  await openRich(page);
  await page.click('#prop-order-source');
  await expect(page.locator('#prop-order-source')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#prop-order-source svg.tool-icon[data-icon="bysource"]')).toHaveCount(1);
  await expect(page.locator('#prop-list')).toHaveAttribute('data-order', 'source');
  const groups = await page.locator('#prop-list h3').evaluateAll(hs => hs.map(h => (h as HTMLElement).dataset.group));
  // Visual Studio's order; the button has no binding or other expression. MAUI has no property value inheritance:
  // the implicit Style's FontSize stands in for WPF's inherited one.
  expect(groups.filter(g => ['Local', 'Resource', 'Style', 'Default'].includes(g!))).toEqual(['Local', 'Resource', 'Style', 'Default']);
  await expect(prop(page, 'Text')).toHaveAttribute('data-group', 'Local');
  await expect(prop(page, 'Background')).toHaveAttribute('data-group', 'Resource');
  await expect(prop(page, 'FontSize')).toHaveAttribute('data-group', 'Style');
  await expect(prop(page, 'FontSize').locator('input')).toHaveValue('20');
  await expect(prop(page, 'WidthRequest')).toHaveAttribute('data-group', 'Default');
  // Each group's rows follow its heading.
  const order = await page.locator('#prop-list > h3, #prop-list > .prop-row').evaluateAll(els => els.map(e => (e as HTMLElement).dataset.group ?? ''));
  const headings = order.map((g, i) => [g, i] as const).filter((_, i) => order[i] !== '' && i === order.indexOf(order[i]!));
  expect(headings.map(([g]) => g)).toEqual(groups);
});

test('the Miscellaneous drawer is closed until opened, and searching opens it', async ({ page }) => {
  const drawer = page.locator('#prop-drawer');
  await expect(drawer).toHaveAttribute('aria-expanded', 'false');
  await expect(prop(page, 'ToolTipProperties.Text')).toHaveCount(0);
  await drawer.click();
  await expect(page.locator('#prop-drawer')).toHaveAttribute('aria-expanded', 'true');
  await expect(prop(page, 'ToolTipProperties.Text')).toBeVisible();
  await page.locator('#prop-drawer').click();
  await expect(prop(page, 'ToolTipProperties.Text')).toHaveCount(0);
  await page.fill('#prop-filter', 'tooltip');
  await expect(prop(page, 'ToolTipProperties.Text')).toBeVisible();
  // The attached properties every view has, Accessibility among the categories.
  await page.fill('#prop-filter', 'semantic');
  await expect(prop(page, 'SemanticProperties.Description')).toBeVisible();
  await expect(page.locator('#prop-list h3[data-category="Accessibility"]')).toHaveCount(1);
});

test('the marker menu: Custom Expression and Reset', async ({ page }) => {
  await openRich(page, 'e8');
  // Custom Expression: any markup extension.
  await menu(page, 'Stroke', 'custom');
  await page.locator('#custom-expression').fill('{x:Static Brush.Red}');
  await page.click('#custom-expression-ok');
  await expect(prop(page, 'Stroke')).toHaveAttribute('data-source', 'expression');
  expect(await saved(page)).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50" Stroke="{x:Static Brush.Red}"/>');

  // Reset.
  await menu(page, 'Stroke', 'reset');
  await expect(prop(page, 'Stroke')).toHaveAttribute('data-source', 'default');
  expect(await saved(page)).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50"/>');
});

test('the marker menu: values per platform, device idiom and theme (M1)', async ({ page }) => {
  await menu(page, 'Text', 'on:OnPlatform');
  const dialog = page.locator('#on-value-dialog');
  await expect(dialog).toHaveAttribute('data-kind', 'OnPlatform');
  // The local value starts as the default case.
  await expect(dialog.locator('.on-value-case[data-case="Default"]')).toHaveValue('OK');
  await dialog.locator('.on-value-case[data-case="Android"]').fill('Droid');
  await page.click('#on-value-ok');
  await expect(prop(page, 'Text')).toHaveAttribute('data-source', 'expression');
  expect(await saved(page)).toContain('Text="{OnPlatform Default=OK, Android=Droid}"');

  // Opened again, it shows the cases; the theme dialog writes AppThemeBinding.
  await menu(page, 'Text', 'on:OnPlatform');
  await expect(page.locator('#on-value-dialog .on-value-case[data-case="Android"]')).toHaveValue('Droid');
  await page.keyboard.press('Escape');
  await menu(page, 'TextColor', 'on:AppThemeBinding');
  await page.locator('#on-value-dialog .on-value-case[data-case="Light"]').fill('Black');
  await page.locator('#on-value-dialog .on-value-case[data-case="Dark"]').fill('White');
  await page.click('#on-value-ok');
  await expect(prop(page, 'TextColor')).toHaveAttribute('data-source', 'expression');
  expect(await saved(page)).toContain('TextColor="{AppThemeBinding Light=Black, Dark=White}"');
});

test('the marker menu: Local Resource writes StaticResource or DynamicResource', async ({ page }) => {
  await openRich(page, 'e8');
  await menu(page, 'Background', 'use:DynamicResource:Accent', 'Local Resource', 'DynamicResource');
  await expect(prop(page, 'Background')).toHaveAttribute('data-group', 'Resource');
  expect(await saved(page)).toContain('Background="{DynamicResource Accent}"');
  await menu(page, 'Background', 'use:StaticResource:Accent', 'Local Resource', 'StaticResource');
  expect(await saved(page)).toContain('Background="{StaticResource Accent}"');
  await menu(page, 'Background', 'reset');
  await expect(prop(page, 'Background')).toHaveAttribute('data-source', 'default');
  expect(await saved(page)).not.toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50" Background=');
});

// WPF-only: MAUI has no system resources (SystemColors and the like) for System Resource to offer.
test.fixme('the marker menu: System Resource writes DynamicResource to x:Static', async ({ page }) => {
  await openRich(page, 'e8');
  await menu(page, 'Stroke', 'system:SystemColors.ControlDarkBrushKey', 'System Resource');
  expect(await saved(page)).toContain('Stroke="{DynamicResource {x:Static SystemColors.ControlDarkBrushKey}}"');
  await expect(prop(page, 'Stroke')).toHaveAttribute('data-source', 'expression');
});

test('the marker menu: Convert to Local Value, Edit Resource and Go To Source', async ({ page }) => {
  await openRich(page);
  // Go To Source: the split view's XAML with the attribute selected.
  await menu(page, 'Background', 'source');
  await expect(page.locator('#xaml-pane')).toBeVisible();
  const selected = (): Promise<string> => page.locator('#xaml-text').evaluate((t: HTMLTextAreaElement) => t.value.slice(t.selectionStart, t.selectionEnd));
  await expect.poll(selected).toBe('Background="{StaticResource Accent}"');
  await expect(page.locator('#properties')).toHaveAttribute('data-last-location', '13:39');

  // Edit Resource: the resource's definition.
  await menu(page, 'Background', 'editresource');
  await expect.poll(selected).toBe('<SolidColorBrush x:Key="Accent" Color="Red"/>');

  // Convert to Local Value: the resource's current value, written as text.
  await menu(page, 'Background', 'tolocal');
  await expect(prop(page, 'Background')).toHaveAttribute('data-source', 'local');
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" Background="#FFFF0000"/>');

  // Not set in the XAML: Go To Source is disabled.
  await prop(page, 'WidthRequest').locator('button.prop-source').click();
  await expect(page.locator('.context-menu-item[data-command="source"]')).toHaveAttribute('aria-disabled', 'true');
  await page.keyboard.press('Escape');
});

// Phase 16n with 16f: Go To Source selects through the XAML pane's folds. e4 inner VerticalStackLayout, e5 Button.
const NESTED = `<ContentView x:Class="Sample.Views.MainView"
             xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
    <VerticalStackLayout>
        <Border x:Name="first">
            <Label Text="A"/>
        </Border>
        <VerticalStackLayout x:Name="inner">
            <Button x:Name="ok" Text="OK" Background="Red"/>
        </VerticalStackLayout>
    </VerticalStackLayout>
</ContentView>
`;

test('Go To Source on an element inside a folded parent opens the fold and selects the attribute', async ({ page }) => {
  await openRich(page, 'e5', NESTED);
  await expect(page.locator('#prop-target')).toHaveText('ok (Button)');
  const pane = page.locator('#xaml-pane');
  const text = page.locator('#xaml-text');
  const selected = (): Promise<string> => text.evaluate((t: HTMLTextAreaElement) => t.value.slice(t.selectionStart, t.selectionEnd));
  // The first Go To Source opens the split view (its toolbar button can be in the overflow with the panels open).
  await menu(page, 'Background', 'source');
  await expect(pane).toBeVisible();
  await expect.poll(selected).toBe('Background="Red"');

  // Fold the Border before the button (lines 5 to 7) and the VerticalStackLayout around it (lines 8 to 10).
  const line = (n: number) => page.locator(`.xaml-gutter [data-line="${n}"] .xaml-fold`);
  await line(5).click();
  await line(8).click();
  await expect(pane).toHaveAttribute('data-folds', '2');
  await expect(text).not.toHaveValue(/Background=/);
  // The caret in the pane can select another element: select the button again (the pane loses its selection).
  await page.locator('.outline-row[data-id="e1"]').click();
  // The grid shows the other element first, so the checks below cannot pass on the button's earlier rows.
  await expect(page.locator('#prop-target')).toHaveAttribute('data-id', 'e1');
  await page.locator('.outline-row[data-id="e5"]').click();
  await expect(page.locator('#prop-target')).toHaveText('ok (Button)');
  await expect(prop(page, 'Background')).toHaveAttribute('data-source', 'local');
  await expect(pane).toHaveAttribute('data-folds', '2');
  await expect.poll(selected).not.toBe('Background="Red"');

  // Go To Source again: the VerticalStackLayout opens, the Border's fold (which moves the offsets) stays, the attribute is selected.
  await menu(page, 'Background', 'source');
  await expect.poll(selected).toBe('Background="Red"');
  await expect(pane).toHaveAttribute('data-folds', '1');
  await expect(line(5)).toHaveAttribute('aria-expanded', 'false');
  await expect(text).not.toHaveValue(/<Label/);
  // Nothing was written.
  await expect(page.locator('body')).not.toHaveAttribute('data-dirty', 'true');
  expect(readFileSync(file, 'utf8')).toBe(NESTED);
});

test('with several elements, Reset acts on all of them', async ({ page }) => {
  await openRich(page);
  await type(page, 'Margin', '4');
  await page.locator('.outline-row[data-id="e8"]').click();
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', 'e8');
  await expect(page.locator('#prop-name')).toHaveValue('box');
  await type(page, 'Margin', '8');
  await page.locator('.outline-row[data-id="e7"]').click({ modifiers: ['Control'] });
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', /e7/);
  await expect(page.locator('#prop-type')).toHaveText('Multiple elements');
  expect(await saved(page)).toMatch(/<Button x:Name="ok" Text="OK" Background="\{StaticResource Accent\}" Margin="4"\/>\s*<Border x:Name="box" WidthRequest="50" HeightRequest="50" Margin="8"\/>/);

  // Binding is for one element.
  await prop(page, 'Margin').locator('button.prop-source').click();
  await expect(page.locator('.context-menu-item[data-command="binding"]')).toHaveAttribute('aria-disabled', 'true');
  await page.locator('.context-menu-item[data-command="reset"]').click();
  const text = await saved(page);
  expect(text).toContain('<Button x:Name="ok" Text="OK" Background="{StaticResource Accent}"/>');
  expect(text).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50"/>');
});

test('with several elements, the resource items act on all of them', async ({ page }) => {
  await openRich(page);
  await type(page, 'Margin', '4');
  await page.locator('.outline-row[data-id="e8"]').click();
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', 'e8');
  await expect(page.locator('#prop-name')).toHaveValue('box');
  await type(page, 'Margin', '8');
  await page.locator('.outline-row[data-id="e7"]').click({ modifiers: ['Control'] });
  await expect(page.locator('#prop-type')).toHaveText('Multiple elements');

  // A resource on both, then Reset on both.
  await menu(page, 'BackgroundColor', 'use:StaticResource:Highlight', 'Local Resource', 'StaticResource');
  let text = await saved(page);
  expect(text).toContain('<Button x:Name="ok" Text="OK" Background="{StaticResource Accent}" Margin="4" BackgroundColor="{StaticResource Highlight}"/>');
  expect(text).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50" Margin="8" BackgroundColor="{StaticResource Highlight}"/>');
  await menu(page, 'Margin', 'reset');
  text = await saved(page);
  expect(text).toContain('<Button x:Name="ok" Text="OK" Background="{StaticResource Accent}" BackgroundColor="{StaticResource Highlight}"/>');
  expect(text).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50" BackgroundColor="{StaticResource Highlight}"/>');
});

test('with several elements whose sources differ, Reset resets the one that sets the property', async ({ page }) => {
  await openRich(page);
  await type(page, 'Margin', '4');
  // Saved, so that the Reset below makes the document dirty again (without it, Reset brings back the saved text).
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" Background="{StaticResource Accent}" Margin="4"/>');
  await page.locator('.outline-row[data-id="e8"]').click({ modifiers: ['Control'] });
  await expect(page.locator('#prop-type')).toHaveText('Multiple elements');
  // One local value and one default: the row shows no common source, and Reset is still offered.
  await expect(prop(page, 'Margin')).toHaveAttribute('data-source', 'default');
  await expect(prop(page, 'Margin').locator('.prop-reset')).toHaveCount(1);
  await prop(page, 'Margin').locator('button.prop-source').click();
  await expect(page.locator('.context-menu-item[data-command="reset"]')).not.toHaveAttribute('aria-disabled', 'true');
  await page.locator('.context-menu-item[data-command="reset"]').click();
  const text = await saved(page);
  expect(text).toContain('<Button x:Name="ok" Text="OK" Background="{StaticResource Accent}"/>');
  expect(text).toContain('<Border x:Name="box" WidthRequest="50" HeightRequest="50"/>');
});

test('"New" writes a Shadow as a property element and shows its properties as sub-rows', async ({ page }) => {
  await prop(page, 'Shadow').locator('.prop-new').click();
  const types = page.locator('.new-picker .new-type');
  await expect(types.first()).toHaveAttribute('data-type', 'Shadow');
  await types.first().click();
  await expect(prop(page, 'Shadow').locator('.prop-subexpand')).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('.prop-subrows[data-owner="Shadow"] .prop-row[data-name="Radius"]')).toBeVisible();
  expect(await saved(page)).toContain('<Button x:Name="ok" Text="OK" WidthRequest="80" HeightRequest="24">\n            <Button.Shadow>\n                <Shadow/>\n            </Button.Shadow>\n        </Button>');

  // A sub-row writes the object's property.
  const radius = page.locator('.prop-subrows[data-owner="Shadow"] .prop-row[data-name="Radius"] input');
  await radius.fill('8');
  await radius.press('Enter');
  expect(await saved(page)).toContain('<Shadow Radius="8"/>');
  // Folded and unfolded.
  await prop(page, 'Shadow').locator('.prop-subexpand').click();
  await expect(page.locator('.prop-subrows')).toHaveCount(0);
});

test('the component combo under the toolbar lists the elements and selects one on the surface too', async ({ page }) => {
  const combo = page.locator('#prop-component');
  await expect(combo).toHaveValue('e5');
  const grid = await combo.locator('option', { hasText: /grid\s+Grid/ }).getAttribute('value');
  await combo.selectOption(grid!);
  await expect(page.locator('#surface')).toHaveAttribute('data-selection', grid!);
  await expect(page.locator('#prop-target')).toHaveText('grid (Grid)');
  // A selection made elsewhere shows in the combo.
  await page.locator('.outline-row[data-id="e5"]').click();
  await expect(combo).toHaveValue('e5');
});
