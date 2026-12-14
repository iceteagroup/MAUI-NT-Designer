// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import type { DesignerConnection } from './connection';
import { ContextMenu, type MenuEntry } from './contextmenu';
import type { PreviewOptionsResult, PreviewSettings } from '../../protocol-ts/src/protocol';

/**
 * The preview menu of the toolbar (M5): the device a page is shown on, the platform and idiom the XAML sees
 * (OnPlatform, OnIdiom), the app theme (light or dark) and the MAUI NT theme. The server keeps them per user and shows
 * every document with them (its surface host restarts); a change from another page or IDE arrives as `preview/changed`.
 * The button carries the current values (`data-device`, `data-platform`, `data-idiom`, `data-app-theme`,
 * `data-nt-theme`) and names them in its tooltip.
 */
export class PreviewMenu {
  private readonly menu = new ContextMenu();
  private options: PreviewOptionsResult | undefined;

  constructor(
    private readonly connection: DesignerConnection,
    private readonly button: HTMLButtonElement,
    private readonly onError: (message: string) => void,
  ) {
    button.addEventListener('click', e => {
      e.stopPropagation();
      if (this.menu.isOpen) {
        this.menu.hide();
        return;
      }

      void this.open();
    });
    connection.onNotification('preview/changed', p => this.show(p.settings));
    void this.read();
  }

  /** Reads the settings and their choices from the server and shows them. */
  async read(): Promise<void> {
    try {
      this.options = await this.connection.request('preview/options', {});
      this.show(this.options.settings);
    } catch (e) {
      this.onError(e instanceof Error ? e.message : String(e));
    }
  }

  private show(settings: PreviewSettings): void {
    if (this.options) this.options = { ...this.options, settings };
    const b = this.button.dataset;
    b.device = settings.device;
    b.platform = settings.platform;
    b.idiom = settings.idiom;
    b.appTheme = settings.appTheme;
    b.ntTheme = settings.ntTheme;
    const device = this.options?.devices.find(d => d.id === settings.device)?.displayName ?? settings.device;
    this.button.title = `Preview: ${device}; platform ${settings.platform}, idiom ${settings.idiom}; ${settings.appTheme} app theme; ${settings.ntTheme} theme`;
  }

  private async open(): Promise<void> {
    await this.read();
    const o = this.options;
    if (!o) return;
    const s = o.settings;
    const choices = (key: string, values: readonly string[], current: string, label: (v: string) => string = v => v): MenuEntry[] =>
      values.map(v => ({ command: `${key}:${v}`, label: label(v), checked: v === current }));
    const entries: MenuEntry[] = [
      { command: '', label: 'Device', submenu: o.devices.map(d => ({ command: `device:${d.id}`, label: d.displayName, checked: d.id === s.device })) },
      { command: '', label: 'Platform', submenu: choices('platform', o.platforms, s.platform, v => (v === 'Default' ? 'Default (MAUI NT\'s)' : v)) },
      { command: '', label: 'Idiom', submenu: choices('idiom', o.idioms, s.idiom, v => (v === 'Default' ? 'Default (MAUI NT\'s)' : v)) },
      { command: '', label: 'App theme', submenu: choices('appTheme', o.appThemes, s.appTheme) },
      { command: '', label: 'MAUI NT theme', submenu: choices('ntTheme', o.ntThemes, s.ntTheme) },
    ];
    const r = this.button.getBoundingClientRect();
    this.button.setAttribute('aria-expanded', 'true');
    this.menu.open(entries, r.left, r.bottom, command => void this.run(command));
    const collapse = (): void => {
      if (this.menu.isOpen) return;
      this.button.setAttribute('aria-expanded', 'false');
      document.removeEventListener('pointerup', collapse, true);
      document.removeEventListener('keyup', collapse, true);
    };
    document.addEventListener('pointerup', collapse, true);
    document.addEventListener('keyup', collapse, true);
  }

  private async run(command: string): Promise<void> {
    this.menu.hide();
    this.button.setAttribute('aria-expanded', 'false');
    const colon = command.indexOf(':');
    if (colon < 0) return;
    const key = command.slice(0, colon);
    const value = command.slice(colon + 1);
    if (!['device', 'platform', 'idiom', 'appTheme', 'ntTheme'].includes(key)) return;
    this.button.dataset.busy = 'true';
    document.body.dataset.reloading = 'true';
    try {
      await this.connection.request('preview/set', { [key]: value });
    } catch (e) {
      this.onError(e instanceof Error ? e.message : String(e));
    } finally {
      delete this.button.dataset.busy;
      delete document.body.dataset.reloading;
    }

    await this.read();
  }
}
