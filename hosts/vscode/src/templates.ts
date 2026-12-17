// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The MAUI NT templates in VS Code: the extension bundles the template pack (templates/IceTeaGroup.MAUI-NT.Templates.<version>.nupkg)
// and installs it with dotnet new when no pack or an older one is installed, so the templates show in the terminal
// (dotnet new maui-nt) and in the New Project and New File pickers of C# Dev Kit. MAUI NT: New Project... and New
// Item... create a project or an item with dotnet new, also without C# Dev Kit; MAUI NT: Install Templates installs
// the bundled pack again.
import { execFile } from 'node:child_process';
import { existsSync, readdirSync, statSync } from 'node:fs';
import { dirname, join } from 'node:path';
import * as vscode from 'vscode';
import { findProject, isDesignableFile } from './projects';
import { bundledPack, installedVersion, itemArguments, nameProblem, needsInstall, pack, projectArguments, type TemplateInfo } from './templatepack';

export const templateCommands = {
  install: 'mauint.designer.templates.install',
  newProject: 'mauint.designer.templates.newProject',
  newItem: 'mauint.designer.templates.newItem',
};

/** Runs dotnet with arguments; resolves with its output, rejects with its output when it fails. */
function run(dotnet: string, args: readonly string[], cwd?: string): Promise<string> {
  return new Promise((resolve, reject) => {
    execFile(dotnet, args, { cwd, timeout: 300_000, maxBuffer: 16 * 1024 * 1024, env: { ...process.env, DOTNET_NOLOGO: '1', DOTNET_CLI_TELEMETRY_OPTOUT: process.env.DOTNET_CLI_TELEMETRY_OPTOUT ?? '1' } },
      (error, stdout, stderr) => {
        const output = `${stdout}${stderr}`;
        if (error) reject(new Error(output.trim() || error.message));
        else resolve(output);
      });
  });
}

export function registerTemplates(context: vscode.ExtensionContext, output: vscode.OutputChannel, dotnet: () => string): void {
  const folder = join(context.extensionPath, 'templates');
  let installing: Promise<boolean> | undefined;

  /** Installs the bundled pack when it is newer than the installed one (or force); true when the templates are there. */
  const ensure = (force: boolean, quiet: boolean): Promise<boolean> => {
    installing ??= (async () => {
      const bundled = bundledPack(folder);
      try {
        const installed = installedVersion(await run(dotnet(), ['new', 'uninstall']));
        if (!bundled) {
          if (installed === undefined && !quiet) {
            void vscode.window.showWarningMessage(`This build of the extension has no ${pack.id} package. Install the templates with: dotnet new install ${pack.id}`);
          } else if (force && !quiet) {
            // Install Templates asked for: say what is there rather than nothing.
            void vscode.window.showInformationMessage(`This build of the extension has no ${pack.id} package to install. ${pack.id} ${installed} is installed; update it with: dotnet new install ${pack.id}`);
          }
          return installed !== undefined;
        }
        if (!force && !needsInstall(installed, bundled.version)) return true;
        output.appendLine(`Templates: installing ${pack.id} ${bundled.version}${installed ? ` (installed: ${installed})` : ''}.`);
        // The installed pack goes first: one installed from nuget.org and one from a file would both stay, their
        // templates in conflict. Each uninstall removes one entry.
        for (let i = 0; i < 3 && installedVersion(await run(dotnet(), ['new', 'uninstall'])) !== undefined; i++) {
          output.appendLine(await run(dotnet(), ['new', 'uninstall', pack.id]));
        }
        output.appendLine(await run(dotnet(), ['new', 'install', bundled.path]));
        if (!quiet) void vscode.window.showInformationMessage(`${pack.stack} templates ${bundled.version} are installed.`);
        return true;
      } catch (error) {
        output.appendLine(`Templates: ${(error as Error).message}`);
        if (!quiet) {
          void vscode.window.showErrorMessage(`The ${pack.stack} templates could not be installed (a .NET SDK is needed): see the output.`, 'Show Output').then(c => c && output.show());
        }
        return false;
      }
    })().finally(() => { installing = undefined; });
    return installing;
  };

  const pick = <T extends TemplateInfo>(templates: readonly T[], title: string) =>
    vscode.window.showQuickPick(templates.map(t => ({ label: t.label, description: t.shortName, detail: t.description, template: t })), { title, matchOnDetail: true });

  const askName = (title: string, value: string, exists?: (name: string) => boolean) =>
    vscode.window.showInputBox({
      title, value, valueSelection: [0, value.length],
      validateInput: n => nameProblem(n) ?? (exists?.(n) ? `${n} exists already here.` : undefined),
    });

  const newProject = async () => {
    if (!(await ensure(false, false))) return;
    const chosen = await pick(pack.projects, `New ${pack.stack} Project`);
    if (!chosen) return;
    const options: { ui?: string; platforms?: string[] } = {};
    if (chosen.template.shortName === pack.app) {
      const ui = await vscode.window.showQuickPick(pack.ui.map(u => ({ label: u.label, value: u.value })), { title: 'User interface' });
      if (!ui) return;
      options.ui = ui.value;
      const platforms = await vscode.window.showQuickPick(pack.platforms.map(p => ({ label: p.label, value: p.value })),
        { title: 'Platforms besides Windows, macOS and Linux (none for a desktop app)', canPickMany: true });
      if (!platforms) return;
      options.platforms = platforms.map(p => p.value);
    }
    const parent = await vscode.window.showOpenDialog({
      title: 'Folder to create the project in', canSelectFolders: true, canSelectFiles: false, openLabel: 'Create Here',
      defaultUri: vscode.workspace.workspaceFolders?.[0]?.uri,
    });
    if (!parent?.[0]) return;
    const parentPath = parent[0].fsPath;
    const name = await askName('Project name', chosen.template.shortName === pack.app ? 'MyApp' : 'MyLibrary', n => existsSync(join(parentPath, n)));
    if (!name) return;
    const target = join(parentPath, name);
    try {
      await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: `Creating ${name} (dotnet new ${chosen.template.shortName})` },
        async () => output.appendLine(await run(dotnet(), projectArguments(chosen.template.shortName, name, target, options), parentPath)));
    } catch (error) {
      output.appendLine((error as Error).message);
      void vscode.window.showErrorMessage(`dotnet new ${chosen.template.shortName} failed: see the output.`, 'Show Output').then(c => c && output.show());
      return;
    }
    const targetUri = vscode.Uri.file(target);
    const inWorkspace = vscode.workspace.getWorkspaceFolder(targetUri) !== undefined;
    const open = await vscode.window.showInformationMessage(`${name} is created in ${target}.`, ...(inWorkspace ? [] : ['Open Folder', 'Add to Workspace']));
    if (open === 'Open Folder') await vscode.commands.executeCommand('vscode.openFolder', targetUri);
    else if (open === 'Add to Workspace') vscode.workspace.updateWorkspaceFolders(vscode.workspace.workspaceFolders?.length ?? 0, 0, { uri: targetUri });
  };

  const newItem = async (uri?: vscode.Uri) => {
    // The folder clicked in the Explorer, else that of the file being edited when it is in a project (as Visual Studio
    // adds to the selected project); the folder dialog only when there is neither.
    let folderPath = uri?.fsPath ?? activeProjectFile();
    if (folderPath && existsSync(folderPath) && !statSync(folderPath).isDirectory()) folderPath = dirname(folderPath);
    if (!folderPath) {
      const chosenFolder = await vscode.window.showOpenDialog({ title: 'Folder of the project to add the item to', canSelectFolders: true, canSelectFiles: false, openLabel: 'Add Here', defaultUri: vscode.workspace.workspaceFolders?.[0]?.uri });
      folderPath = chosenFolder?.[0]?.fsPath;
      if (!folderPath) return;
    }
    if (!(await ensure(false, false))) return;
    const chosen = await pick(pack.items, `New ${pack.stack} Item`);
    if (!chosen) return;
    const where = folderPath;
    const name = await askName('Name', defaultItemName(chosen.template.shortName), n => existsSync(join(where, `${n}.cs`)) || existsSync(join(where, `${n}.xaml`)));
    if (!name) return;
    const before = new Set(readdirSync(where));
    try {
      output.appendLine(await run(dotnet(), itemArguments(chosen.template.shortName, name, where), where));
    } catch (error) {
      output.appendLine((error as Error).message);
      void vscode.window.showErrorMessage(`dotnet new ${chosen.template.shortName} failed: see the output.`, 'Show Output').then(c => c && output.show());
      return;
    }
    // The new main file: the .xaml or the .cs named after the item (not its .Designer.cs or code-behind).
    const created = readdirSync(where).filter(n => !before.has(n));
    const main = [`${name}.xaml`, `${name}.cs`, `${name}.json`].find(n => created.includes(n)) ?? created.find(n => n.startsWith(name));
    // A new page or view opens in the designer, as Visual Studio opens a new form; anything else in the text editor.
    if (main) {
      const created = join(where, main);
      if (main.endsWith('.xaml') && isDesignableFile(created)) await vscode.commands.executeCommand('vscode.openWith', vscode.Uri.file(created), 'mauint.designer');
      else await vscode.window.showTextDocument(vscode.Uri.file(created));
    }
  };

  context.subscriptions.push(
    vscode.commands.registerCommand(templateCommands.install, () => ensure(true, false)),
    vscode.commands.registerCommand(templateCommands.newProject, newProject),
    vscode.commands.registerCommand(templateCommands.newItem, newItem),
  );

  // The bundled pack, installed once the extension runs (unless turned off), quietly: a machine without a .NET SDK
  // hears about it when it asks for a template.
  if (vscode.workspace.getConfiguration('mauiNT.designer').get<boolean>('installTemplates', true)) {
    void ensure(false, true);
  }
}

/** The file of the active editor (text or designer) when it is a file in a project, or undefined. */
function activeProjectFile(): string | undefined {
  const input = vscode.window.tabGroups.activeTabGroup.activeTab?.input;
  const uri = input instanceof vscode.TabInputText || input instanceof vscode.TabInputCustom ? input.uri : vscode.window.activeTextEditor?.document.uri;
  return uri?.scheme === 'file' && findProject(uri.fsPath) ? uri.fsPath : undefined;
}

/** The name an item starts with, as Visual Studio names a new one. */
function defaultItemName(shortName: string): string {
  const kind = shortName.slice(shortName.lastIndexOf('-') + 1);
  const names: Record<string, string> = {
    form: 'Form2', dialog: 'Dialog1', usercontrol: 'UserControl1', component: 'Component1', markupform: 'MarkupForm1',
    theme: 'Theme1', pdfform: 'PdfForm1', window: 'Window1', page: 'Page1', customcontrol: 'CustomControl1',
    resourcedictionary: 'Dictionary1', markupwindow: 'MarkupWindow1', pdfwindow: 'PdfWindow1', markuppage: 'MarkupPage1',
    view: 'View1', markupview: 'MarkupView1', pdfpage: 'PdfPage1',
  };
  return names[kind] ?? 'Item1';
}
