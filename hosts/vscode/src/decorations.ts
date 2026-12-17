// XAML views in the Explorer: a badge on each .xaml the designer opens (a MAUI page or view root), with a
// tooltip, on Explorer rows and editor tabs. VS Code gives file icons to the icon theme only, so a decoration marks them
// instead, as the WinForms NT Designer marks its forms. The badge is a diamond in a diamond (U+25C8), the MAUI NT mark,
// in the colour mauiNT.viewBadge; WinForms NT uses a square in a square (U+25A3). Setting mauiNT.designer.viewBadge turns
// it off.
import { promises as fs } from 'node:fs';
import * as vscode from 'vscode';
import { findProject, isDesignable, isMauiXaml } from './projects';

export const viewBadge = '◈';
export const viewTooltip = 'XAML view: opens in the MAUI NT Designer';

/** The root elements the designer opens (an Application or a ResourceDictionary is not a view). */
const viewRoots = new Set(['ContentPage', 'ContentView', 'Shell', 'TabbedPage', 'FlyoutPage', 'NavigationPage', 'Border', 'Grid']);

/** The root element's local name of a XAML text (the first element after the prolog and comments), or undefined. */
export function rootElement(text: string): string | undefined {
  const match = /<(?![?!])([\w.:-]+)/.exec(text.replace(/<!--[\s\S]*?-->/g, ''));
  return match ? match[1].split(':').pop() : undefined;
}

/** Whether a XAML text is a MAUI view the designer opens (its project is checked apart, projects.ts). */
export function isView(text: string): boolean {
  const root = rootElement(text);
  return root !== undefined && viewRoots.has(root) && isMauiXaml(text); // a WPF or WinUI Page or Grid is not the MAUI NT designer's
}

export function viewBadgeEnabled(): boolean {
  return vscode.workspace.getConfiguration('mauiNT.designer').get<boolean>('viewBadge') ?? true;
}

export class ViewDecorationProvider implements vscode.FileDecorationProvider, vscode.Disposable {
  private readonly changed = new vscode.EventEmitter<vscode.Uri | vscode.Uri[] | undefined>();
  private readonly disposables: vscode.Disposable[] = [this.changed];

  readonly onDidChangeFileDecorations = this.changed.event;

  constructor() {
    // A view's root can change when it is saved; the setting turns every badge on or off.
    const watcher = vscode.workspace.createFileSystemWatcher('**/*.xaml', true, false, true);
    // A project's change (MAUI NT added or removed, a nearer Directory.Build.props, its restore) can change whether
    // every view below it is designed: all badges are asked again.
    const projects = vscode.workspace.createFileSystemWatcher('**/{*.csproj,Directory.Build.props,project.assets.json}');
    this.disposables.push(
      watcher,
      watcher.onDidChange(uri => this.changed.fire(uri)),
      projects,
      projects.onDidCreate(() => this.changed.fire(undefined)),
      projects.onDidChange(() => this.changed.fire(undefined)),
      projects.onDidDelete(() => this.changed.fire(undefined)),
      vscode.workspace.onDidChangeConfiguration(e => {
        if (e.affectsConfiguration('mauiNT.designer.viewBadge')) this.changed.fire(undefined);
      }),
    );
  }

  async provideFileDecoration(uri: vscode.Uri): Promise<vscode.FileDecoration | undefined> {
    if (!uri.path.toLowerCase().endsWith('.xaml') || !viewBadgeEnabled()) return undefined;
    let text: string;
    if (uri.scheme !== 'file') {
      // A remote workspace (Remote SSH, WSL) or another file system: read through VS Code, whole, as there is no
      // partial read there.
      try {
        text = Buffer.from(await vscode.workspace.fs.readFile(uri)).toString('utf8', 0, 4096);
      } catch {
        return undefined;
      }
      return isView(text) && isDesignable(text, undefined) ? new vscode.FileDecoration(viewBadge, viewTooltip, new vscode.ThemeColor('mauiNT.viewBadge')) : undefined;
    }
    try {
      // The root element is in the first lines; a large file is not read whole.
      const file = await fs.open(uri.fsPath, 'r');
      try {
        const buffer = Buffer.alloc(4096);
        const { bytesRead } = await file.read(buffer, 0, buffer.length, 0);
        text = buffer.toString('utf8', 0, bytesRead);
      } finally {
        await file.close();
      }
    } catch {
      return undefined;
    }
    // Only the views of a MAUI NT project (or of none): a stock MAUI project's pages are not the designer's.
    return isView(text) && isDesignable(text, findProject(uri.fsPath)) ? new vscode.FileDecoration(viewBadge, viewTooltip, new vscode.ThemeColor('mauiNT.viewBadge')) : undefined;
  }

  dispose(): void {
    for (const d of this.disposables) d.dispose();
  }
}
