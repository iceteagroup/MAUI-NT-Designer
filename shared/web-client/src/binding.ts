// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { DEFAULT_PREFIXES, qualify, type XamlPrefixes } from './prefixes';

/**
 * Where a binding reads from (Phase 9d), as MAUI writes it: the binding context, another element
 * (`Source={x:Reference name}`), the element itself, the templated parent or an ancestor
 * (`Source={RelativeSource …}`), or a resource (`Source={StaticResource key}`).
 */
export type BindingSource =
  | { kind: 'dataContext' }
  | { kind: 'element'; name: string }
  | { kind: 'self' }
  /** `RelativeSource TemplatedParent`: the view whose ControlTemplate the element is in (Phase 16q). */
  | { kind: 'templatedParent' }
  | { kind: 'ancestor'; type: string; level?: number }
  | { kind: 'resource'; key: string; dynamic?: boolean }
  /** Any other source (`{x:Static …}`, a nested `{Binding …}`, a literal), written back as it was. */
  | { kind: 'markup'; text: string };

/** A `{Binding …}` as the binding editor edits it: the settings MAUI's Binding has. */
export interface BindingSpec {
  path: string;
  source: BindingSource;
  mode?: string;
  /** A resource key, written as `Converter={StaticResource key}`; markup (`{local:Upper}`) is written as it is. */
  converter?: string;
  /**
   * The parameter, fallback and null values: a markup extension (`{StaticResource key}`, `{x:Null}`) is written as it
   * is, other text as a literal; `{}` starts literal text that itself starts with a brace.
   */
  converterParameter?: string;
  stringFormat?: string;
  fallbackValue?: string;
  targetNullValue?: string;
  /** The named arguments the editor does not model (UpdateSourceEventName, x:DataType, …), written back as they were. */
  other?: [string, string][];
}

/** The named arguments the binding editor models; the others are kept in {@link BindingSpec.other}. */
const MODELLED = new Set(['Path', 'Source', 'ElementName', 'RelativeSource', 'Mode', 'Converter', 'ConverterParameter', 'StringFormat', 'FallbackValue', 'TargetNullValue']);

/** A markup extension's name without its prefix (`Binding` of `maui:Binding`). */
function localName(name: string): string {
  return name.slice(name.indexOf(':') + 1);
}

export const BINDING_MODES = ['TwoWay', 'OneWay', 'OneTime', 'OneWayToSource'] as const;

/** The parts of a markup extension: its name, positional and named arguments (nested extensions kept whole). */
export function parseExtension(text: string): { name: string; positional: string[]; named: [string, string][] } | undefined {
  const t = text.trim();
  if (t.length < 2 || t[0] !== '{' || t[t.length - 1] !== '}' || t.startsWith('{}')) return undefined;
  const body = t.slice(1, -1).trim();
  let i = 0;
  while (i < body.length && !/[\s,]/.test(body[i]!)) i++;
  const name = body.slice(0, i);
  const positional: string[] = [];
  const named: [string, string][] = [];
  for (const part of splitTopLevel(body.slice(i))) {
    const eq = topLevelEquals(part);
    if (eq < 0) positional.push(unquote(part));
    else named.push([part.slice(0, eq).trim(), namedValue(part.slice(eq + 1))]);
  }

  return { name, positional, named };
}

/** Reads a `{Binding …}` attribute value, or undefined when the value is not a binding. */
export function parseBinding(text: string | undefined): BindingSpec | undefined {
  const ext = text === undefined ? undefined : parseExtension(text);
  if (!ext || localName(ext.name) !== 'Binding') return undefined;
  const get = (key: string): string | undefined => ext.named.find(([k]) => k === key)?.[1];
  const spec: BindingSpec = { path: get('Path') ?? ext.positional[0] ?? '', source: { kind: 'dataContext' } };
  const element = get('ElementName');
  // MAUI writes the relative source as Source={RelativeSource …}; RelativeSource= is read too.
  const source = get('Source');
  const sourceExtension = source === undefined ? undefined : parseExtension(source);
  const sourceName = sourceExtension?.name.slice(sourceExtension.name.indexOf(':') + 1);
  const relative = get('RelativeSource') ?? (sourceName === 'RelativeSource' ? source : undefined);
  if (element !== undefined) {
    spec.source = { kind: 'element', name: element };
  } else if (sourceName === 'Reference') {
    spec.source = { kind: 'element', name: sourceExtension!.positional[0] ?? sourceExtension!.named.find(([k]) => k === 'Name')?.[1] ?? '' };
  } else if (relative !== undefined) {
    const r = parseExtension(relative);
    const mode = r?.named.find(([k]) => k === 'Mode')?.[1] ?? r?.positional[0];
    const type = r?.named.find(([k]) => k === 'AncestorType')?.[1];
    const level = r?.named.find(([k]) => k === 'AncestorLevel')?.[1];
    if (type !== undefined || mode === 'FindAncestor') {
      spec.source = { kind: 'ancestor', type: typeName(type ?? ''), ...(level !== undefined ? { level: Number(level) } : {}) };
    } else if (mode === 'TemplatedParent') {
      spec.source = { kind: 'templatedParent' };
    } else {
      spec.source = { kind: 'self' };
    }
  } else if (source !== undefined && (sourceName === 'StaticResource' || sourceName === 'DynamicResource')) {
    const key = sourceExtension!.positional[0] ?? sourceExtension!.named.find(([k]) => k === 'Key')?.[1] ?? '';
    spec.source = { kind: 'resource', key, ...(sourceName === 'DynamicResource' ? { dynamic: true } : {}) };
  } else if (source !== undefined) {
    spec.source = { kind: 'markup', text: source };
  }

  const optional = (key: string, value: string | undefined): void => {
    if (value !== undefined) (spec as unknown as Record<string, string>)[key] = value;
  };
  optional('mode', get('Mode'));
  // A {StaticResource key} converter is its key; inline markup ({local:Upper}) stays as written.
  const converter = get('Converter');
  const converterExtension = converter === undefined ? undefined : parseExtension(converter);
  if (converter !== undefined) spec.converter = converterExtension && localName(converterExtension.name) === 'StaticResource' ? converterExtension.positional[0] ?? converter : converter;
  optional('converterParameter', get('ConverterParameter'));
  optional('stringFormat', stripEscape(get('StringFormat')));
  optional('fallbackValue', get('FallbackValue'));
  optional('targetNullValue', get('TargetNullValue'));
  const other = ext.named.filter(([k]) => !MODELLED.has(k));
  if (other.length > 0) spec.other = other;
  return spec;
}

/**
 * Writes a binding as MAUI XAML: the path first (positional), then the source, then the options that are set, then the
 * named arguments the editor does not model. MAUI's and the XAML language's names take the document's prefixes.
 */
export function formatBinding(spec: BindingSpec, prefixes: XamlPrefixes = DEFAULT_PREFIXES): string {
  const m = (name: string): string => qualify(prefixes.maui, name);
  const x = (name: string): string => qualify(prefixes.x, name);
  const parts: string[] = [];
  const path = spec.path.trim();
  if (path !== '') parts.push(quote(path)); // quoted when it has a comma or quote (an indexer `Items[a,b]`)
  const s = spec.source;
  if (s.kind === 'element') parts.push(`Source={${x('Reference')} ${s.name}}`);
  else if (s.kind === 'self') parts.push(`Source={${m('RelativeSource')} Self}`);
  else if (s.kind === 'templatedParent') parts.push(`Source={${m('RelativeSource')} TemplatedParent}`);
  else if (s.kind === 'ancestor') parts.push(`Source={${m('RelativeSource')} AncestorType={${x('Type')} ${s.type}}${s.level && s.level > 1 ? `, AncestorLevel=${s.level}` : ''}}`);
  else if (s.kind === 'resource') parts.push(`Source={${m(s.dynamic ? 'DynamicResource' : 'StaticResource')} ${s.key}}`);
  else if (s.kind === 'markup') parts.push(`Source=${argument(s.text)}`);
  if (spec.mode) parts.push(`Mode=${spec.mode}`);
  if (spec.converter) parts.push(`Converter=${spec.converter.trim().startsWith('{') ? spec.converter : `{${m('StaticResource')} ${spec.converter}}`}`);
  if (spec.converterParameter) parts.push(`ConverterParameter=${argument(spec.converterParameter)}`);
  if (spec.stringFormat) parts.push(`StringFormat=${quote(spec.stringFormat.startsWith('{') ? `{}${spec.stringFormat}` : spec.stringFormat)}`);
  if (spec.fallbackValue) parts.push(`FallbackValue=${argument(spec.fallbackValue)}`);
  if (spec.targetNullValue) parts.push(`TargetNullValue=${argument(spec.targetNullValue)}`);
  for (const [key, value] of spec.other ?? []) parts.push(`${key}=${argument(value)}`);
  return parts.length === 0 ? `{${m('Binding')}}` : `{${m('Binding')} ${parts.join(', ')}}`;
}

/**
 * What keeps a binding from being written, or undefined: a source by element name or resource key, or an ancestor
 * type, left empty (`Source={x:Reference }` is no valid XAML).
 */
export function bindingProblem(spec: BindingSpec): string | undefined {
  const s = spec.source;
  if (s.kind === 'element' && s.name.trim() === '') return 'Choose the element to bind to.';
  if (s.kind === 'resource' && s.key.trim() === '') return 'Type the key of the resource to bind to.';
  if (s.kind === 'ancestor' && s.type.trim() === '') return 'Type the ancestor type to bind to.';
  return undefined;
}

// A value with characters that end, nest or escape an argument (MAUI's markup parser reads ' and " as quotes and \ as
// an escape anywhere in a value) is written in single quotes, with \ and ' escaped.
function quote(value: string): string {
  return /[,{}=\s'"\\]/.test(value) ? `'${value.replace(/\\/g, '\\\\').replace(/'/g, "\\'")}'` : value;
}

// A value of a named argument: a markup extension (`{StaticResource key}`, `{x:Null}`) is written as it is, other text
// quoted where needed. Text that starts with a brace is marked by a `{}` prefix (see namedValue) and written quoted.
function argument(value: string): string {
  if (value.startsWith('{}')) return quote(value.slice(2));
  return value.trim().startsWith('{') ? value : quote(value);
}

// A named argument's value as read: quoted text that starts with a brace keeps the `{}` mark of literal text, so that
// it is not written back as a nested markup extension.
function namedValue(raw: string): string {
  const v = unquote(raw);
  return !raw.trim().startsWith('{') && v.startsWith('{') && !v.startsWith('{}') ? `{}${v}` : v;
}

// A value as MAUI's markup parser reads it: quotes anywhere delimit literal text, \ escapes the next character. A
// nested markup extension is kept whole.
function unquote(value: string): string {
  const v = value.trim();
  if (v.startsWith('{')) return v;
  let out = '';
  let quoteChar = '';
  for (let i = 0; i < v.length; i++) {
    const c = v[i]!;
    if (quoteChar ? c === quoteChar : c === "'" || c === '"') {
      quoteChar = quoteChar ? '' : c;
      continue;
    }

    if (c === '\\' && i + 1 < v.length) {
      out += v[++i];
      continue;
    }

    out += c;
  }

  return out;
}

function stripEscape(value: string | undefined): string | undefined {
  return value?.startsWith('{}') ? value.slice(2) : value;
}

// {x:Type Window} or Window
function typeName(value: string): string {
  const ext = parseExtension(value);
  return ext ? (ext.positional[0] ?? ext.named.find(([k]) => k === 'TypeName')?.[1] ?? value) : value;
}

function splitTopLevel(text: string): string[] {
  const parts: string[] = [];
  let depth = 0;
  let quoteChar = '';
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i]!;
    if (quoteChar) {
      if (c === '\\') i++;
      else if (c === quoteChar) quoteChar = '';
      continue;
    }

    if (c === '\\') i++;
    else if (c === "'" || c === '"') quoteChar = c;
    else if (c === '{') depth++;
    else if (c === '}') depth--;
    else if (c === ',' && depth === 0) {
      const piece = text.slice(start, i).trim();
      if (piece) parts.push(piece);
      start = i + 1;
    }
  }

  const last = text.slice(start).trim();
  if (last) parts.push(last);
  return parts;
}

function topLevelEquals(part: string): number {
  let depth = 0;
  for (let i = 0; i < part.length; i++) {
    const c = part[i];
    if (c === '\\') i++;
    else if (c === '{') depth++;
    else if (c === '}') depth--;
    else if (c === "'" || c === '"') return -1;
    else if (c === '=' && depth === 0) return i;
  }

  return -1;
}

/**
 * The label of a resource in the binding editor's suggestions: its type, and the file it is defined in when that is not
 * this document (App.xaml or a dictionary merged into it, Phase 16g).
 */
export function resourceLabel(resource: { typeName: string; source?: string }): string {
  return resource.source ? `${resource.typeName} (${resource.source})` : resource.typeName;
}
