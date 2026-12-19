// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { describe, expect, it } from 'vitest';
import type { PropertyInfo } from '../../protocol-ts/src/protocol';
import { cssFontFamily, fontKind, fontSizeText, fontSummary } from '../src/fonteditor';
import { fontValues, readFont } from '../src/fontproperties';

function prop(name: string, displayValue?: string): PropertyInfo {
  return { name, category: 'Text', type: 'String', isReadOnly: false, valueSource: 'local', hasEditor: false, ...(displayValue !== undefined ? { displayValue } : {}) };
}

const regular = { family: 'OpenSansRegular', size: 14, weight: 400, italic: false, underline: false, strike: false };

describe('font editor', () => {
  it('sorts families into sans serif, serif and monospaced by name', () => {
    expect(fontKind('Segoe UI')).toBe('sans');
    expect(fontKind('Open Sans')).toBe('sans');
    expect(fontKind('Noto Sans Mono')).toBe('mono');
    expect(fontKind('Cascadia Code')).toBe('mono');
    expect(fontKind('Times New Roman')).toBe('serif');
    expect(fontKind('Source Serif 4')).toBe('serif');
  });

  it('draws a family in itself, then a generic family of its kind', () => {
    expect(cssFontFamily('Segoe UI')).toBe('"Segoe UI", sans-serif');
    expect(cssFontFamily('Consolas')).toBe('"Consolas", monospace');
  });

  it('shows sizes and summaries', () => {
    expect(fontSizeText(14)).toBe('14');
    expect(fontSizeText(14.25)).toBe('14.25');
    expect(fontSummary(regular, 'units')).toBe('OpenSansRegular · 14 units');
    expect(fontSummary({ ...regular, weight: 700, italic: true, underline: true }, 'units')).toBe('OpenSansRegular · 14 units · Bold · Italic · Underline');
  });
});

describe('font properties (MAUI)', () => {
  it('reads the element font', () => {
    expect(readFont([prop('FontFamily', 'Georgia'), prop('FontSize', '18'), prop('FontAttributes', 'Bold, Italic'), prop('TextDecorations', 'Underline, Strikethrough')]))
      .toEqual({ family: 'Georgia', size: 18, weight: 700, italic: true, underline: true, strike: true });
    expect(readFont([prop('FontFamily', 'OpenSansRegular'), prop('FontSize'), prop('FontAttributes', 'None')])).toEqual(regular);
  });

  it('writes only what a change touches, the defaults as no attribute', () => {
    expect(fontValues({ ...regular, family: 'Consolas' }, regular)).toEqual([{ name: 'FontFamily', text: 'Consolas' }]);
    expect(fontValues({ ...regular, size: 20 }, regular)).toEqual([{ name: 'FontSize', text: '20' }]);
    expect(fontValues({ ...regular, weight: 700 }, regular)).toEqual([{ name: 'FontAttributes', text: 'Bold' }]);
    expect(fontValues({ ...regular, weight: 700, italic: true }, { ...regular, weight: 700 })).toEqual([{ name: 'FontAttributes', text: 'Bold, Italic' }]);
    expect(fontValues(regular, { ...regular, italic: true })).toEqual([{ name: 'FontAttributes', text: undefined }]);
    expect(fontValues({ ...regular, underline: true, strike: true }, regular)).toEqual([{ name: 'TextDecorations', text: 'Underline, Strikethrough' }]);
  });
});
