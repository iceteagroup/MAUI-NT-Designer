// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

/** Width kept free for the selection info before the toolbar gets compact. */
export const SELECTION_INFO_MIN_PIXELS = 160;

/** Width kept free for the selection info in a compact toolbar, before commands start moving into the overflow menu. */
export const COMPACT_SELECTION_INFO_PIXELS = 100;

/**
 * The toolbar: commands on the left, the selection info after them, and an overflow button at the right end.
 * When the commands do not fit, the toolbar first gets compact (`data-compact`: the zoom slider goes, the zoom buttons
 * and presets stay, and the selection info gets less room); commands that still do not fit move, in order from the
 * right, into the overflow menu, where they keep working (the same elements are moved, not copied).
 */
export class Toolbar {
  private readonly items: HTMLElement[];

  constructor(
    private readonly bar: HTMLElement,
    private readonly commands: HTMLElement,
    private readonly more: HTMLButtonElement,
    private readonly menu: HTMLElement,
  ) {
    this.items = [...commands.querySelectorAll<HTMLElement>(':scope > .tb-item')];
    more.addEventListener('click', e => {
      e.stopPropagation();
      this.setMenuOpen(menu.hidden);
    });
    document.addEventListener('pointerdown', e => {
      if (!menu.hidden && !menu.contains(e.target as Node) && e.target !== more) this.setMenuOpen(false);
    });
    document.addEventListener('keydown', e => {
      if (e.key === 'Escape' && !menu.hidden) this.setMenuOpen(false);
    });
    // The bar's width, and each command's own (a label or a selector that changes): fitted again in the next frame.
    let queued = false;
    const observer = new ResizeObserver(() => {
      if (queued) return;
      queued = true;
      requestAnimationFrame(() => {
        queued = false;
        this.layout();
      });
    });
    observer.observe(bar);
    for (const item of this.items) observer.observe(item);
    this.layout();
  }

  /** Re-fits the commands; call after a command's width changes. */
  layout(): void {
    // Only the commands in the menu come back (in order: they are the last ones), so that a focused command in the bar
    // keeps its focus; one in the menu that stays there gets it back.
    const focused = document.activeElement instanceof HTMLElement ? document.activeElement : undefined;
    for (const item of this.items) if (item.parentElement !== this.commands) this.commands.append(item);
    this.more.hidden = true;
    delete this.bar.dataset.compact;
    const style = getComputedStyle(this.bar);
    const gap = parseFloat(getComputedStyle(this.commands).columnGap) || 0;
    const width = this.bar.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    const measure = (): number[] => this.items.map(i => i.getBoundingClientRect().width);
    const sum = (widths: number[]): number => widths.reduce((a, w) => a + w + gap, 0);
    if (sum(measure()) <= width - SELECTION_INFO_MIN_PIXELS) {
      this.fitted(focused);
      return;
    }

    this.bar.dataset.compact = 'true';
    const widths = measure();
    if (sum(widths) <= width - COMPACT_SELECTION_INFO_PIXELS) {
      this.fitted(focused);
      return;
    }

    this.more.hidden = false;
    const available = width - COMPACT_SELECTION_INFO_PIXELS - this.more.getBoundingClientRect().width - gap;
    let used = 0;
    let fit = 0;
    while (fit < this.items.length && used + widths[fit]! + gap <= available) {
      used += widths[fit]! + gap;
      fit++;
    }

    for (const item of this.items.slice(fit)) this.menu.append(item);
    this.bar.dataset.overflow = String(this.items.length - fit);
    Toolbar.refocus(focused);
  }

  private static refocus(focused: HTMLElement | undefined): void {
    if (focused && focused !== document.activeElement && focused.isConnected) focused.focus();
  }

  // Every command is in the bar.
  private fitted(focused: HTMLElement | undefined): void {
    Toolbar.refocus(focused);
    this.setMenuOpen(false);
    this.bar.dataset.overflow = '0';
  }

  private setMenuOpen(open: boolean): void {
    this.menu.hidden = !open;
    this.more.setAttribute('aria-expanded', String(open));
  }
}
