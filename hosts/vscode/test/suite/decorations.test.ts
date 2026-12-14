// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import * as assert from 'node:assert/strict';
import { isView, rootElement, viewBadge } from '../../src/decorations';

// The XAML views the designer opens carry the MAUI NT badge in the Explorer; resources and the application do not.
describe('view badge', () => {
  it('reads the root element past the prolog and comments', () => {
    assert.equal(rootElement('<?xml version="1.0"?>\n<!-- <Page> -->\n<Window x:Class="A.B" xmlns="x">'), 'Window');
    assert.equal(rootElement('<local:Shell xmlns:local="clr-namespace:A"/>'), 'Shell');
    assert.equal(rootElement(''), undefined);
  });

  it('marks MAUI pages and views only', () => {
    const maui = 'xmlns="http://schemas.microsoft.com/dotnet/2021/maui"';
    assert.ok(isView(`<ContentPage ${maui}/>`));
    assert.ok(isView(`<ContentView ${maui}/>`));
    assert.ok(isView(`<Shell ${maui}/>`));
    assert.ok(!isView(`<Application ${maui}/>`));
    assert.ok(!isView(`<ResourceDictionary ${maui}/>`));
    // WPF and WinUI views belong to their own designers.
    assert.ok(!isView('<Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"/>'));
    assert.ok(!isView('<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"/>'));
  });

  it('is the MAUI NT diamond, not a letter', () => {
    assert.equal(viewBadge, '◈');
  });
});

// the Explorer nests a view's code-behind under its XAML, as WinForms NT nests a form's .Designer.cs.
describe('file nesting', () => {
  it('contributes the .xaml.cs pattern as a default', async () => {
    const { readFileSync } = await import('node:fs');
    const { join } = await import('node:path');
    const manifest = JSON.parse(readFileSync(join(__dirname, '..', '..', '..', 'package.json'), 'utf8'));
    const defaults = manifest.contributes.configurationDefaults;
    assert.equal(defaults['explorer.fileNesting.enabled'], true);
    assert.equal(defaults['explorer.fileNesting.patterns']['*.xaml'], '${capture}.xaml.cs');
  });
});
