// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

/**
 * M1: values that differ by platform, device idiom or app theme — {OnPlatform}, {OnIdiom} and {AppThemeBinding} —
 * read into their cases and written back, for the property grid's dialog (instead of typing the markup).
 */

export type OnKind = 'OnPlatform' | 'OnIdiom' | 'AppThemeBinding';

/** The cases each markup extension has, in the order the dialog shows them. */
export const ON_CASES: Readonly<Record<OnKind, readonly string[]>> = {
  OnPlatform: ['Default', 'Android', 'iOS', 'MacCatalyst', 'WinUI', 'Tizen'],
  OnIdiom: ['Default', 'Phone', 'Tablet', 'Desktop', 'TV', 'Watch'],
  AppThemeBinding: ['Default', 'Light', 'Dark'],
};

/** The dialog's title for each kind. */
export const ON_TITLES: Readonly<Record<OnKind, string>> = {
  OnPlatform: 'Value per Platform',
  OnIdiom: 'Value per Device Idiom',
  AppThemeBinding: 'Value per Light/Dark Theme',
};

export interface OnValue {
  kind: OnKind;
  /** The cases set, by name (Default for a positional first value). */
  values: Record<string, string>;
}

// The top-level comma-separated parts of a markup extension's arguments: commas inside braces or quotes do not split.
function splitArguments(text: string): string[] {
  const parts: string[] = [];
  let depth = 0;
  let quote: string | undefined;
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i]!;
    if (quote !== undefined) {
      if (c === quote) quote = undefined;
    } else if (c === '\'' || c === '"') {
      quote = c;
    } else if (c === '{') {
      depth++;
    } else if (c === '}') {
      depth--;
    } else if (c === ',' && depth === 0) {
      parts.push(text.slice(start, i));
      start = i + 1;
    }
  }

  parts.push(text.slice(start));
  return parts.map(p => p.trim()).filter(p => p !== '');
}

function unquote(text: string): string {
  const t = text.trim();
  return t.length >= 2 && (t[0] === '\'' || t[0] === '"') && t[t.length - 1] === t[0] ? t.slice(1, -1) : t;
}

/** The kind and cases of an {OnPlatform}, {OnIdiom} or {AppThemeBinding} value; undefined for anything else. */
export function parseOnValue(text: string | null | undefined): OnValue | undefined {
  const m = /^\{\s*(?:\w+:)?(OnPlatform|OnIdiom|AppThemeBinding)\b([\s\S]*)\}$/.exec((text ?? '').trim());
  if (!m) return undefined;
  const kind = m[1] as OnKind;
  const values: Record<string, string> = {};
  splitArguments(m[2]!).forEach((part, i) => {
    const eq = /^([A-Za-z]\w*)\s*=\s*([\s\S]*)$/.exec(part);
    if (eq && !part.startsWith('{')) {
      const name = ON_CASES[kind].find(c => c.toLowerCase() === eq[1]!.toLowerCase()) ?? eq[1]!;
      values[name] = unquote(eq[2]!);
    } else if (i === 0) {
      values.Default = unquote(part);
    }
  });
  return { kind, values };
}

// A case's value as markup writes it: a markup extension as it is; text with a comma, equals sign or brace quoted.
function written(value: string): string {
  const v = value.trim();
  if (v.startsWith('{') && v.endsWith('}')) return v;
  return /[,={}]/.test(v) ? `'${v.replace(/'/g, '\\\'')}'` : v;
}

/** The markup of the cases set (empty ones left out), or undefined when none is. */
export function formatOnValue(kind: OnKind, values: Record<string, string>, qualified: string = kind): string | undefined {
  const set = ON_CASES[kind].filter(c => (values[c] ?? '').trim() !== '');
  const extra = Object.keys(values).filter(k => !ON_CASES[kind].includes(k) && (values[k] ?? '').trim() !== '');
  if (set.length + extra.length === 0) return undefined;
  return `{${qualified} ${[...set, ...extra].map(c => `${c}=${written(values[c]!)}`).join(', ')}}`;
}

/**
 * The dialog: a box per case, filled from <paramref name="current"/> when it is of the same kind; resolves with the
 * markup to write, null to clear the property (no case set), or undefined when cancelled.
 */
export function askOnValue(kind: OnKind, property: string, current: string | null | undefined, qualified: string = kind): Promise<string | null | undefined> {
  const parsed = parseOnValue(current);
  const values: Record<string, string> = parsed?.kind === kind ? { ...parsed.values } : {};
  if (parsed === undefined && current && !current.trim().startsWith('{')) values.Default = current;
  return new Promise(resolve => {
    const dialog = document.createElement('dialog');
    dialog.className = 'resource-dialog on-value-dialog';
    dialog.id = 'on-value-dialog';
    dialog.dataset.kind = kind;
    dialog.setAttribute('aria-label', `${ON_TITLES[kind]}: ${property}`);
    const form = document.createElement('form');
    form.method = 'dialog';
    const heading = document.createElement('h2');
    heading.textContent = `${ON_TITLES[kind]}: ${property}`;
    const grid = document.createElement('div');
    grid.className = 'on-value-cases';
    const boxes = new Map<string, HTMLInputElement>();
    for (const name of ON_CASES[kind]) {
      const label = document.createElement('label');
      label.textContent = name;
      const box = document.createElement('input');
      box.type = 'text';
      box.className = 'on-value-case';
      box.dataset.case = name;
      box.value = values[name] ?? '';
      box.spellcheck = false;
      box.autocomplete = 'off';
      box.placeholder = name === 'Default' ? '(the other cases)' : '(Default)';
      label.append(box);
      grid.append(label);
      boxes.set(name, box);
    }

    const buttons = document.createElement('div');
    buttons.className = 'resource-buttons';
    const ok = document.createElement('button');
    ok.type = 'submit';
    ok.value = 'ok';
    ok.id = 'on-value-ok';
    ok.textContent = 'OK';
    const cancel = document.createElement('button');
    cancel.type = 'submit';
    cancel.value = 'cancel';
    cancel.textContent = 'Cancel';
    buttons.append(ok, cancel);
    form.append(heading, grid, buttons);
    dialog.append(form);
    document.body.append(dialog);
    dialog.addEventListener('close', () => {
      let result: string | null | undefined;
      if (dialog.returnValue === 'ok') {
        for (const [name, box] of boxes) values[name] = box.value;
        result = formatOnValue(kind, values, qualified) ?? null;
      }

      dialog.remove();
      resolve(result);
    });
    dialog.showModal();
    boxes.get('Default')!.focus();
  });
}
