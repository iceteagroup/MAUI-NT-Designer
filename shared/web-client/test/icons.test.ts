// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { describe, expect, it } from 'vitest';
import { ICON_KEYS, MODERN_CONTROLS, iconBody, iconKey } from '../src/icons';

describe('icons', () => {
  it('has a built-in icon for every modern control MAUI NT\'s toolbox offers', () => {
    for (const name of MODERN_CONTROLS) {
      expect(iconKey(name), name).not.toBe('element');
    }

    // Each its own drawing (WrapLayout is WPF's WrapPanel).
    const own = MODERN_CONTROLS.filter(n => n !== 'WrapLayout').map(n => iconBody(iconKey(n)));
    expect(new Set(own).size).toBe(own.length);
  });

  it('draws one part of every icon in the product colour (class "a")', () => {
    for (const key of ICON_KEYS) {
      expect(iconBody(key), key).toContain('class="a"');
    }
  });

  it('gives an unknown type the generic element icon', () => {
    expect(iconKey('Vendor.Gauge')).toBe('element');
    expect(iconBody('no-such-icon')).toBe(iconBody('element'));
  });
});
