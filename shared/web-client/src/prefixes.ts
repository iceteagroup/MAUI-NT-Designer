// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

/**
 * The document's prefixes for MAUI's namespace and the XAML language namespace, as the server reports them (with
 * `property/list`, `binding/members` and `resource/tree`): markup the client writes uses them, so a document whose MAUI
 * namespace has a prefix (`<maui:Grid>`) or whose XAML language prefix is not `x` gets valid markup.
 */
export interface XamlPrefixes {
  /** MAUI's prefix; empty when MAUI's namespace is the default. */
  maui: string;
  /** The XAML language's prefix (usually `x`). */
  x: string;
}

/** The prefixes of a document that declares none (MAUI's implicit namespaces) or before the server reported them. */
export const DEFAULT_PREFIXES: XamlPrefixes = { maui: '', x: 'x' };

/** The prefixes a server result reports, the defaults for those it leaves out. */
export function prefixesOf(result: { mauiPrefix?: string | null; xamlPrefix?: string | null } | undefined): XamlPrefixes {
  return { maui: result?.mauiPrefix ?? DEFAULT_PREFIXES.maui, x: result?.xamlPrefix ?? DEFAULT_PREFIXES.x };
}

/** A name with a prefix: `maui:StaticResource`, or the name alone for the empty prefix. */
export function qualify(prefix: string, name: string): string {
  return prefix ? `${prefix}:${name}` : name;
}
