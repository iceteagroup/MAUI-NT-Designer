// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { execFileSync } from 'node:child_process';
import { copyFileSync, cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';
import { PNG } from 'pngjs';
import { startServer, type RunningServer } from './server';

// Phase 9c: the property grid's toolbar (categorized or alphabetical) and its editors by value type, in the designer
// page and in a separate property page (IDE tool window). The saved source is the spec.
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        WidthRequest="400" HeightRequest="300">
    <Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,AutoSize,AutoSize" WidthRequest="80" HeightRequest="24" Text="OK"/>
</AbsoluteLayout>
`;

/** The button's line as the view writes it, for the expected sources. */
const OK = '<Button x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,AutoSize,AutoSize" WidthRequest="80" HeightRequest="24" Text="OK"';

let server: RunningServer;
let file: string;

/** The Phase 16d tests of the vendor sample (samples/CustomControls) start their own server. */
const VENDOR = 'the vendor sample (Phase 16d)';

/** The tests of a document whose MAUI and XAML namespaces have other prefixes start their own server. */
const PREFIXED = 'a document with its own prefixes';

test.beforeEach(async ({ page }) => {
  if (test.info().titlePath.includes(VENDOR) || test.info().titlePath.includes(PREFIXED)) return;
  file = join(mkdtempSync(join(tmpdir(), 'designer-editors-')), 'View.xaml');
  writeFileSync(file, VIEW);
  server = await startServer(['--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '2');
  await page.click('#tb-outline');
  await page.locator('#outline .outline-row[data-id="e1"]').click();
  await page.click('#tb-properties');
  await expect(page.locator('#prop-target')).toHaveText('ok (Button)');
});

test.afterEach(async () => {
  await server?.stop();
});

const row = (scope: Page, name: string) => scope.locator(`.prop-row[data-name="${name}"]`);

async function saved(page: Page): Promise<string> {
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  return readFileSync(file, 'utf8');
}

test('the toolbar shows the properties by category or alphabetically', async ({ page }) => {
  // Icon buttons, named for assistive technology and in the tooltip.
  for (const [id, label, key] of [['prop-order-category', 'Categorized', 'categorized'], ['prop-order-name', 'Alphabetical', 'alphabetical'],
    ['prop-tab-properties', 'Properties', 'properties'], ['prop-tab-events', 'Events', 'events']] as const) {
    const button = page.locator(`#${id}`);
    await expect(button).toHaveAttribute('aria-label', label);
    await expect(button).toHaveAttribute('title', label);
    await expect(button.locator(`svg.tool-icon[data-icon="${key}"]`)).toHaveCount(1);
    expect((await button.textContent())!.trim()).toBe('');
  }

  await expect(page.locator('#prop-order-category')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#prop-list h3').first()).toBeVisible();
  await page.click('#prop-order-name');
  await expect(page.locator('#prop-list')).toHaveAttribute('data-order', 'name');
  await expect(page.locator('#prop-list h3')).toHaveCount(0);
  const names = await page.locator('#prop-list .prop-row').evaluateAll(rows => rows.map(r => (r as HTMLElement).dataset.name!));
  expect(names).toEqual([...names].sort((a, b) => a.localeCompare(b)));
  await page.click('#prop-order-category');
  await expect(page.locator('#prop-list h3').first()).toBeVisible();

  // No code-behind: the events tab says why it is empty.
  await page.click('#prop-tab-events');
  await expect(page.locator('.prop-note')).toContainText('x:Class');
});

test('check boxes, numbers, four-side boxes, text boxes and the colour pickers write the source', async ({ page }) => {
  // The rows the Layout and Text blocks take over are listed with Show all properties on (Phase 16d).
  await page.click('#prop-show-all');
  // Boolean: a check box.
  await expect(row(page, 'IsEnabled')).toHaveAttribute('data-editor', 'boolean');
  await row(page, 'IsEnabled').locator('input[type="checkbox"]').uncheck();
  await expect(row(page, 'IsEnabled')).toHaveAttribute('data-source', 'local');

  // Number: the arrow keys step (Shift: by 10).
  const width = page.locator('#prop-WidthRequest');
  await width.focus();
  await width.press('ArrowUp');
  await width.press('Shift+ArrowUp');
  await expect(page.locator('#prop-WidthRequest')).toHaveValue('91');

  // Thickness: the drop-down's side boxes, written at once in the shortest form, as its link moves them: one side, a
  // pair, then all four from a value. Its link labels stay on one line each.
  await row(page, 'Margin').locator('.prop-drop').click();
  const margin = row(page, 'Margin').locator('.thickness-editor');
  for (const link of await margin.locator('.thickness-link').all()) expect((await link.boundingBox())!.height).toBeLessThan(30);
  await margin.locator('.thickness-link[data-link="each"]').click();
  await margin.locator('.thickness-side[data-side="Left"]').fill('10');
  await margin.locator('.thickness-side[data-side="Left"]').press('Enter');
  await expect(page.locator('#prop-Margin')).toHaveValue('10,0,0,0');
  await margin.locator('.thickness-link[data-link="pairs"]').click();
  await margin.locator('.thickness-side[data-side="Top"]').fill('4');
  await margin.locator('.thickness-side[data-side="Top"]').press('Enter');
  await expect(page.locator('#prop-Margin')).toHaveValue('10,4,0,4');
  await margin.locator('.thickness-preset', { hasText: /^8$/ }).click();
  await expect(page.locator('#prop-Margin')).toHaveValue('8');
  await margin.press('Escape');
  await expect(margin).toHaveCount(0);

  // FontFamily: in MAUI a string (a font's alias), so a box taking any name, offering the machine's fonts, and the font
  // editor's "Aa".
  await expect(row(page, 'FontFamily')).toHaveAttribute('data-editor', 'font');
  await expect(row(page, 'FontFamily').locator('.prop-font-button')).toHaveText('Aa');
  await page.locator('#prop-FontFamily').fill('Consolas');
  await page.locator('#prop-FontFamily').press('Enter');

  // Brush: the picker's web colours, searched; a pick is written at once and the picker stays open.
  await row(page, 'Background').locator('.prop-swatch').click();
  const background = row(page, 'Background').locator('.cp');
  await background.locator('.cp-tab[data-tab="web"]').click();
  await background.locator('.cp-search').fill('crim');
  await background.locator('.cp-row[data-text="Crimson"]').click();
  await expect(row(page, 'Background').locator('.prop-swatch')).toHaveAttribute('style', /220, 20, 60/);
  await row(page, 'Background').locator('.prop-swatch').click();
  await expect(background).toHaveCount(0);

  // Color: a custom colour with alpha, typed in the hex box.
  await expect(row(page, 'TextColor')).toHaveAttribute('data-editor', 'color');
  await row(page, 'TextColor').locator('.prop-swatch').click();
  await row(page, 'TextColor').locator('.cp-hex-input').fill('80FF0000');
  await row(page, 'TextColor').locator('.cp-hex-input').press('Enter');
  await row(page, 'TextColor').locator('.prop-swatch').click();

  const text = await saved(page);
  expect(text).toContain('IsEnabled="False"');
  expect(text).toContain('WidthRequest="91"');
  expect(text).toContain('Margin="8"');
  expect(text).toContain('FontFamily="Consolas"');
  expect(text).toContain('Background="Crimson"');
  expect(text).toContain('TextColor="#80FF0000"');
});

test('LayoutFlags combines its flags and LayoutBounds edits its four parts (M3)', async ({ page }) => {
  await page.click('#prop-show-all');
  const flags = row(page, 'AbsoluteLayout.LayoutFlags');
  await expect(flags).toHaveAttribute('data-editor', 'flags');
  await flags.locator('input[data-flag="XProportional"]').check();
  await expect(row(page, 'AbsoluteLayout.LayoutFlags').locator('input[data-flag="XProportional"]')).toBeChecked();
  await row(page, 'AbsoluteLayout.LayoutFlags').locator('input[data-flag="WidthProportional"]').check();
  await expect(row(page, 'AbsoluteLayout.LayoutFlags').locator('input[data-flag="WidthProportional"]')).toBeChecked();
  await expect(row(page, 'AbsoluteLayout.LayoutFlags').locator('input[data-flag="XProportional"]')).toBeChecked();

  const bounds = row(page, 'AbsoluteLayout.LayoutBounds');
  await expect(bounds).toHaveAttribute('data-editor', 'bounds');
  await expect(bounds.locator('.prop-bounds-part')).toHaveCount(4);
  await bounds.locator('.prop-bounds-part').nth(0).fill('0.5');
  await bounds.locator('.prop-bounds-part').nth(2).fill('0.25');
  await bounds.locator('.prop-bounds-part').nth(2).press('Enter');

  const text = await saved(page);
  expect(text).toContain('AbsoluteLayout.LayoutFlags="XProportional, WidthProportional"');
  expect(text).toContain('AbsoluteLayout.LayoutBounds="0.5,20,0.25,AutoSize"');
});

test('the font editor writes the family, size, attributes and decorations in one step each', async ({ page }) => {
  // The Font row under the Text block shows the whole font and opens the editor.
  const fontRow = page.locator('.prop-category-editor[data-category="Text"] + .prop-font-row');
  await expect(fontRow.locator('.prop-font-text')).toContainText('units');
  await fontRow.locator('.prop-font-summary').click();
  const editor = page.locator('.font-editor');
  await expect(editor).toBeVisible();
  await expect(editor).toHaveAttribute('role', 'dialog');
  await expect(editor.locator('.font-preview')).toHaveValue('OK');
  // A text of several lines keeps them, in a higher box.
  await editor.locator('.font-preview').fill('Made to\nbe read');
  await expect(editor.locator('.font-preview')).toHaveValue('Made to\nbe read');
  await expect(editor.locator('.font-preview-box')).toHaveClass(/font-preview-lines/);
  // Bold and Italic are FontAttributes; a Button has no TextDecorations.
  await expect(editor.locator('.font-toggle-bold')).toHaveCount(1);
  await expect(editor.locator('.font-toggle-underline')).toHaveCount(0);
  await expect(editor.locator('select.font-weight')).toHaveCount(0);

  // The machine's fonts are listed; search, then Enter takes the first match.
  const families = await editor.locator('.font-family').evaluateAll(rows => rows.map(r => (r as HTMLElement).dataset.family!));
  expect(families.length).toBeGreaterThan(1);
  const family = families[families.length - 1]!;
  await editor.locator('.font-search').fill(family);
  await editor.locator('.font-search').press('Enter');
  await expect(editor.locator(`.font-family[data-family="${family}"]`).first()).toHaveAttribute('aria-selected', 'true');

  await editor.locator('.font-size-chip', { hasText: /^20$/ }).click();
  await editor.locator('.font-toggle-bold').click();
  await editor.locator('.font-toggle-italic').click();
  await expect(editor.locator('.font-summary')).toContainText(`${family} · 20 units · Bold · Italic`);
  await fontRow.locator('.prop-font-summary').click();
  await expect(editor).toHaveCount(0);
  await expect(page.locator('.prop-font-row .prop-font-text')).toContainText('20 units · Bold · Italic');
  let text = await saved(page);
  expect(text).toContain(`FontFamily="${family}"`);
  expect(text).toContain('FontSize="20"');
  expect(text).toContain('FontAttributes="Bold, Italic"');

  // Escape puts back the font it opened with: a property that was not set is not set again.
  await page.locator('.prop-font-row .prop-font-summary').click();
  await page.locator('.font-editor .font-toggle-bold').click();
  await page.locator('.font-editor .font-toggle-italic').click();
  await page.locator('.font-editor .font-size-chip', { hasText: /^32$/ }).click();
  await page.keyboard.press('Escape');
  await expect(page.locator('.font-editor')).toHaveCount(0);
  text = await saved(page).catch(() => readFileSync(file, 'utf8'));
  expect(text).toContain('FontSize="20"');
  expect(text).toContain('FontAttributes="Bold, Italic"');
});

test('the brush picker writes linear and radial gradients as property elements and edits them again', async ({ page }) => {
  const swatch = row(page, 'Background').locator('.prop-swatch');
  await swatch.click();
  const picker = row(page, 'Background').locator('.color-picker');
  // No brush, Solid, Linear, Radial and Brush Resources (Phase 16n).
  await expect(picker.locator('.brush-tab')).toHaveCount(5);
  await picker.locator('.brush-tab[data-kind="linear"]').click();
  await expect(picker).toHaveAttribute('data-kind', 'linear');
  await expect(picker.locator('.gradient-stop')).toHaveCount(2);

  // It starts from the current colour. Angle 0 (left to right), a third stop, then apply.
  await picker.locator('.gradient-angle').fill('0');
  await picker.locator('.gradient-stop[data-index="1"] .stop-color').evaluate((input: HTMLInputElement) => {
    input.value = '#0000ff';
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  await picker.locator('.gradient-add').click();
  await expect(picker.locator('.gradient-stop')).toHaveCount(3);
  await expect(picker.locator('.gradient-preview')).toHaveAttribute('style', /linear-gradient\(90deg/);
  await picker.locator('.gradient-apply').click();
  await expect(swatch).toHaveAttribute('data-gradient', 'linear');
  await expect(page.locator('#prop-Background')).toHaveAttribute('placeholder', 'Linear gradient');

  let text = await saved(page);
  expect(text).toContain(`${OK}>
        <Button.Background>
            <LinearGradientBrush StartPoint="0,0.5" EndPoint="1,0.5">
                <GradientStop Color="#FFFFFFFF" Offset="0"/>
                <GradientStop Color="#FFFFFFFF" Offset="0.5"/>
                <GradientStop Color="#0000FF" Offset="1"/>
            </LinearGradientBrush>
        </Button.Background>
    </Button>`);

  // Reopened, the picker edits the gradient; Radial keeps the stops.
  await swatch.click();
  await expect(row(page, 'Background').locator('.color-picker')).toHaveAttribute('data-kind', 'linear');
  await expect(row(page, 'Background').locator('.gradient-angle')).toHaveValue('0');
  await row(page, 'Background').locator('.brush-tab[data-kind="radial"]').click();
  await row(page, 'Background').locator('.gradient-stop[data-index="1"] .stop-remove').click();
  await row(page, 'Background').locator('.gradient-apply').click();
  await expect(swatch).toHaveAttribute('data-gradient', 'radial');
  text = await saved(page);
  expect(text).toContain('<RadialGradientBrush>\n                <GradientStop Color="#FFFFFFFF" Offset="0"/>\n                <GradientStop Color="#0000FF" Offset="1"/>\n            </RadialGradientBrush>');

  // A named colour replaces the gradient.
  await swatch.click();
  await row(page, 'Background').locator('.brush-tab[data-kind="solid"]').click();
  await row(page, 'Background').locator('.cp-tab[data-tab="web"]').click();
  await row(page, 'Background').locator('.cp-row[data-text="Gold"]').click();
  text = await saved(page);
  expect(text).toContain(`${OK} Background="Gold"/>`);
  expect(text).not.toContain('Button.Background');
});

test('the editors work the same in a separate property page', async ({ page }) => {
  const documentId = await page.locator('body').getAttribute('data-document-id');
  const url = new URL(server.url);
  url.searchParams.set('panel', 'properties');
  url.searchParams.set('document', documentId!);
  const properties = await page.context().newPage();
  await properties.setViewportSize({ width: 360, height: 800 });
  await properties.goto(url.toString());
  await expect(properties.locator('#prop-target')).toHaveText('ok (Button)');

  await row(properties, 'BorderColor').locator('.prop-swatch').click();
  await properties.locator('.cp-tab[data-tab="web"]').click();
  await properties.locator('.cp-row[data-text="SteelBlue"]').click();
  await row(properties, 'BorderColor').locator('.prop-swatch').click();
  // Padding is the Layout block's (Phase 16d): its row is listed with Show all properties.
  await properties.click('#prop-show-all');
  await properties.locator('.prop-row[data-name="Padding"] .prop-drop').click();
  await row(properties, 'Padding').locator('.thickness-link[data-link="all"]').click();
  await row(properties, 'Padding').locator('.thickness-side[data-side="Left"]').fill('2');
  await row(properties, 'Padding').locator('.thickness-side[data-side="Left"]').press('Enter');
  await row(properties, 'Padding').locator('.thickness-editor').press('Escape');

  const text = await saved(page);
  expect(text).toContain('BorderColor="SteelBlue"');
  expect(text).toContain('Padding="2"');
});

// ---------------------------------------------------------------- Phase 16n

test.describe(PREFIXED, () => {
  test('markup the grid writes takes the document\'s prefixes, which the server reports', async ({ page }) => {
    file = join(mkdtempSync(join(tmpdir(), 'designer-editors-')), 'View.xaml');
    writeFileSync(file, VIEW.replace('<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"', '<maui:AbsoluteLayout xmlns:maui="http://schemas.microsoft.com/dotnet/2021/maui"')
      .replace('</AbsoluteLayout>', '</maui:AbsoluteLayout>').replace('xmlns:x=', 'xmlns:xaml=').replace('<Button x:Name', '<maui:Button xaml:Name')
      .replace('AbsoluteLayout.LayoutBounds', 'maui:AbsoluteLayout.LayoutBounds'));
    server = await startServer(['--file', file]);
    await page.setViewportSize({ width: 1200, height: 800 });
    await page.goto(server.url);
    await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '2');
    await page.click('#tb-outline');
    await page.locator('#outline .outline-row[data-id="e1"]').click();
    await page.click('#tb-properties');
    await expect(page.locator('#prop-target')).toHaveText('ok (maui:Button)');
    await expect(page.locator('#prop-name')).toHaveValue('ok');

    await row(page, 'Background').locator('.prop-swatch').click();
    await row(page, 'Background').locator('.color-picker .brush-tab[data-kind="none"]').click();
    await expect(page.locator('#prop-Background')).toHaveValue('{xaml:Null}');
    expect(await saved(page)).toContain('Text="OK" Background="{xaml:Null}"/>');
  });
});

test('the brush editor: No brush writes {x:Null}, the eyedropper follows the browser', async ({ page }) => {
  const swatch = row(page, 'Background').locator('.prop-swatch');
  await swatch.click();
  const picker = row(page, 'Background').locator('.color-picker');
  await expect(picker.locator('.brush-tab')).toHaveText(['No brush', 'Solid', 'Linear', 'Radial', 'Brush Resources']);
  // The eyedropper is offered exactly where the browser has the EyeDropper API.
  const hasApi = await page.evaluate(() => 'EyeDropper' in window);
  await expect(picker.locator('.cp-eyedropper')).toHaveCount(hasApi ? 1 : 0);

  await picker.locator('.brush-tab[data-kind="none"]').click();
  await expect(row(page, 'Background').locator('.color-picker')).toHaveCount(0);
  await expect(page.locator('#prop-Background')).toHaveValue('{x:Null}');
  // {x:Null} is a local value.
  await expect(row(page, 'Background')).toHaveAttribute('data-source', 'local');
  expect(await saved(page)).toContain('Text="OK" Background="{x:Null}"/>');

  // Reopened on No brush.
  await swatch.click();
  await expect(row(page, 'Background').locator('.color-picker')).toHaveAttribute('data-kind', 'none');
});

test('the color picker: swatches, the Resources tab, Custom, recent colours, and Escape puts back what the property had', async ({ page }) => {
  const swatch = row(page, 'Background').locator('.prop-swatch');
  await swatch.click();
  const picker = row(page, 'Background').locator('.cp');
  await expect(picker.locator('.cp-tab')).toHaveText(['Swatches', 'Web', 'Resources', 'Custom']);
  await expect(picker.locator('.cp-palette .cp-chip')).toHaveCount(60);

  // A swatch is written as #RRGGBB and kept in the recent colours.
  const chip = picker.locator('.cp-palette .cp-chip').nth(14);
  const hex = (await chip.getAttribute('data-color'))!;
  await chip.click();
  await expect(page.locator('#prop-Background')).toHaveValue(hex);
  await expect(picker.locator('.cp-recent .cp-chip').first()).toHaveAttribute('data-color', `#FF${hex.slice(1)}`);

  // Resources: MAUI has no system colours; the document has no colour resources.
  await picker.locator('.cp-tab[data-tab="system"]').click();
  await expect(picker.locator('.cp-system-list .cp-none')).toHaveText('No colour resources in scope.');

  // Custom: RGB and the opacity slider.
  await picker.locator('.cp-tab[data-tab="custom"]').click();
  await picker.locator('.cp-channel input[aria-label="Red"]').fill('18');
  await picker.locator('.cp-channel input[aria-label="Red"]').press('Tab');
  const red = await page.locator('#prop-Background').inputValue();
  expect(red).toMatch(/^#12[0-9A-F]{4}$/);
  await picker.locator('.cp-alpha').evaluate((input: HTMLInputElement) => {
    input.value = '128';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  });
  await expect(page.locator('#prop-Background')).toHaveValue(`#80${red.slice(1)}`);
  await swatch.click();
  await expect(picker).toHaveCount(0);
  expect(await saved(page)).toContain(`Background="#80${red.slice(1)}"`);

  // Escape puts back the value the picker opened with.
  await swatch.click();
  await picker.locator('.cp-tab[data-tab="web"]').click();
  await picker.locator('.cp-row[data-text="Gold"]').click();
  await expect(page.locator('#prop-Background')).toHaveValue('Gold');
  await picker.locator('.cp-search').press('Escape');
  await expect(picker).toHaveCount(0);
  await expect(page.locator('#prop-Background')).toHaveValue(`#80${red.slice(1)}`);
});

test('the brush editor: Brush Resources says when no brush is in scope', async ({ page }) => {
  await row(page, 'Background').locator('.prop-swatch').click();
  await row(page, 'Background').locator('.brush-tab[data-kind="resources"]').click();
  await expect(row(page, 'Background').locator('.brush-resources .brush-resource-none')).toHaveText('No brushes in scope.');
});

// WPF-only: MAUI has no system brush resources (SystemColors) for Brush Resources to list.
test.fixme('the brush editor: Brush Resources lists the system brushes and writes DynamicResource to x:Static', async ({ page }) => {
  const swatch = row(page, 'Background').locator('.prop-swatch');
  await swatch.click();
  await row(page, 'Background').locator('.brush-tab[data-kind="resources"]').click();
  const resources = row(page, 'Background').locator('.brush-resources');
  await resources.locator('.brush-resource[data-key="SystemColors.HighlightBrushKey"]').click();
  await expect(page.locator('#prop-Background')).toHaveValue('{DynamicResource {x:Static SystemColors.HighlightBrushKey}}');
  expect(await saved(page)).toContain('Background="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"/>');

  // Reopened, Brush Resources is shown with the brush chosen.
  await swatch.click();
  await expect(row(page, 'Background').locator('.color-picker')).toHaveAttribute('data-kind', 'resources');
  await expect(row(page, 'Background').locator('.brush-resource[aria-selected="true"]')).toHaveAttribute('data-key', 'SystemColors.HighlightBrushKey');
});

// WPF-only: MAUI has no RenderTransform or LayoutTransform (the Transform editor's command is refused); a view's
// Rotation, Scale and Translation are rows of their own (the next test).
test.fixme('the Transform editor writes Visual Studio\'s TransformGroup, the centre point and flips', async ({ page }) => {
  await expect(row(page, 'RenderTransform')).toHaveAttribute('data-editor', 'transform');
  await expect(row(page, 'LayoutTransform')).toHaveAttribute('data-editor', 'transform');
  await row(page, 'RenderTransform').locator('.prop-transform-edit').click();
  const editor = row(page, 'RenderTransform').locator('.transform-editor');
  await expect(editor.locator('.transform-tab')).toHaveText(['Translate', 'Rotate', 'Scale', 'Skew', 'Center point', 'Flip']);
  await editor.locator('.transform-tab[data-tab="rotate"]').click();
  await editor.locator('input[data-name="RotateTransform.Angle"]').fill('45');
  await editor.locator('input[data-name="RotateTransform.Angle"]').press('Enter');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await editor.locator('.transform-tab[data-tab="translate"]').click();
  await editor.locator('input[data-name="TranslateTransform.X"]').fill('10');
  await editor.locator('input[data-name="TranslateTransform.X"]').press('Enter');
  await editor.locator('.transform-tab[data-tab="flip"]').click();
  await editor.locator('.transform-flip[data-axis="x"]').click();
  await editor.locator('.transform-tab[data-tab="center"]').click();
  await editor.locator('input[data-name="RenderTransformOrigin.X"]').fill('0.5');
  await editor.locator('input[data-name="RenderTransformOrigin.X"]').press('Enter');
  await editor.locator('input[data-name="RenderTransformOrigin.Y"]').fill('0.5');
  await editor.locator('input[data-name="RenderTransformOrigin.Y"]').press('Enter');
  await editor.locator('.transform-close').click();
  await expect(row(page, 'RenderTransform').locator('#prop-RenderTransform')).toHaveAttribute('placeholder', 'TransformGroup');
  await expect(row(page, 'RenderTransformOrigin').locator('input')).toHaveValue('0.5,0.5');
});

test('the Transform category\'s rows write Rotation, Scale, Translation and the anchor', async ({ page }) => {
  // No WPF transform objects: the rows are numbers, and none has the Transform editor.
  await expect(page.locator('.prop-row[data-editor="transform"]')).toHaveCount(0);
  const names = await page.locator('#prop-list h3[data-category="Transform"] ~ .prop-row').evaluateAll(rows => rows.map(r => (r as HTMLElement).dataset.name!));
  expect(names.slice(0, 10)).toEqual(['AnchorX', 'AnchorY', 'Rotation', 'RotationX', 'RotationY', 'Scale', 'ScaleX', 'ScaleY', 'TranslationX', 'TranslationY']);
  for (const [name, value] of [['Rotation', '45'], ['TranslationX', '10'], ['ScaleX', '-1'], ['AnchorX', '0.25'], ['AnchorY', '0.75']]) {
    await expect(row(page, name!)).toHaveAttribute('data-editor', 'number');
    await page.locator(`#prop-${name}`).fill(value!);
    await page.locator(`#prop-${name}`).press('Enter');
    await expect(row(page, name!)).toHaveAttribute('data-source', 'local');
  }

  expect(await saved(page)).toContain(`${OK} Rotation="45" TranslationX="10" ScaleX="-1" AnchorX="0.25" AnchorY="0.75"/>`);
});

test('Shadow offers a Shadow through "New", with its properties as sub-rows', async ({ page }) => {
  await expect(row(page, 'Shadow')).toHaveAttribute('data-editor', 'object');
  await row(page, 'Shadow').locator('.prop-new').click();
  await expect(page.locator('.new-picker .new-type').first()).toHaveAttribute('data-type', 'Shadow');
  await page.locator('.new-picker .new-filter').fill('shadow');
  await page.locator('.new-picker .new-type[data-type="Shadow"]').click();
  await expect(row(page, 'Shadow').locator('.prop-object')).toHaveText('Shadow');
  const sub = page.locator('.prop-subrows[data-owner="Shadow"]');
  await expect(sub.locator('.prop-row[data-name="Radius"] input')).toHaveValue('10');
  await sub.locator('.prop-row[data-name="Radius"] input').fill('8');
  await sub.locator('.prop-row[data-name="Radius"] input').press('Enter');
  await expect(page.locator('.prop-subrows[data-owner="Shadow"] .prop-row[data-name="Radius"]')).toHaveAttribute('data-source', 'local');
  expect(await saved(page)).toContain('<Button.Shadow>\n            <Shadow Radius="8"/>\n        </Button.Shadow>');

  // New again replaces it with a new one.
  await row(page, 'Shadow').locator('.prop-new').click();
  await page.locator('.new-picker .new-type[data-type="Shadow"]').click();
  await expect(row(page, 'Shadow').locator('.prop-object')).toHaveText('Shadow');
  await expect(page.locator('.prop-subrows[data-owner="Shadow"] .prop-row[data-name="Radius"]')).toHaveAttribute('data-source', 'default');
  const text = await saved(page);
  expect(text).toContain('<Button.Shadow>\n            <Shadow/>\n        </Button.Shadow>');
  expect(text).not.toContain('Radius="8"');

  // Reset removes the shadow.
  await row(page, 'Shadow').locator('.prop-reset').click();
  await expect(row(page, 'Shadow')).toHaveAttribute('data-source', 'default');
  expect(await saved(page)).toContain(`${OK}/>`);
});

// ---------------------------------------------------------------- Phase 16d

// The built-in Text category editor (MauiNT.Designer.Design.TextCategoryEditor): family box 8,8 180x24, size box
// 196,8 64x24, Bold 8,40 32x24, Italic 48,40 32x24; the block is 268x72.
async function textBlock(scope: Page) {
  const block = scope.locator('.prop-category-editor[data-category="Text"]');
  await expect(block).toBeVisible();
  const frame = block.locator('canvas.prop-surface-frame');
  await expect(frame).toHaveAttribute('data-frames', /^[1-9]/);
  await frame.scrollIntoViewIfNeeded();
  // Drawn at 268x72; a column narrower than that shows it scaled down, its aspect ratio kept (X3). s maps the block's
  // own units to the page.
  await expect.poll(async () => {
    const b = (await frame.boundingBox())!;
    return Math.round((b.height * 268) / b.width);
  }).toBe(72);
  const shown = (await frame.boundingBox())!;
  const s = shown.width / 268;
  expect(s).toBeLessThanOrEqual(1);
  const box = { ...shown, s };
  return { block, frame, box };
}

test('Ctrl+S saves while the focus is in a category block', async ({ page }) => {
  // The block's server-drawn editor took every key, Ctrl+S too, so the document was not saved.
  const { box } = await textBlock(page);
  await page.mouse.click(box.x + 228 * box.s, box.y + 20 * box.s);
  await page.keyboard.press('End');
  for (let i = 0; i < 6; i++) await page.keyboard.press('Backspace');
  await page.keyboard.type('22');
  await page.keyboard.press('Enter');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  await page.keyboard.press('Control+S');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'false');
  expect(readFileSync(file, 'utf8')).toContain('FontSize="22"');
});

test('the Text category block edits FontSize and FontAttributes', async ({ page }) => {
  // Above the Text category's properties, in category order, for one element; the Layout block too.
  await expect(page.locator('#prop-list h3[data-category="Text"] + .prop-category-editor[data-category="Text"]')).toHaveCount(1);
  await expect(page.locator('.prop-category-editor[data-category="Layout"]')).toBeVisible();
  await textBlock(page);

  // Show all is off by default: the rows the blocks take over are not listed (unless searched for); on, they are, and
  // the choice is remembered for the next Properties panel.
  await expect(page.locator('#prop-show-all')).toHaveAttribute('aria-pressed', 'false');
  for (const name of ['FontFamily', 'FontSize', 'FontAttributes', 'Margin', 'WidthRequest']) await expect(row(page, name)).toHaveCount(0);
  await page.click('#prop-show-all');
  await expect(page.locator('#prop-show-all')).toHaveAttribute('aria-pressed', 'true');
  await expect(row(page, 'FontSize')).toBeVisible();
  // Remembered for every Properties panel of the user: a separate property page (an IDE tool window) starts with it on.
  const url = new URL(server.url);
  url.searchParams.set('panel', 'properties');
  url.searchParams.set('document', (await page.locator('body').getAttribute('data-document-id'))!);
  const other = await page.context().newPage();
  await other.goto(url.toString());
  await expect(other.locator('#prop-target')).toHaveText('ok (Button)');
  await expect(other.locator('#prop-show-all')).toHaveAttribute('aria-pressed', 'true');
  await expect(row(other, 'FontSize')).toBeVisible();
  await other.close();
  await page.click('#prop-show-all');
  await expect(page.locator('#prop-show-all')).toHaveAttribute('aria-pressed', 'false');
  for (const name of ['FontFamily', 'FontSize', 'FontAttributes', 'Margin', 'WidthRequest']) await expect(row(page, name)).toHaveCount(0);
  await expect(row(page, 'CharacterSpacing')).toBeVisible();
  await page.fill('#prop-filter', 'fontsize');
  await expect(row(page, 'FontSize')).toBeVisible();
  await page.fill('#prop-filter', '');
  await expect(row(page, 'FontSize')).toHaveCount(0);

  // FontSize: click the size box, replace its text, Enter.
  const { box } = await textBlock(page);
  await page.mouse.click(box.x + 228 * box.s, box.y + 20 * box.s);
  await page.keyboard.press('End');
  for (let i = 0; i < 6; i++) await page.keyboard.press('Backspace');
  await page.keyboard.type('20');
  await page.keyboard.press('Enter');
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  // The block survives the grid's redraw (the same surface) and its editor was rebuilt: Bold writes FontAttributes.
  await page.mouse.click(box.x + 24 * box.s, box.y + 52 * box.s);
  await page.click('#prop-show-all');
  // FontAttributes is a [Flags] enumeration: a box for each flag (M3).
  await expect(row(page, 'FontAttributes').locator('input[data-flag="Bold"]')).toBeChecked();
  await expect(row(page, 'FontAttributes').locator('input[data-flag="Italic"]')).not.toBeChecked();
  await expect(row(page, 'FontSize').locator('input').first()).toHaveValue('20');
  await page.click('#prop-target');
  const text = await saved(page);
  expect(text).toContain(`${OK} FontSize="20" FontAttributes="Bold"/>`);

  // Category editors show in category order only, and for one element.
  await page.click('#prop-order-name');
  await expect(page.locator('.prop-category-editor')).toHaveCount(0);
  await page.click('#prop-order-category');
  await expect(page.locator('.prop-category-editor[data-category="Text"]')).toBeVisible();
});

test('the Text category block works in a separate property page', async ({ page }) => {
  const documentId = await page.locator('body').getAttribute('data-document-id');
  const url = new URL(server.url);
  url.searchParams.set('panel', 'properties');
  url.searchParams.set('document', documentId!);
  const properties = await page.context().newPage();
  await properties.setViewportSize({ width: 360, height: 800 });
  await properties.goto(url.toString());
  await expect(properties.locator('#prop-target')).toHaveText('ok (Button)');
  const { box } = await textBlock(properties);
  await properties.mouse.click(box.x + 64 * box.s, box.y + 52 * box.s);
  await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
  expect(await saved(page)).toContain('Text="OK" FontAttributes="Italic"/>');
});

// The blocks follow the designer's theme (seen in VS Code's dark theme: white boxes with black text in the dark
// Properties panel). Text block: family box 8,8 180x24 (its text near the left), empty space right of Italic (80..188, 40..64).
async function pixel(scope: Page, x: number, y: number): Promise<number[]> {
  const data = PNG.sync.read(await scope.screenshot({ clip: { x, y, width: 1, height: 1 } })).data;
  return [data[0]!, data[1]!, data[2]!];
}

const luminance = ([r, g, b]: number[]): number => 0.2126 * r! + 0.7152 * g! + 0.0722 * b!;

async function brightest(scope: Page, x: number, y: number, width: number, height: number): Promise<number> {
  const png = PNG.sync.read(await scope.screenshot({ clip: { x, y, width, height } }));
  let max = 0;
  for (let i = 0; i < png.data.length; i += 4) max = Math.max(max, luminance([png.data[i]!, png.data[i + 1]!, png.data[i + 2]!]));
  return max;
}

test('the Text category block follows the dark theme, and the theme changing', async ({ page }) => {
  const { frame } = await textBlock(page);
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(frame).toHaveAttribute('data-theme', 'dark');
  let { box } = await textBlock(page);
  // The block's background is the dark panel's, its boxes dark with light text.
  const panel = await page.locator('#properties').evaluate(e => getComputedStyle(e).backgroundColor);
  expect(panel).toBe('rgb(43, 43, 43)');
  await expect.poll(async () => pixel(page, box.x + 150 * box.s, box.y + 52 * box.s)).toEqual([43, 43, 43]);
  expect(luminance(await pixel(page, box.x + 180 * box.s, box.y + 20 * box.s))).toBeLessThan(80);
  expect(await brightest(page, box.x + 10 * box.s, box.y + 10 * box.s, 80 * box.s, 20 * box.s)).toBeGreaterThan(180);

  // The IDE turning light redraws the open block in light colours.
  await page.emulateMedia({ colorScheme: 'light' });
  await expect(frame).toHaveAttribute('data-theme', 'light');
  ({ box } = await textBlock(page));
  await expect.poll(async () => luminance(await pixel(page, box.x + 150 * box.s, box.y + 52 * box.s))).toBeGreaterThan(230);
  expect(luminance(await pixel(page, box.x + 180 * box.s, box.y + 20 * box.s))).toBeGreaterThan(230);
});

test('the Text category block opens dark in a dark separate property page', async ({ page }) => {
  const url = new URL(server.url);
  url.searchParams.set('panel', 'properties');
  url.searchParams.set('document', (await page.locator('body').getAttribute('data-document-id'))!);
  const properties = await page.context().newPage();
  await properties.emulateMedia({ colorScheme: 'dark' });
  await properties.setViewportSize({ width: 459, height: 800 });
  await properties.goto(url.toString());
  await expect(properties.locator('#prop-target')).toHaveText('ok (Button)');
  const { frame, box } = await textBlock(properties);
  await expect(frame).toHaveAttribute('data-theme', 'dark');
  const background = await properties.locator('body').evaluate(() => {
    const probe = document.createElement('span');
    probe.style.color = 'var(--chrome-background)';
    document.body.append(probe);
    const color = getComputedStyle(probe).color;
    probe.remove();
    return color.match(/\d+/g)!.map(Number);
  });
  expect(luminance(background)).toBeLessThan(60);
  expect(await pixel(properties, box.x + 150 * box.s, box.y + 52 * box.s)).toEqual(background);
  expect(luminance(await pixel(properties, box.x + 180 * box.s, box.y + 20 * box.s))).toBeLessThan(80);
  expect(await brightest(properties, box.x + 10 * box.s, box.y + 10 * box.s, 80 * box.s, 20 * box.s)).toBeGreaterThan(180);
});

test('a theme change while the Text block is opening reaches it', async ({ page }) => {
  // The property page's request to open the block is held until the theme has changed (light to dark): the editor
  // opens in the colours sent with it, and the block then catches up with the theme.
  let release: () => void = () => {};
  const held = new Promise<void>(resolve => (release = resolve));
  let seen: () => void = () => {};
  const opening = new Promise<void>(resolve => (seen = resolve));
  const properties = await page.context().newPage();
  await properties.routeWebSocket(/\/ws/, ws => {
    const server = ws.connectToServer();
    ws.onMessage(message => {
      if (typeof message === 'string' && message.includes('"property/openCategoryEditor"') && message.includes('"kind":"light"')) {
        seen();
        void held.then(() => server.send(message));
      } else {
        server.send(message);
      }
    });
    server.onMessage(message => ws.send(message));
  });
  await properties.emulateMedia({ colorScheme: 'light' });
  const url = new URL(server.url);
  url.searchParams.set('panel', 'properties');
  url.searchParams.set('document', (await page.locator('body').getAttribute('data-document-id'))!);
  await properties.goto(url.toString());
  await opening;
  await properties.emulateMedia({ colorScheme: 'dark' });
  await expect(properties.locator('html')).toHaveAttribute('data-theme', 'dark');
  release();
  const { frame } = await textBlock(properties);
  await expect(frame).toHaveAttribute('data-theme', 'dark');
  const { box } = await textBlock(properties);
  await expect.poll(async () => luminance(await pixel(properties, box.x + 150 * box.s, box.y + 52 * box.s))).toBeLessThan(60);
});

test.describe(VENDOR, () => {
  const repo = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
  const projectDir = join(repo, 'artifacts', 'test-projects', `e2e-editors-${process.pid}`);
  const project = join(projectDir, 'CustomControls.csproj');
  const BADGES = `<VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
            xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
            xmlns:local="clr-namespace:CustomControls;assembly=CustomControls"
            WidthRequest="300" HeightRequest="200" BackgroundColor="White">
    <local:Badge x:Name="badge" Level="2"/>
</VerticalStackLayout>
`;

  test.beforeAll(() => {
    // The build blocks: it gets more than the default 60 s.
    test.setTimeout(300_000);
    // A copy of samples/CustomControls, inside the repository, built once.
    rmSync(projectDir, { recursive: true, force: true });
    mkdirSync(projectDir, { recursive: true });
    cpSync(join(repo, 'samples', 'CustomControls'), projectDir, { recursive: true, filter: src => !/[\\/](bin|obj|artifacts)$/.test(src) });
    // The samples' build files (against the MAUI-NT checkout), as TestProjects.Copy writes them.
    for (const name of ['Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props']) {
      writeFileSync(join(projectDir, name), `<Project>\n  <Import Project="${join(repo, 'samples', name)}" />\n</Project>\n`);
    }
    copyFileSync(join(repo, 'samples', 'nuget.config'), join(projectDir, 'nuget.config'));
    execFileSync('dotnet', ['build', project, '-c', 'Debug', '-nologo', '-v:q'], { stdio: 'inherit' });
  });

  test.afterAll(() => {
    rmSync(projectDir, { recursive: true, force: true });
  });

  test.beforeEach(async ({ page }) => {
    test.setTimeout(120_000);
    file = join(projectDir, 'Badges.xaml');
    writeFileSync(file, BADGES);
    server = await startServer(['--project', project, '--file', file]);
    await page.setViewportSize({ width: 1200, height: 800 });
    await page.goto(server.url);
    await expect(page.locator('#outline-tree')).toHaveAttribute('data-nodes', '2');
    await page.click('#tb-outline');
    await page.locator('#outline .outline-row[data-id="e1"]').click();
    await page.click('#tb-properties');
    await expect(page.locator('#prop-target')).toHaveText('badge (local:Badge)');
  });

  // The sample's BadgeShapeEditor lives in its design assembly (samples/CustomControls/Design), built next to
  // CustomControls.dll and loaded by the surface host with the project.
  test('the extended editor of the sample opens from "…" and writes the source', async ({ page }) => {
    // Shape is in Miscellaneous: searching opens the drawer.
    await page.fill('#prop-filter', 'shape');
    const shape = row(page, 'Shape');
    const more = shape.locator('.prop-editor.prop-extended');
    await expect(more).toHaveText('…');
    await expect(more).toHaveAttribute('aria-expanded', 'false');
    await expect(shape.locator('.prop-editor')).toHaveCount(1);
    await more.click();
    await expect(row(page, 'Shape').locator('.prop-editor')).toHaveAttribute('aria-expanded', 'true');

    // Inline, below the row: a button per shape at 8,8, 80,8 and 152,8 (64x56); the block is 224x72.
    const dropDown = page.locator('.prop-row[data-name="Shape"] + .prop-extended-editor[data-name="Shape"]');
    await expect(dropDown).toBeVisible();
    const frame = dropDown.locator('canvas.prop-surface-frame');
    await expect(frame).toHaveAttribute('data-frames', /^[1-9]/);
    await frame.scrollIntoViewIfNeeded();
    const box = (await frame.boundingBox())!;
    expect([Math.round(box.width), Math.round(box.height)]).toEqual([224, 72]);
    await page.mouse.click(box.x + 112, box.y + 36);
    await expect(page.locator('body')).toHaveAttribute('data-dirty', 'true');
    await expect(row(page, 'Shape').locator('input, select').first()).toHaveValue('Square');
    // The drop-down stays open across the grid's redraw.
    await expect(dropDown).toBeVisible();
    await page.click('#prop-target');
    expect(await saved(page)).toContain('<local:Badge x:Name="badge" Level="2" Shape="Square"/>');

    // Pinned, it stays open for the next element that has the property; unpinned it closes.
    await dropDown.locator('.prop-extended-pin').click();
    await expect(dropDown.locator('.prop-extended-pin')).toHaveAttribute('aria-pressed', 'true');
    await page.locator('#outline .outline-row[data-id="e0"]').click();
    await expect(page.locator('.prop-extended-editor')).toHaveCount(0);
    await page.locator('#outline .outline-row[data-id="e1"]').click();
    await expect(page.locator('.prop-extended-editor[data-name="Shape"]')).toBeVisible();
    await page.locator('.prop-extended-editor .prop-extended-pin').click();
    await page.locator('#outline .outline-row[data-id="e0"]').click();
    await page.locator('#outline .outline-row[data-id="e1"]').click();
    await expect(page.locator('#prop-target')).toHaveText('badge (local:Badge)');
    await expect(page.locator('.prop-extended-editor')).toHaveCount(0);

    // Expand pops it out into the editor dialog, which writes the source too.
    await row(page, 'Shape').locator('.prop-editor').click();
    await page.locator('.prop-extended-editor .prop-extended-expand').click();
    await expect(page.locator('.prop-extended-editor')).toHaveCount(0);
    const dialogFrame = page.locator('#editor-dialog #editor-frame');
    await expect(dialogFrame).toHaveAttribute('data-frames', /^[1-9]/);
    const dialogBox = (await dialogFrame.boundingBox())!;
    await page.mouse.click(dialogBox.x + 184, dialogBox.y + 36);
    await expect(row(page, 'Shape').locator('input, select').first()).toHaveValue('Pill');
    await page.click('#editor-close');
    expect(await saved(page)).toContain('<local:Badge x:Name="badge" Level="2" Shape="Pill"/>');

    // The same in a separate property page (an IDE's Properties tool window).
    const url = new URL(server.url);
    url.searchParams.set('panel', 'properties');
    url.searchParams.set('document', (await page.locator('body').getAttribute('data-document-id'))!);
    const properties = await page.context().newPage();
    await properties.setViewportSize({ width: 360, height: 800 });
    await properties.goto(url.toString());
    await expect(properties.locator('#prop-target')).toHaveText('badge (local:Badge)');
    await properties.fill('#prop-filter', 'shape');
    await row(properties, 'Shape').locator('.prop-editor.prop-extended').click();
    const panelFrame = properties.locator('.prop-extended-editor[data-name="Shape"] canvas.prop-surface-frame');
    await expect(panelFrame).toHaveAttribute('data-frames', /^[1-9]/);
    await panelFrame.scrollIntoViewIfNeeded();
    const panelBox = (await panelFrame.boundingBox())!;
    await properties.mouse.click(panelBox.x + 40, panelBox.y + 36);
    await expect(row(properties, 'Shape').locator('input, select').first()).toHaveValue('Rounded');
    expect(await saved(page)).toContain('<local:Badge x:Name="badge" Level="2" Shape="Rounded"/>');
  });
});
