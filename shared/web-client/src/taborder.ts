// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import type { OutlineNode } from '../../protocol-ts/src/protocol';
import type { DesignerConnection } from './connection';
import type { View } from './view';

/**
 * The tab order view: a numbered badge on every control Tab reaches, showing its Tab order (or "–" when it uses the
 * document order). Clicking the badges in sequence sets 0, 1, 2, ... in that order. .NET MAUI has no TabIndex: MAUI NT's
 * Tab order is the attached <c>MgSemanticProperties.TabIndex</c> (written with an <c>mg</c> clr-namespace prefix).
 */
export class TabOrderView {
  private next = 0;
  private active = false;

  constructor(
    private readonly connection: DesignerConnection,
    private readonly documentId: number,
    private readonly layer: HTMLElement,
    private readonly onError: (message: string) => void,
    private readonly view: View,
  ) {
    layer.hidden = true;
    view.onChange(() => this.update(this.nodes));
  }

  private nodes: readonly OutlineNode[] = [];

  get isActive(): boolean {
    return this.active;
  }

  /** Turns the view on (numbering restarts at 0) or off. */
  setActive(active: boolean, nodes: readonly OutlineNode[]): void {
    this.active = active;
    this.next = 0;
    this.layer.hidden = !active;
    this.layer.dataset.next = '0';
    this.update(nodes);
  }

  /** Redraws the badges from a fresh outline. */
  update(nodes: readonly OutlineNode[]): void {
    this.nodes = nodes;
    this.layer.replaceChildren();
    if (!this.active) return;
    for (const node of nodes) {
      if (!node.isTabStop || !node.bounds) continue;
      const badge = document.createElement('button');
      badge.type = 'button';
      badge.className = 'tab-badge';
      badge.dataset.id = node.componentId;
      badge.textContent = node.tabIndex === undefined || node.tabIndex === null ? '–' : String(node.tabIndex);
      badge.title = `${node.name ?? node.typeName}: TabIndex ${badge.textContent}`;
      const at = this.view.toScreen(node.bounds.x, node.bounds.y);
      badge.style.left = `${at.x}px`;
      badge.style.top = `${at.y}px`;
      badge.addEventListener('click', () => void this.assign(node.componentId));
      this.layer.append(badge);
    }
  }

  private async assign(componentId: string): Promise<void> {
    const value = this.next++;
    this.layer.dataset.next = String(this.next);
    try {
      await this.connection.request('property/set', { documentId: this.documentId, componentIds: [componentId], name: 'MgSemanticProperties.TabIndex', text: String(value) });
    } catch (e) {
      this.onError(e instanceof Error ? e.message : String(e));
    }
  }
}
