// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The template pack the extension bundles (IceTeaGroup.MAUI-NT.Templates, the dotnet new templates of MAUI NT) and the arguments of
// dotnet new: no VS Code here, so the unit tests run on plain Node.
import { readdirSync } from 'node:fs';
import { join } from 'node:path';

/** A template of the pack: its short name for dotnet new, and what the pickers show. */
export interface TemplateInfo {
  readonly shortName: string;
  readonly label: string;
  readonly description: string;
}

/** The pack of this extension: its package id, the project and item templates, and the options of the app template. */
export const pack = {
  id: 'IceTeaGroup.MAUI-NT.Templates',
  stack: 'MAUI NT',
  app: 'maui-nt',
  projects: [
    { shortName: 'maui-nt', label: 'MAUI NT App', description: 'A .NET MAUI application for MAUI NT: drawn controls on Windows, macOS and Linux from one project, with optional Android, iOS and browser (WebAssembly) targets, a theme, MCP for AI agents and fluent markup. No MAUI workload needed.' },
    { shortName: 'maui-nt-lib', label: 'MAUI NT Class Library', description: 'A class library that references MAUI-NT: pages, views and code shared by MAUI NT apps.' },
    { shortName: 'maui-nt-test', label: 'MAUI NT UI Tests', description: 'An xUnit project that runs MAUI NT pages on the headless platform (HeadlessApp): clicks, typing, assertions and screenshots, on any machine.' },
  ] as readonly TemplateInfo[],
  items: [
    { shortName: 'maui-nt-markuppage', label: 'MAUI NT Content Page (markup)', description: 'A content page written in fluent markup (MauiNt.Markup): layout, bindings and handlers in one C# expression, no XAML.' },
    { shortName: 'maui-nt-markupview', label: 'MAUI NT Content View (markup)', description: 'A content view written in fluent markup (MauiNt.Markup), no XAML.' },
    { shortName: 'maui-nt-page', label: 'MAUI NT Content Page', description: 'A content page (NewPage1.xaml, NewPage1.xaml.cs) that opens in the MAUI NT designer.' },
    { shortName: 'maui-nt-pdfpage', label: 'MAUI NT PDF Viewer Page', description: 'A page with the MAUI NT PDF viewer (view, annotate, fill and sign): adds the IceTeaGroup.MAUI-NT.PdfViewer package.' },
    { shortName: 'maui-nt-resourcedictionary', label: 'MAUI NT Resource Dictionary', description: 'A resource dictionary (Dictionary1.xaml, Dictionary1.xaml.cs) for styles, colors and templates.' },
    { shortName: 'maui-nt-theme', label: 'MAUI NT Theme', description: 'A theme definition (Themes/Theme1.theme.json, the format WPF NT shares) that extends a built-in family; apply it with ThemeMode="Themes/Theme1.theme.json".' },
    { shortName: 'maui-nt-view', label: 'MAUI NT Content View', description: 'A content view (NewView1.xaml, NewView1.xaml.cs): a reusable piece of a page.' },
  ] as readonly TemplateInfo[],
  /** The values of the app template option --ui, the first the default. */
  ui: [
    { value: 'xaml', label: 'XAML: MainPage.xaml with code-behind, edited in the MAUI NT Designer' },
    { value: 'markup', label: 'Fluent markup: the page written in C#, no XAML' },
  ] as readonly { readonly value: string; readonly label: string }[],
  /** The platform heads the app template adds on request (each an on/off option). */
  platforms: [
    { value: 'android', label: 'Android' },
    { value: 'ios', label: 'iOS and iPadOS' },
    { value: 'browser', label: 'Browser (WebAssembly)' },
  ] as readonly { readonly value: string; readonly label: string }[],
};

/** The pack bundled in a folder (templates/ of the extension): its version and file, or undefined. */
export function bundledPack(folder: string, id: string = pack.id): { version: string; path: string } | undefined {
  let names: string[];
  try {
    names = readdirSync(folder);
  } catch {
    return undefined;
  }
  const prefix = `${id.toLowerCase()}.`;
  const found = names
    .filter(n => n.toLowerCase().startsWith(prefix) && n.toLowerCase().endsWith('.nupkg'))
    .map(n => ({ version: n.slice(prefix.length, -'.nupkg'.length), path: join(folder, n) }))
    .filter(p => /^\d/.test(p.version))
    .sort((a, b) => compareVersions(a.version, b.version));
  return found.at(-1);
}

/**
 * The version of a pack dotnet new has installed, from the output of `dotnet new uninstall` (no arguments), which lists
 * each installed package by its id with a Version line under it: the newest when it is listed more than once (installed
 * from nuget.org and from a file), undefined when it is not installed.
 */
export function installedVersion(output: string, id: string = pack.id): string | undefined {
  return installedVersions(output, id).sort(compareVersions).at(-1);
}

/** Every listed version of a pack (an entry without a Version line as an empty string). */
export function installedVersions(output: string, id: string = pack.id): string[] {
  const lines = output.split(/\r?\n/);
  const found: string[] = [];
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].trim().toLowerCase() !== id.toLowerCase()) continue;
    let version = '';
    for (let j = i + 1; j < lines.length && j < i + 4; j++) {
      const match = /^\s*Version:\s*(\S+)/.exec(lines[j]);
      if (match) { version = match[1]; break; }
    }
    found.push(version);
  }
  return found;
}

/** Compares two NuGet versions (1.0.0-preview.8): negative when a is older, 0 when equal, positive when newer. */
export function compareVersions(a: string, b: string): number {
  const split = (v: string) => {
    const [release, ...pre] = v.split('+')[0].split('-');
    return { release: release.split('.').map(n => Number(n) || 0), pre: pre.join('-') };
  };
  const x = split(a);
  const y = split(b);
  for (let i = 0; i < Math.max(x.release.length, y.release.length, 3); i++) {
    const d = (x.release[i] ?? 0) - (y.release[i] ?? 0);
    if (d !== 0) return d;
  }
  if (x.pre === y.pre) return 0;
  if (x.pre === '') return 1;
  if (y.pre === '') return -1;
  const p = x.pre.split('.');
  const q = y.pre.split('.');
  for (let i = 0; i < Math.max(p.length, q.length); i++) {
    if (p[i] === undefined) return -1;
    if (q[i] === undefined) return 1;
    const numeric = /^\d+$/.test(p[i]) && /^\d+$/.test(q[i]);
    const d = numeric ? Number(p[i]) - Number(q[i]) : p[i].localeCompare(q[i]);
    if (d !== 0) return d;
  }
  return 0;
}

/** Whether the bundled pack is to be installed: none is installed, or an older one. */
export function needsInstall(installed: string | undefined, bundled: string): boolean {
  return installed === undefined || installed === '' || compareVersions(installed, bundled) < 0;
}

/** Why a project or item name is refused (dotnet new makes it a namespace or a class name), or undefined. */
export function nameProblem(name: string): string | undefined {
  if (name.trim() === '') return 'Enter a name.';
  if (!/^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$/.test(name)) {
    return 'Use letters, digits, underscores and dots, starting with a letter (it becomes a namespace or a class name).';
  }
  return undefined;
}

/** The dotnet new arguments of a project: the template, its name, its folder and, for the app, the chosen options. */
export function projectArguments(shortName: string, name: string, folder: string, options: { ui?: string; platforms?: readonly string[] } = {}): string[] {
  const args = ['new', shortName, '--name', name, '--output', folder];
  if (shortName === pack.app) {
    if (options.ui && options.ui !== pack.ui[0]?.value) args.push('--ui', options.ui);
    for (const platform of options.platforms ?? []) {
      if (pack.platforms.some(p => p.value === platform)) args.push(`--${platform}`);
    }
  }
  return args;
}

/** The dotnet new arguments of an item, created in a folder of a project (whose root namespace it takes). */
export function itemArguments(shortName: string, name: string, folder: string): string[] {
  return ['new', shortName, '--name', name, '--output', folder];
}
