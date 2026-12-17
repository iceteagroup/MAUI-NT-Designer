// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { spawn, type ChildProcess } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import * as vscode from 'vscode';
import { bundledServer, findProject, installedRuntime } from './projects';
import { RpcClient } from './rpc';
import { snapArguments, snapSettings } from './snapping';

/** A running designer server: one per project (or one for XAML files outside any project). */
export interface DesignerServer {
  readonly port: number;
  readonly token: string;
  /** Whether it serves the MCP endpoint (mauiNT.designer.mcp when it started). */
  readonly mcp: boolean;
  readonly project: string | undefined;
  readonly exited: Promise<number | null>;
  /** The server's process id. */
  readonly pid: number | undefined;
}

/** One entry of the server's log (`log/entry`, Phase 16r): names, paths, positions and codes, never file contents. */
export interface LogEntry {
  level: string;
  category: string;
  message: string;
  time: string;
}

/** The output channel's line for a log entry: `[warning] Category: message`. */
export function logLine(entry: LogEntry): string {
  return `[${entry.level}] ${entry.category}: ${entry.message}`;
}

/** The settings that name a program to run: only the user's own settings set them, never a workspace's. */
const machineSettings = new Set(['serverPath', 'dotnetPath']);

/**
 * A setting of the `mauiNT.designer` section. serverPath, dotnetPath and logLevel were `mauintDesigner.*` before: a value
 * the user set under the old name (in their user settings) is still read when the new one is not set. serverPath and
 * dotnetPath (machine scope) are read from the user settings only, so a workspace cannot choose what runs.
 */
export function designerSetting<T>(key: string, fallback: T): T {
  const inspected = vscode.workspace.getConfiguration('mauiNT.designer').inspect<T>(key);
  const set = machineSettings.has(key)
    ? inspected?.globalValue
    : inspected && (inspected.workspaceFolderValue ?? inspected.workspaceValue ?? inspected.globalValue);
  if (set !== undefined) return set;
  const oldSet = vscode.workspace.getConfiguration('mauintDesigner').inspect<T>(key)?.globalValue;
  return oldSet !== undefined ? oldSet : (inspected?.defaultValue ?? fallback);
}

/** How long a server has to report its port before it is given up. */
export const startTimeoutMs = 60_000;

/** The level `log/subscribe` and `--log-level` take for the `mauiNT.designer.logLevel` setting (Information, Warning, ...). */
export function subscribeLevel(setting: string): string {
  const level = setting.toLowerCase();
  return ['trace', 'debug', 'information', 'warning', 'error', 'critical'].includes(level) ? level : 'information';
}

/**
 * Starts designer servers with `dotnet` (`--host vscode --port 0 --parent-pid`), passes each a random session token in
 * `MAUINT_DESIGNER_TOKEN` and reads the port from the first stdout line. Until the server is up its stderr goes to the
 * output channel; then a connection of the extension's own subscribes to the server's log (`log/subscribe`, Phase 16r)
 * at the configured level and writes each `log/entry` there. Neither ever contains file contents.
 */
export class ServerManager implements vscode.Disposable {
  private readonly servers = new Map<string, Promise<DesignerServer>>();
  private readonly processes = new Set<ChildProcess>();
  // The connections that receive the servers' logs (Phase 16r).
  private readonly connections = new Set<RpcClient>();
  private readonly running = new Map<string, DesignerServer>();
  private readonly changed = new vscode.EventEmitter<void>();
  private isDisposed = false;

  /** Fires when a server starts or stops (the MCP server definitions change). */
  readonly onDidChange = this.changed.event;

  constructor(private readonly extensionPath: string, private readonly log: Pick<vscode.OutputChannel, 'appendLine'>) {}

  /** The servers that are running, by project ('' for files outside a project). */
  get all(): readonly DesignerServer[] {
    return [...this.running.values()];
  }

  /** The server for the project that contains a XAML file, started on first use. */
  async forFile(file: string): Promise<DesignerServer> {
    const project = findProject(file);
    const key = project ?? '';
    let server = this.servers.get(key);
    if (!server) {
      server = this.start(project);
      this.servers.set(key, server);
      void server.then(s => {
        this.running.set(key, s);
        this.changed.fire();
        return s.exited;
      }, () => undefined).finally(() => {
        if (this.servers.get(key) === server) this.servers.delete(key);
        if (this.running.delete(key)) this.changed.fire();
      });
    }

    return server;
  }

  /** Whether the manager was disposed (the extension is stopping): a server that exits then is not restarted. */
  get disposed(): boolean {
    return this.isDisposed;
  }

  dispose(): void {
    this.isDisposed = true;
    for (const c of this.connections) c.close();
    this.connections.clear();
    for (const p of this.processes) p.kill();
    this.processes.clear();
    this.servers.clear();
    this.running.clear();
    this.changed.dispose();
  }

  private async start(project: string | undefined): Promise<DesignerServer> {
    const dotnet = designerSetting<string>('dotnetPath', 'dotnet') || 'dotnet';
    const serverPath = resolveServerPath(designerSetting<string>('serverPath', ''), this.extensionPath, project, dotnet);
    const args = ['--host', 'vscode', '--port', '0', '--parent-pid', String(process.pid), '--log-level', subscribeLevel(String(designerSetting<string>('logLevel', 'Information')))];
    if (project) args.push('--project', project);
    const mcp = vscode.workspace.getConfiguration('mauiNT.designer').get<boolean>('mcp', true);
    if (mcp) args.push('--mcp');
    args.push(...snapArguments(snapSettings()));
    // Tests keep the designer's settings (Choose Items) in a folder of their own, never the user's.
    const settingsDir = process.env.MAUINT_DESIGNER_SETTINGS_DIR;
    if (settingsDir) args.push('--settings-dir', settingsDir);
    const token = randomBytes(32).toString('base64url');
    const env = { ...process.env, MAUINT_DESIGNER_TOKEN: token };
    const child = serverPath.endsWith('.dll')
      ? spawn(dotnet, [serverPath, ...args], { env, stdio: ['ignore', 'pipe', 'pipe'] })
      : spawn(serverPath, args, { env, stdio: ['ignore', 'pipe', 'pipe'] });
    this.processes.add(child);
    this.log.appendLine(`Starting the designer server${project ? ` for ${project}` : ''}.`);
    let subscribed = false;
    // The last lines of stderr, shown when the server fails after its log moved to the subscription (a crash dump).
    const tail: string[] = [];
    createInterface({ input: child.stderr! }).on('line', line => {
      if (!subscribed) this.log.appendLine(line);
      tail.push(line);
      if (tail.length > 40) tail.shift();
    });
    const exited = new Promise<number | null>(resolve => {
      child.once('exit', code => {
        this.processes.delete(child);
        if (subscribed && code !== 0 && code !== null && tail.length > 0) {
          this.log.appendLine('The designer server\'s last output:');
          for (const line of tail) this.log.appendLine(line);
        }
        this.log.appendLine(`The designer server exited with code ${code}.`);
        resolve(code);
      });
      child.once('error', e => {
        this.processes.delete(child);
        this.log.appendLine(`The designer server could not start: ${e.message}`);
        resolve(null);
      });
    });

    // The first stdout line is {"port":n}; a server that does not say it in time, or says something else, is stopped.
    let timer: NodeJS.Timeout | undefined;
    let port: number;
    try {
      const firstLine = await Promise.race([
        new Promise<string>(resolve => createInterface({ input: child.stdout! }).once('line', resolve)),
        exited.then(code => {
          throw new Error(`The designer server exited (code ${code}) before it started. See the "MAUI NT Designer" output.`);
        }),
        new Promise<never>((_, reject) => {
          timer = setTimeout(() => reject(new Error(`The designer server did not start within ${startTimeoutMs / 1000} seconds. See the "MAUI NT Designer" output.`)), startTimeoutMs);
        }),
      ]);
      const parsed = JSON.parse(firstLine) as { port?: unknown };
      if (typeof parsed.port !== 'number') throw new Error(`The designer server did not report its port: ${firstLine.slice(0, 200)}`);
      port = parsed.port;
    } catch (e) {
      child.kill();
      throw e instanceof SyntaxError ? new Error(`The designer server did not report its port: ${e.message}`) : e;
    } finally {
      if (timer) clearTimeout(timer);
    }
    try {
      const logs = await RpcClient.connect(port, token);
      logs.on('log/entry', entry => this.log.appendLine(logLine(entry as LogEntry)));
      logs.notify('log/subscribe', { level: subscribeLevel(designerSetting<string>('logLevel', 'Information')) });
      subscribed = true;
      this.connections.add(logs);
      void exited.then(() => {
        this.connections.delete(logs);
        logs.close();
      });
    } catch (e) {
      this.log.appendLine(`The designer server's log is not shown here: ${e instanceof Error ? e.message : String(e)}`);
    }

    return { port, token, project, exited, mcp, pid: child.pid };
  }
}

/**
 * The configured server, else MAUINT_DESIGNER_SERVER (tests, development), else the server bundled in `server/` for the
 * project's framework (`server/net10.0/`, projects.ts).
 */
export function resolveServerPath(configured: string, extensionPath: string, project?: string, dotnet = 'dotnet'): string {
  const found = [configured, process.env.MAUINT_DESIGNER_SERVER ?? ''].find(c => c && existsSync(c))
    ?? bundledServer(join(extensionPath, 'server'), project, version => installedRuntime(version, dotnet));
  if (!found) {
    throw new Error('The designer server was not found. Set "mauiNT.designer.serverPath" to MauiNT.Designer.Server.dll.');
  }

  return found;
}
