// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { describe, expect, it } from 'vitest';
import { formatOnValue, parseOnValue } from '../src/onvalues';

describe('values per platform, idiom and theme (M1)', () => {
  it('reads the cases of OnPlatform, OnIdiom and AppThemeBinding', () => {
    expect(parseOnValue('{OnPlatform iOS=20, Android=10, Default=0}')).toEqual({ kind: 'OnPlatform', values: { iOS: '20', Android: '10', Default: '0' } });
    expect(parseOnValue('{OnIdiom 12, Phone=10}')).toEqual({ kind: 'OnIdiom', values: { Default: '12', Phone: '10' } });
    expect(parseOnValue('{AppThemeBinding Light={StaticResource White}, Dark=\'#1, 2\'}')).toEqual({ kind: 'AppThemeBinding', values: { Light: '{StaticResource White}', Dark: '#1, 2' } });
    expect(parseOnValue('{Binding Name}')).toBeUndefined();
    expect(parseOnValue('Red')).toBeUndefined();
  });

  it('writes the cases set, in order, quoting text that needs it', () => {
    expect(formatOnValue('OnPlatform', { Android: 'Droid', Default: 'OK', iOS: '' })).toBe('{OnPlatform Default=OK, Android=Droid}');
    expect(formatOnValue('AppThemeBinding', { Light: '{StaticResource White}', Dark: '10,5' })).toBe('{AppThemeBinding Light={StaticResource White}, Dark=\'10,5\'}');
    expect(formatOnValue('OnIdiom', { Phone: '' })).toBeUndefined();
    expect(formatOnValue('OnPlatform', { Default: 'A' }, 'maui:OnPlatform')).toBe('{maui:OnPlatform Default=A}');
  });

  it('round-trips', () => {
    const text = '{OnIdiom Default=12, Phone=10, Desktop=14}';
    const parsed = parseOnValue(text)!;
    expect(formatOnValue(parsed.kind, parsed.values)).toBe(text);
  });
});
