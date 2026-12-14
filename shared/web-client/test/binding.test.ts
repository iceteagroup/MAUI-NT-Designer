// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { describe, expect, it } from 'vitest';
import { bindingProblem, formatBinding, parseBinding, parseExtension, resourceLabel } from '../src/binding';

describe('binding text', () => {
  it('writes the path first, then the source and the options that are set, as MAUI writes them', () => {
    expect(formatBinding({ path: 'Customer.FullName', source: { kind: 'dataContext' } })).toBe('{Binding Customer.FullName}');
    expect(formatBinding({ path: '', source: { kind: 'dataContext' } })).toBe('{Binding}');
    expect(formatBinding({ path: 'Text', source: { kind: 'element', name: 'box' }, mode: 'OneWay' })).toBe('{Binding Text, Source={x:Reference box}, Mode=OneWay}');
    expect(formatBinding({ path: 'Width', source: { kind: 'self' } })).toBe('{Binding Width, Source={RelativeSource Self}}');
    expect(formatBinding({ path: 'Title', source: { kind: 'ancestor', type: 'ContentPage', level: 2 } }))
      .toBe('{Binding Title, Source={RelativeSource AncestorType={x:Type ContentPage}, AncestorLevel=2}}');
    expect(formatBinding({ path: 'Name', source: { kind: 'resource', key: 'person' }, converter: 'upper' }))
      .toBe('{Binding Name, Source={StaticResource person}, Converter={StaticResource upper}}');
  });

  it('quotes values that would end or nest an argument, and escapes a format that starts with a brace', () => {
    expect(formatBinding({ path: 'Total', source: { kind: 'dataContext' }, stringFormat: '{0:N2} EUR', fallbackValue: 'n/a', targetNullValue: 'a, b' }))
      .toBe("{Binding Total, StringFormat='{}{0:N2} EUR', FallbackValue=n/a, TargetNullValue='a, b'}");
    expect(formatBinding({ path: 'Total', source: { kind: 'dataContext' }, stringFormat: 'C' })).toBe('{Binding Total, StringFormat=C}');
  });

  it('reads back what it writes, and the usual hand-written forms', () => {
    const specs = [
      { path: 'Customer.FullName', source: { kind: 'dataContext' as const } },
      { path: 'Text', source: { kind: 'element' as const, name: 'box' }, mode: 'TwoWay' },
      { path: 'Width', source: { kind: 'self' as const } },
      { path: 'Title', source: { kind: 'ancestor' as const, type: 'ContentPage', level: 2 } },
      { path: 'Total', source: { kind: 'dataContext' as const }, stringFormat: '{0:N2} EUR', fallbackValue: 'n/a', converter: 'money' },
    ];
    for (const spec of specs) expect(parseBinding(formatBinding(spec))).toEqual(spec);

    expect(parseBinding('{Binding Path=Name, Mode=OneWay}')).toEqual({ path: 'Name', source: { kind: 'dataContext' }, mode: 'OneWay' });
    expect(parseBinding('{Binding Source={RelativeSource FindAncestor, AncestorType={x:Type ContentPage}}, Path=Title}'))
      .toEqual({ path: 'Title', source: { kind: 'ancestor', type: 'ContentPage' } });
    expect(parseBinding('{Binding Source={RelativeSource AncestorType={x:Type local:Card}}}')?.source).toEqual({ kind: 'ancestor', type: 'local:Card' });
    expect(parseBinding('{Binding Text, Source={x:Reference Name=box}}')?.source).toEqual({ kind: 'element', name: 'box' });
    expect(parseBinding('{Binding Source={StaticResource person}}')).toEqual({ path: '', source: { kind: 'resource', key: 'person' } });
    // WPF's forms read too.
    expect(parseBinding('{Binding Text, ElementName=box}')?.source).toEqual({ kind: 'element', name: 'box' });
    expect(parseBinding('{Binding RelativeSource={RelativeSource Self}}')?.source).toEqual({ kind: 'self' });
    expect(parseBinding('{StaticResource brush}')).toBeUndefined();
    expect(parseBinding('Hello')).toBeUndefined();
    expect(parseBinding(undefined)).toBeUndefined();
  });

  it('reads and writes TemplatedParent (Phase 16q)', () => {
    const spec = { path: 'BackgroundColor', source: { kind: 'templatedParent' as const } };
    expect(parseBinding(formatBinding(spec))).toEqual(spec);
    expect(formatBinding(spec)).toBe('{Binding BackgroundColor, Source={RelativeSource TemplatedParent}}');
    // A hand-written Mode= form; it does not become Self.
    expect(parseBinding('{Binding Path=Width, Source={RelativeSource Mode=TemplatedParent}}')?.source).toEqual({ kind: 'templatedParent' });
  });

  it('splits markup extensions at the top level only', () => {
    expect(parseExtension("{Binding A, StringFormat='{}{0}, x', Converter={StaticResource c}}")).toEqual({
      name: 'Binding', positional: ['A'], named: [['StringFormat', '{}{0}, x'], ['Converter', '{StaticResource c}']],
    });
    expect(parseExtension('{}{0}')).toBeUndefined();
  });
});

describe('the document\'s prefixes', () => {
  it('are written in MAUI\'s and the XAML language\'s names', () => {
    const prefixes = { maui: 'maui', x: 'xaml' };
    expect(formatBinding({ path: 'Text', source: { kind: 'element', name: 'box' } }, prefixes)).toBe('{maui:Binding Text, Source={xaml:Reference box}}');
    expect(formatBinding({ path: 'Title', source: { kind: 'ancestor', type: 'ContentPage' } }, prefixes))
      .toBe('{maui:Binding Title, Source={maui:RelativeSource AncestorType={xaml:Type ContentPage}}}');
    expect(formatBinding({ path: 'Name', source: { kind: 'resource', key: 'person' }, converter: 'upper' }, prefixes))
      .toBe('{maui:Binding Name, Source={maui:StaticResource person}, Converter={maui:StaticResource upper}}');
    expect(formatBinding({ path: '', source: { kind: 'dataContext' } }, prefixes)).toBe('{maui:Binding}');
    expect(parseBinding('{maui:Binding Title, Source={maui:RelativeSource AncestorType={xaml:Type local:Card}}}')?.source).toEqual({ kind: 'ancestor', type: 'local:Card' });
    expect(parseBinding('{Binding Text, Source={xaml:Reference box}}')?.source).toEqual({ kind: 'element', name: 'box' });
  });
});

describe('what the binding editor does not model', () => {
  it('is written back as it was: other sources, inline converters and other arguments', () => {
    for (const text of [
      '{Binding Now, Source={x:Static local:Clock.Instance}}',
      '{Binding Count, Source={Binding Items}}',
      '{Binding Text, Converter={local:UpperConverter}}',
      '{Binding Text, Mode=TwoWay, UpdateSourceEventName=TextChanged, x:DataType=local:Person}',
      '{Binding Name, Source={DynamicResource person}}',
    ]) {
      expect(formatBinding(parseBinding(text)!)).toBe(text);
    }

    expect(parseBinding('{Binding Now, Source={x:Static local:Clock.Instance}}')?.source).toEqual({ kind: 'markup', text: '{x:Static local:Clock.Instance}' });
    expect(parseBinding('{Binding Source={StaticResource person}}')?.source).toEqual({ kind: 'resource', key: 'person' });
  });

  it('keeps backslashes and double quotes, as MAUI\'s markup parser reads them', () => {
    for (const stringFormat of ['{0:hh\\:mm}', 'C:\\temp', '5"', "it's"]) {
      const spec = { path: 'P', source: { kind: 'dataContext' as const }, stringFormat };
      expect(parseBinding(formatBinding(spec))).toEqual(spec);
    }

    expect(formatBinding({ path: 'P', source: { kind: 'dataContext' }, fallbackValue: 'C:\\temp' })).toBe("{Binding P, FallbackValue='C:\\\\temp'}");
    expect(formatBinding({ path: 'P', source: { kind: 'dataContext' }, fallbackValue: '5"' })).toBe("{Binding P, FallbackValue='5\"'}");
    expect(parseBinding('{Binding P, FallbackValue=a\\,b}')?.fallbackValue).toBe('a,b');
  });

  it('writes markup extensions in the parameter, fallback and null values back as extensions, and quoted text as text', () => {
    const text = '{Binding Price, ConverterParameter={StaticResource Threshold}, FallbackValue={x:Static local:Prices.None}, TargetNullValue={x:Null}}';
    const spec = parseBinding(text)!;
    expect(spec.converterParameter).toBe('{StaticResource Threshold}');
    expect(formatBinding(spec)).toBe(text);
    // Quoted text that starts with a brace stays text.
    const literal = "{Binding Price, ConverterParameter='{abc}', FallbackValue='{0}', TargetNullValue='{x:Null}', Tag='{t}'}";
    expect(parseBinding(literal)?.targetNullValue).toBe('{}{x:Null}');
    expect(formatBinding(parseBinding(literal)!)).toBe(literal);
    expect(formatBinding({ path: 'P', source: { kind: 'dataContext' }, converterParameter: '{}{abc}' })).toBe("{Binding P, ConverterParameter='{abc}'}");
    expect(formatBinding(parseBinding("{Binding P, Source='{s}'}")!)).toBe("{Binding P, Source='{s}'}");
  });

  it('quotes a path with a comma, as it was read', () => {
    const spec = parseBinding("{Binding Path='Items[a,b]', Mode=OneWay}")!;
    expect(spec.path).toBe('Items[a,b]');
    expect(formatBinding(spec)).toBe("{Binding 'Items[a,b]', Mode=OneWay}");
    expect(parseBinding(formatBinding(spec))).toEqual(spec);
    expect(formatBinding({ path: 'Items[0].Name', source: { kind: 'dataContext' } })).toBe('{Binding Items[0].Name}');
  });

  it('refuses an empty element name or resource key', () => {
    expect(bindingProblem({ path: 'Text', source: { kind: 'element', name: '' } })).toBeDefined();
    expect(bindingProblem({ path: 'Text', source: { kind: 'resource', key: ' ' } })).toBeDefined();
    expect(bindingProblem({ path: 'Text', source: { kind: 'element', name: 'box' } })).toBeUndefined();
  });
});

describe('resource suggestions (Phase 16g)', () => {
  it('name the file an application resource is defined in', () => {
    expect(resourceLabel({ typeName: 'UpperCaseConverter' })).toBe('UpperCaseConverter');
    expect(resourceLabel({ typeName: 'UpperCaseConverter', source: 'App.xaml' })).toBe('UpperCaseConverter (App.xaml)');
    expect(resourceLabel({ typeName: 'BoolToVisibility', source: 'Converters.xaml' })).toBe('BoolToVisibility (Converters.xaml)');
  });
});
