// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { dirname, join } from 'path';
import * as vscode from 'vscode';
import { DesignerEditorProvider, revealSource } from './designer';
import { PanelViewProvider, type PanelKind } from './panels';
import { designerSetting, resolveServerPath, ServerManager } from './server';
import { ViewDecorationProvider } from './decorations';
import { DesignableFiles } from './designable';
import { affectsSnapping, SnapMirror, snapSettings, writeSnapSettings } from './snapping';
import { XamlSymbolProvider } from './symbols';
import { registerTemplates } from './templates';
import { checkRequirements, registerDebugging, type DebuggingHost } from './debugging';

/** What the extension's tests can inspect (exported only when VS Code runs the extension's tests). */
export interface TestApi {
  readonly designers: DesignerEditorProvider;
  readonly panels: ReadonlyMap<PanelKind, PanelViewProvider>;
  /** The server the extension runs (configured, MAUINT_DESIGNER_SERVER or bundled). */
  readonly serverPath: string;
  /** Keeps the snapping settings and the servers' options in step (Phase 16b). */
  readonly snapping: SnapMirror;
  /** The MCP server definitions Copilot gets now. */
  mcpDefinitions(): vscode.McpServerDefinition[];
  /** The lines written to the "MAUI NT Designer" output channel (Phase 16r: the server's log arrives there). */
  readonly logLines: readonly string[];
  /** The XAML files the designer is offered on (M7: MAUI XAML of a MAUI NT project or of none). */
  readonly designable: DesignableFiles;
  /** What the designer page's problem links do (a `reveal` message). */
  revealSource(path: string, line?: number, column?: number): Promise<vscode.TextEditor | undefined>;
}

/** The MAUI NT documentation's MCP server (search and read the docs), which Copilot gets with the designer's tools. */
export const DOCS_MCP_URL = 'https://maui-nt.org/mcp';

/**
 * The MCP server definitions Copilot gets (mauiNT.designer.mcp, on by default): the designer's MCP launcher
 * (maui-nt-designer-mcp, next to the server) as a stdio server, and the MAUI NT docs' MCP server over HTTP. The launcher
 * finds the running designer servers through their discovery files and forwards each request to the one the user works
 * in, so the definition never changes and holds no port or token (VS Code does not pass an extension's secrets to
 * Copilot's native harness). With no server running it still answers.
 */
export function mcpDefinitions(enabled: boolean, dotnet: string, serverPath: string): vscode.McpServerDefinition[] {
  if (!enabled) return [];
  const launcher = join(dirname(serverPath), 'maui-nt-designer-mcp.dll');
  return [
    new vscode.McpStdioServerDefinition('MAUI NT Designer', dotnet, [launcher], {}),
    new vscode.McpHttpServerDefinition('MAUI NT Docs', vscode.Uri.parse(DOCS_MCP_URL)),
  ];
}

/** The definitions for the current settings (none when the server is not found). */
function currentMcpDefinitions(extensionPath: string): vscode.McpServerDefinition[] {
  try {
    const dotnet = designerSetting<string>('dotnetPath', 'dotnet') || 'dotnet';
    return mcpDefinitions(
      vscode.workspace.getConfiguration('mauiNT.designer').get<boolean>('mcp', true),
      dotnet,
      resolveServerPath(designerSetting<string>('serverPath', ''), extensionPath, undefined, dotnet));
  } catch {
    return [];
  }
}

export function activate(context: vscode.ExtensionContext): TestApi | undefined {
  const channel = vscode.window.createOutputChannel('MAUI NT Designer');
  // The template pack: installed when missing or older, and the New Project and New Item commands.
  registerTemplates(context, channel, () => designerSetting<string>('dotnetPath', 'dotnet') || 'dotnet');
  // The .NET SDK and a C# extension (the extension cannot bring them), the debug targets, and F5 in a designer.
  const debuggingHost: DebuggingHost = {
    dotnet: () => designerSetting<string>('dotnetPath', 'dotnet') || 'dotnet',
    log: line => channel.appendLine(line),
    viewType: DesignerEditorProvider.viewType,
    commandPrefix: 'mauint.designer',
    displayName: 'MAUI NT Designer',
  };
  void checkRequirements(context, debuggingHost);
  context.subscriptions.push(...registerDebugging(context, debuggingHost));
  // What the channel shows, kept for the extension's tests only (its text cannot be read through VS Code's API).
  const logLines: string[] = [];
  const testing = context.extensionMode === vscode.ExtensionMode.Test;
  const log = {
    appendLine(line: string): void {
      if (testing) logLines.push(line);
      channel.appendLine(line);
    },
  };
  const clientRoot = vscode.Uri.joinPath(context.extensionUri, 'media', 'client');
  const servers = new ServerManager(context.extensionPath, log);
  const snapping = new SnapMirror({ read: snapSettings, write: writeSnapSettings, log: line => log.appendLine(line) });
  // The designer's problems in the Problems view.
  const problems = vscode.languages.createDiagnosticCollection('mauint');
  const designers = new DesignerEditorProvider(clientRoot, servers, log, snapping, problems);
  const designable = new DesignableFiles();
  context.subscriptions.push(
    channel,
    designable,
    problems,
    servers,
    vscode.window.registerFileDecorationProvider(new ViewDecorationProvider()),
    vscode.window.registerCustomEditorProvider(DesignerEditorProvider.viewType, designers, {
      webviewOptions: { retainContextWhenHidden: true },
      supportsMultipleEditorsPerDocument: false,
    }),
  );

  // Copilot finds the designer's MCP launcher by itself: one stdio definition that does not change while servers come
  // and go (only with the settings).
  const mcpChanged = new vscode.EventEmitter<void>();
  context.subscriptions.push(
    mcpChanged,
    vscode.workspace.onDidChangeConfiguration(e => {
      if (['mcp', 'serverPath', 'dotnetPath'].some(key => e.affectsConfiguration(`mauiNT.designer.${key}`))) mcpChanged.fire();
    }),
    vscode.lm.registerMcpServerDefinitionProvider('mauiNT.designer', {
      onDidChangeMcpServerDefinitions: mcpChanged.event,
      provideMcpServerDefinitions: () => currentMcpDefinitions(context.extensionPath),
    }),
  );

  // The snapping settings changed (Phase 16b): the running servers take them (the mirror sends what differs, once
  // per server, after any write of its own has finished).
  context.subscriptions.push(vscode.workspace.onDidChangeConfiguration(e => {
    if (affectsSnapping(e)) snapping.reconcile();
  }));

  const panels = new Map<PanelKind, PanelViewProvider>();
  for (const kind of ['properties', 'outline', 'toolbox', 'data', 'resources'] as const) {
    const provider = new PanelViewProvider(kind, clientRoot, designers);
    panels.set(kind, provider);
    context.subscriptions.push(vscode.window.registerWebviewViewProvider(`mauintDesigner.${kind}`, provider, { webviewOptions: { retainContextWhenHidden: true } }));
  }
  // The designer toolbar's panel buttons: a view on screen is hidden (as its Hide command does), another one opened, with
  // the focus left in the designer.
  designers.toggleView = async kind => {
    if (panels.get(kind)!.visible) {
      await vscode.commands.executeCommand(`mauintDesigner.${kind}.removeView`);
    } else {
      await vscode.commands.executeCommand(`mauintDesigner.${kind}.focus`);
      await vscode.commands.executeCommand('workbench.action.focusActiveEditorGroup');
    }
  };

  // The MAUI NT views (Properties, Outline, Toolbox, Data, Resources) show only while a MAUI NT designer, or the XAML text
  // of one, is the active editor: with another product's designer active they are not on screen beside its own.
  // Hiding them makes VS Code show another view container in the Side Bar; when they were on screen as the designer went to the
  // background, they come back with it, and the focus stays in the editor.
  let visible: boolean | undefined;
  let shownWhenHidden = false;
  const updateVisible = (): void => {
    const now = designerTabActive(vscode.window.tabGroups.activeTabGroup.activeTab, designers.all.map(d => d.document.uri));
    if (now === visible) return;
    if (visible && !now) shownWhenHidden = [...panels.values()].some(p => p.visible);
    const reveal = now && visible === false && shownWhenHidden;
    visible = now;
    void (async () => {
      await vscode.commands.executeCommand('setContext', VISIBLE_CONTEXT, now);
      if (reveal) {
        shownWhenHidden = false;
        await vscode.commands.executeCommand(`workbench.view.extension.${VIEW_CONTAINER}`);
        await vscode.commands.executeCommand('workbench.action.focusActiveEditorGroup');
      }
    })();
  };
  updateVisible();
  context.subscriptions.push(
    vscode.window.tabGroups.onDidChangeTabs(updateVisible),
    vscode.window.tabGroups.onDidChangeTabGroups(updateVisible),
    designers.onDidChangeActive(updateVisible),
  );

  context.subscriptions.push(
    vscode.commands.registerCommand('mauint.designer.open', async (uri?: vscode.Uri) => {
      const target = uri ?? vscode.window.activeTextEditor?.document.uri;
      if (!target) return;
      // From the command palette on any file: MAUI XAML of a MAUI NT project (or of none) opens at once; other XAML is
      // another designer's (WPF, WinUI) or Microsoft's MAUI tooling's, so the user confirms.
      if (!designable.has(target)) {
        const open = 'Open Anyway';
        const name = target.path.split('/').pop();
        if (await vscode.window.showWarningMessage(`${name} is not MAUI XAML of a MAUI NT project.`, open) !== open) return;
      }
      await vscode.commands.executeCommand('vscode.openWith', target, DesignerEditorProvider.viewType);
    }),
    vscode.commands.registerCommand('mauint.designer.chooseToolboxItems', async () => {
      await vscode.commands.executeCommand('mauintDesigner.toolbox.focus');
      if (!(await panels.get('toolbox')!.chooseItems())) void vscode.window.showInformationMessage('Open a XAML file in the MAUI NT Designer to choose toolbox items.');
    }),
    // Reload Designer (Phase 16p): the server restarts its surface host and loads the document again, as the page's
    // artboard menu and the problems strip's Reload link do. Resolves true when the designer was reloaded.
    vscode.commands.registerCommand('mauint.designer.reload', async (): Promise<boolean> => {
      const designer = designers.active;
      if (!designer?.rpc?.isOpen && await designers.restartActivePanel()) return true;
      if (!designer?.rpc || designer.documentId === undefined) {
        void vscode.window.showInformationMessage('Open a XAML file in the MAUI NT Designer to reload it.');
        return false;
      }

      try {
        // A designer whose server has exited gets a new server; a running one restarts its surface host.
        if (await designers.restart(designer)) return true;
        await designer.rpc.request('document/reload', { documentId: designer.documentId });
        return true;
      } catch (e) {
        void vscode.window.showErrorMessage(`The designer could not be reloaded: ${e instanceof Error ? e.message : String(e)}`);
        return false;
      }
    }),
    // The designer's element tree as the XAML editor's symbols: Outline view, breadcrumbs, Go to Symbol.
    vscode.languages.registerDocumentSymbolProvider({ pattern: '**/*.xaml' }, new XamlSymbolProvider(designers), { label: 'MAUI NT Designer' }),
    vscode.commands.registerCommand('mauint.designer.showSource', async () => {
      const designer = designers.active;
      if (designer) await designer.showSource();
    }),
  );

  // A status bar item while a designer is active: it names the designer and opens the XAML beside it.
  const status = vscode.window.createStatusBarItem('mauint.designer.status', vscode.StatusBarAlignment.Right, 100);
  status.name = 'MAUI NT Designer';
  status.text = '$(layout) MAUI NT Designer';
  status.tooltip = 'MAUI NT Designer: show the XAML source';
  status.command = 'mauint.designer.showSource';
  const updateStatus = (): void => {
    if (designers.active) status.show();
    else status.hide();
  };
  updateStatus();
  context.subscriptions.push(status, designers.onDidChangeActive(updateStatus));

  if (context.extensionMode !== vscode.ExtensionMode.Test) return undefined;
  return {
    designers,
    designable,
    panels,
    snapping,
    logLines,
    mcpDefinitions: () => currentMcpDefinitions(context.extensionPath),
    revealSource,
    get serverPath() {
      return resolveServerPath(designerSetting<string>('serverPath', ''), context.extensionPath);
    },
  };
}

export function deactivate(): void {
  // The servers stop with the extension's subscriptions (and with --parent-pid if VS Code is killed).
}

/** The context key that shows the MAUI NT views (package.json `when`). */
export const VISIBLE_CONTEXT = 'mauintDesigner.visible';

/** The designer's view container in the Activity Bar (package.json `viewsContainers.activitybar`). */
export const VIEW_CONTAINER = 'mauintDesigner';

/**
 * Whether a tab is a MAUI NT designer, or the text editor of a XAML file whose designer is open (its views stay with it,
 * as Visual Studio's do in the XAML view).
 */
export function designerTabActive(tab: vscode.Tab | undefined, designed: readonly vscode.Uri[]): boolean {
  const input = tab?.input;
  if (input instanceof vscode.TabInputCustom) return input.viewType === DesignerEditorProvider.viewType;
  if (input instanceof vscode.TabInputText) return designed.some(u => u.toString() === input.uri.toString());
  return false;
}
