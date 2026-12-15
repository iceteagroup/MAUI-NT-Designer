// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Which projects and XAML files are MAUI NT's, and which bundled server designs a project (M7): the rules of
// hosts/common/MauiNtProjects.cs, which the Visual Studio and Rider hosts compile in. The extension offers the designer
// on a .xaml only when it is MAUI XAML (the root element in MAUI's namespace) of a MAUI NT project, or of no project,
// so WPF and WinUI files stay with their designers (the WPF NT Designer's among them) and the XAML of a stock MAUI
// project with Microsoft's MAUI tooling.
import { execFileSync } from 'node:child_process';
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { basename, dirname, join, parse, resolve, sep } from 'node:path';

/** MAUI's XAML namespace. */
export const mauiNamespace = 'http://schemas.microsoft.com/dotnet/2021/maui';

/** MAUI's global XAML namespace (a root element in it, or with no default namespace at all: MAUI's implicit xmlns). */
export const mauiGlobalNamespace = 'http://schemas.microsoft.com/dotnet/maui/global';

/** The frameworks the designer is built for, newest first: a package has a server for each (`server/<framework>/`). */
export const serverFrameworks = ['net11.0', 'net10.0'] as const;

export const serverDll = 'MauiNT.Designer.Server.dll';

const comments = /<!--[\s\S]*?-->/g;

/**
 * Whether a project uses MAUI NT, from its project file's text and its restore's assets (`obj/project.assets.json`):
 * it does not set UseWPF, and it names MAUI NT outside comments (the IceTeaGroup.MAUI-NT SDK or package, or MAUI-NT, its id before, the MauiNt packages,
 * MAUI NT's projects or props by path, UseMauiNt), or its restore does.
 */
export function isMauiNtProjectText(project: string, assets?: string): boolean {
  const text = project.replace(comments, '');
  if (/<UseWPF>\s*true\s*<\/UseWPF>/i.test(text)) return false;
  return /MauiNt|MAUI-NT/i.test(text) || (assets !== undefined && /"(MauiNt|(IceTeaGroup\.)?MAUI-NT)/i.test(assets));
}

const propsUseMauiNt = /<UseMauiNt(?:\s[^>]*)?>\s*true\s*<\/UseMauiNt>|<Import\s[^>]*MauiNt[^>]*>|Include\s*=\s*["'](MauiNt|(IceTeaGroup\.)?MAUI-NT)|Sdk\s*=\s*["'](IceTeaGroup\.)?MAUI-NT/i;
const frameworkElement = /<TargetFrameworks?(?:\s[^>]*)?>([^<]*)<\/TargetFrameworks?>/i;

const readOrEmpty = (file: string): string => {
  try {
    return readFileSync(file, 'utf8');
  } catch {
    return '';
  }
};

/**
 * Whether a project file uses MAUI NT (with its restore's assets wherever the build writes them, {@link assetsFile}); a
 * Directory.Build.props above it counts when it brings MAUI NT to its projects (UseMauiNt, a MauiNt import or package,
 * the SDK). False when the project cannot be read.
 */
export function isMauiNtProject(project: string): boolean {
  try {
    let text = readFileSync(project, 'utf8');
    const props = buildProps(project);
    if (props && propsUseMauiNt.test(readOrEmpty(props).replace(comments, ''))) text += '\n<!-- Directory.Build.props --><UseMauiNt>true</UseMauiNt>';
    const assets = assetsFile(project);
    return isMauiNtProjectText(text, assets ? readFileSync(assets, 'utf8') : undefined);
  } catch {
    return false;
  }
}

/** The nearest Directory.Build.props at or above a project's folder (MSBuild imports that one), or undefined. */
export function buildProps(project: string): string | undefined {
  for (let dir = dirname(resolve(project)); ; dir = dirname(dir)) {
    const props = join(dir, 'Directory.Build.props');
    if (existsSync(props)) return props;
    if (dirname(dir) === dir) return undefined;
  }
}

/**
 * The project's restore assets (`project.assets.json`): in an obj folder the project or its Directory.Build.props names
 * (MSBuildProjectExtensionsPath, BaseIntermediateOutputPath), in `obj/` beside it, or in an artifacts folder above it
 * (UseArtifactsOutput: `artifacts/obj/<project>/`); undefined when there is none.
 */
export function assetsFile(project: string): string | undefined {
  const dir = dirname(resolve(project));
  const name = basename(project).replace(/\.[^.]*$/, '');
  const candidates: string[] = [];
  for (const file of [project, buildProps(project)]) {
    if (!file) continue;
    for (const m of readOrEmpty(file).replace(comments, '').matchAll(/<(MSBuildProjectExtensionsPath|BaseIntermediateOutputPath)(?:\s[^>]*)?>([^<]*)<\/\1>/gi)) {
      // MSBuild accepts either separator in a path: a Windows-written value names the same folder on Linux and macOS.
      const value = m[2].trim()
        .replace(/[\\/]/g, sep)
        .split('$(MSBuildProjectName)').join(name)
        .split('$(MSBuildProjectDirectory)').join(dir)
        .split('$(MSBuildThisFileDirectory)').join(dirname(resolve(file)) + sep);
      if (value && !value.includes('$(')) candidates.push(join(resolve(dir, value), 'project.assets.json'));
    }
  }
  candidates.push(join(dir, 'obj', 'project.assets.json'));
  for (let folder = dir; ; folder = dirname(folder)) {
    candidates.push(join(folder, 'artifacts', 'obj', name, 'project.assets.json'));
    if (dirname(folder) === folder) break;
  }
  return candidates.find(c => existsSync(c));
}

/** The last change of a project, its Directory.Build.props and its restore's assets: answers about it keep until it changes. */
export function projectStamp(project: string): number {
  const stamp = (file: string | undefined): number => {
    try {
      return file ? statSync(file).mtimeMs : 0;
    } catch {
      return 0;
    }
  };
  return Math.max(stamp(project), stamp(buildProps(project)), stamp(assetsFile(project)));
}

const projects = new Map<string, { stamp: number; result: boolean }>();

/** {@link isMauiNtProject}, kept until the project file, its Directory.Build.props or its restore changes. */
export function isMauiNtProjectCached(project: string): boolean {
  const now = projectStamp(project);
  const cached = projects.get(project);
  if (cached && cached.stamp === now) return cached.result;
  const result = isMauiNtProject(project);
  projects.set(project, { stamp: now, result });
  return result;
}

/**
 * Whether a XAML text is MAUI XAML: its root element is in MAUI's namespace or MAUI's global one (the default one, or its
 * prefix's), or it has no prefix and no default namespace (MAUI's implicit xmlns).
 */
export function isMauiXaml(text: string): boolean {
  const root = /<(?![?!])([\w.:-]+)((?:[^>"']|"[^"]*"|'[^']*')*)>?/.exec(text.replace(comments, ''));
  if (!root) return false;
  const name = root[1];
  const prefix = name.includes(':') ? name.slice(0, name.indexOf(':')) : '';
  for (const xmlns of root[2].matchAll(/xmlns(?::([\w.-]+))?\s*=\s*(?:"([^"]*)"|'([^']*)')/g)) {
    if ((xmlns[1] ?? '') === prefix) {
      const uri = xmlns[2] ?? xmlns[3];
      return uri === mauiNamespace || uri === mauiGlobalNamespace;
    }
  }
  // No declaration of the root's namespace: MAUI's implicit xmlns (the global namespace) for an unprefixed root.
  return prefix === '';
}

/**
 * The nearest project file (`*.csproj`; MAUI has no Visual Basic) in the file's folder or above; the first one
 * when a folder has several.
 */
export function findProject(file: string): string | undefined {
  let dir = dirname(file);
  for (;;) {
    let entries: string[] = [];
    try {
      entries = readdirSync(dir);
    } catch {
      // unreadable folder: keep looking above
    }

    const project = entries.filter(e => e.toLowerCase().endsWith('.csproj')).sort()[0];
    if (project) return join(dir, project);
    const parent = dirname(dir);
    if (parent === dir || dir === parse(dir).root) return undefined;
    dir = parent;
  }
}

/** Whether the designer is offered on a XAML text with its project file (or none): MAUI XAML of a MAUI NT project, or of no project. */
export function isDesignable(xaml: string, project: string | undefined, projectIsMauiNt: (project: string) => boolean = isMauiNtProjectCached): boolean {
  return isMauiXaml(xaml) && (project === undefined || projectIsMauiNt(project));
}

/** The first 8 KB of a file (the root element is there), or undefined when it cannot be read. */
export function readHead(file: string): string | undefined {
  try {
    return readFileSync(file).subarray(0, 8192).toString('utf8');
  } catch {
    return undefined;
  }
}

/** Whether the designer is offered on a XAML file (with its nearest project). */
export function isDesignableFile(file: string): boolean {
  const text = readHead(file);
  return text !== undefined && isDesignable(text, findProject(file));
}

/**
 * The project's target frameworks (TargetFramework or TargetFrameworks, outside comments); the MAUI-NT SDK's
 * net11.0 when the project names neither and uses that SDK.
 */
export function targetFrameworks(project: string): string[] {
  const text = project.replace(comments, '');
  const frameworks = new Set<string>();
  for (const m of text.matchAll(/<TargetFrameworks?(?:\s[^>]*)?>([^<]*)<\/TargetFrameworks?>/gi)) {
    for (const f of m[1].split(';').map(s => s.trim())) {
      if (f && !f.includes('$')) frameworks.add(f);
    }
  }
  if (frameworks.size === 0 && /Sdk\s*=\s*["'](IceTeaGroup\.)?MAUI-NT/i.test(text)) frameworks.add('net11.0');
  return [...frameworks];
}

const major = (framework: string): number | undefined => {
  const m = /^net(\d+)\.(\d+)/i.exec(framework);
  return m ? Number(m[1]) : undefined;
};

/**
 * The framework of the server that designs a project: the newest one the project targets whose runtime is installed;
 * else the newest installed, which can run and says what the project needs; else, with no runtime found, the newest one
 * the project targets.
 */
export function serverFramework(project: string | undefined, hasRuntime: (major: number) => boolean): string {
  const targeted = (project === undefined ? [] : targetFrameworks(project)).map(major).filter((m): m is number => m !== undefined);
  for (const fits of [(m: number) => targeted.includes(m) && hasRuntime(m), hasRuntime, (m: number) => targeted.includes(m)]) {
    const found = serverFrameworks.find(f => fits(major(f)!));
    if (found) return found;
  }
  const newest = targeted.length > 0 ? Math.max(...targeted) : Number.MAX_SAFE_INTEGER;
  return serverFrameworks.find(f => major(f)! <= newest) ?? serverFrameworks[serverFrameworks.length - 1];
}

/**
 * The server a package bundles for a project: `<folder>/<framework>/MauiNT.Designer.Server.dll` for the project's
 * framework, else another framework's, else the server directly in the folder; undefined when there is none.
 */
export function bundledServer(folder: string, project: string | undefined, hasRuntime: (major: number) => boolean = installedRuntime): string | undefined {
  const text = project ? frameworksText(project) : undefined;
  const chosen = serverFramework(text, hasRuntime);
  for (const framework of [chosen, ...serverFrameworks.filter(f => f !== chosen)]) {
    const candidate = join(folder, framework, serverDll);
    if (existsSync(candidate)) return candidate;
  }
  const flat = join(folder, serverDll);
  return existsSync(flat) ? flat : undefined;
}

/**
 * A project's text for its frameworks: the project file, else (naming none) with its Directory.Build.props, else with
 * the frameworks its restore's assets list; undefined when the project cannot be read.
 */
export function frameworksText(project: string): string | undefined {
  let text: string;
  try {
    text = readFileSync(project, 'utf8');
  } catch {
    return undefined;
  }
  if (!frameworkElement.test(text.replace(comments, '')) || targetFrameworks(text).length === 0) {
    const props = buildProps(project);
    const propsText = props ? readOrEmpty(props) : '';
    if (targetFrameworks(propsText).length > 0) return `${propsText}\n${text}`;
    const assets = assetsFile(project);
    if (assets) {
      const listed = new Set([...readOrEmpty(assets).matchAll(/"(net\d+\.\d+)(?:-[\w.]+)?(?:\/[\w.-]+)?"\s*:\s*\{/g)].map(m => m[1]));
      if (listed.size > 0) return `<TargetFrameworks>${[...listed].join(';')}</TargetFrameworks>\n${text}`;
    }
  }
  return text;
}

/**
 * Whether a `dotnet --list-runtimes` output lists the runtimes the server needs of a major version: Microsoft.NETCore.App
 * and Microsoft.AspNetCore.App (the server is an ASP.NET Core app).
 */
export function listsRuntime(output: string, version: number): boolean {
  return new RegExp(`^Microsoft\\.NETCore\\.App ${version}\\.`, 'm').test(output)
    && new RegExp(`^Microsoft\\.AspNetCore\\.App ${version}\\.`, 'm').test(output);
}

// `dotnet --list-runtimes` by dotnet: a dotnet that could not be asked is asked again next time.
const runtimes = new Map<string, string>();

/** Whether `dotnet --list-runtimes` (asked once per dotnet) lists the runtimes the server needs of a major version. */
export function installedRuntime(version: number, dotnet = 'dotnet'): boolean {
  let output = runtimes.get(dotnet);
  if (output === undefined) {
    try {
      output = execFileSync(dotnet, ['--list-runtimes'], { encoding: 'utf8', timeout: 10_000, stdio: ['ignore', 'pipe', 'ignore'] });
      runtimes.set(dotnet, output);
    } catch {
      return false;
    }
  }
  return listsRuntime(output, version);
}
