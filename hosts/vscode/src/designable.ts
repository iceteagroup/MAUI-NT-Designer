// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The XAML files the extension offers the designer on (M7): MAUI XAML of a MAUI NT project or of no project
// (projects.ts). Their paths are the context key mauintDesigner.designableFiles, which the "Open in MAUI NT Designer"
// menus test (`resourcePath in mauintDesigner.designableFiles`), so the command is not offered on WPF, WinUI or stock
// MAUI XAML beside those products' own designers and tooling.
import * as vscode from 'vscode';
import { isDesignableFile } from './projects';

/** The context key with the paths of the designable XAML files (package.json `when`). */
export const DESIGNABLE_CONTEXT = 'mauintDesigner.designableFiles';

/** The most XAML files looked at in a workspace. */
const limit = 20_000;

export class DesignableFiles implements vscode.Disposable {
  private readonly files = new Set<string>();
  private readonly disposables: vscode.Disposable[] = [];
  private timer: NodeJS.Timeout | undefined;
  private scanning: Promise<void> | undefined;

  constructor() {
    const xaml = vscode.workspace.createFileSystemWatcher('**/*.xaml');
    // A project's change (MAUI NT added or removed, its Directory.Build.props, its restore wherever it is written) can
    // change every file below it.
    const projects = vscode.workspace.createFileSystemWatcher('**/{*.csproj,Directory.Build.props,project.assets.json}');
    this.disposables.push(
      xaml,
      projects,
      xaml.onDidCreate(uri => this.update(uri)),
      xaml.onDidChange(uri => this.update(uri)),
      xaml.onDidDelete(uri => this.remove(uri)),
      projects.onDidCreate(() => this.rescan()),
      projects.onDidChange(() => this.rescan()),
      projects.onDidDelete(() => this.rescan()),
      vscode.workspace.onDidChangeWorkspaceFolders(() => this.rescan()),
    );
    this.rescan();
  }

  /** Resolves when the first scan, and any scan asked for since, has finished. */
  get ready(): Promise<void> {
    return this.scanning ?? Promise.resolve();
  }

  /** Whether the designer is offered on a file: its path is in the set, or (a file the scan did not reach) it is designable. */
  has(uri: vscode.Uri): boolean {
    return this.files.has(uri.fsPath) || (uri.scheme === 'file' && isDesignableFile(uri.fsPath));
  }

  dispose(): void {
    if (this.timer) clearTimeout(this.timer);
    for (const d of this.disposables) d.dispose();
  }

  private rescan(): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => {
      this.timer = undefined;
      this.scanning = this.scan();
    }, this.scanning ? 300 : 0);
  }

  private async scan(): Promise<void> {
    const found = await vscode.workspace.findFiles('**/*.xaml', '**/{node_modules,bin,obj,.git}/**', limit);
    this.files.clear();
    for (const uri of found) {
      if (uri.scheme === 'file' && isDesignableFile(uri.fsPath)) this.files.add(uri.fsPath);
    }
    await this.publish();
  }

  private update(uri: vscode.Uri): void {
    if (uri.scheme !== 'file') return;
    const was = this.files.has(uri.fsPath);
    const now = isDesignableFile(uri.fsPath);
    if (was === now) return;
    if (now) this.files.add(uri.fsPath);
    else this.files.delete(uri.fsPath);
    void this.publish();
  }

  private remove(uri: vscode.Uri): void {
    if (this.files.delete(uri.fsPath)) void this.publish();
  }

  private async publish(): Promise<void> {
    await vscode.commands.executeCommand('setContext', DESIGNABLE_CONTEXT, [...this.files]);
  }
}
