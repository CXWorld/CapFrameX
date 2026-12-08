import { DOCUMENT, Injectable, computed, inject, signal } from '@angular/core';

/**
 * How wide the context list is (UI plan 2.2).
 *
 * One width for every view that has a list: the record library is the list of four views, and a
 * list that changed its width with every view would look like a bug. Until the user drags it, the
 * width is the token's (`--cx-list-width`), so a skin may set its own default; a width the user
 * chose is kept in the page's storage, because it belongs to this window on this screen rather
 * than to the user's settings.
 */
@Injectable({ providedIn: 'root' })
export class ListWidth {
  /** Narrower, and a record's name is shorter than its average and its sparkline beside it. */
  static readonly Minimum = 220;

  /** Wider, and the smallest full window (1280 pixels) keeps less than 800 for the workspace. */
  static readonly Maximum = 420;

  /** The width of the list where the tokens cannot be read. */
  static readonly Fallback = 272;

  /** Where the chosen width is kept. */
  static readonly StorageKey = 'cx.list-width';

  private readonly document = inject(DOCUMENT);

  /** The width the tokens give the list: what a double click goes back to. */
  readonly standard = this.tokenWidth();

  /** The width the user chose, in pixels, or nothing for the token's. */
  readonly chosen = signal<number | null>(this.remembered());

  /** The width in force, in pixels. */
  readonly width = computed(() => this.chosen() ?? this.standard);

  /** Sets a width, held within the limits; `remember` writes it down for the next start. */
  set(width: number, remember = true): void {
    const held = clamp(Math.round(width));

    this.chosen.set(held);

    if (remember) {
      this.store(String(held));
    }
  }

  /** Writes down the width in force, at the end of a drag. */
  remember(): void {
    const chosen = this.chosen();

    if (chosen !== null) {
      this.store(String(chosen));
    }
  }

  /** Back to the token's width. */
  reset(): void {
    this.chosen.set(null);
    this.store(null);
  }

  private store(value: string | null): void {
    try {
      const storage = this.document.defaultView?.localStorage;

      if (value === null) {
        storage?.removeItem(ListWidth.StorageKey);
      } else {
        storage?.setItem(ListWidth.StorageKey, value);
      }
    } catch {
      // A page without storage starts at the default width next time.
    }
  }

  private tokenWidth(): number {
    const root = this.document.documentElement;
    const value = parseFloat(this.document.defaultView?.getComputedStyle(root).getPropertyValue('--cx-list-width') ?? '');

    return value > 0 ? value : ListWidth.Fallback;
  }

  private remembered(): number | null {
    try {
      const value = Number(this.document.defaultView?.localStorage.getItem(ListWidth.StorageKey));

      return value > 0 ? clamp(value) : null;
    } catch {
      return null;
    }
  }
}

function clamp(width: number): number {
  return Math.min(ListWidth.Maximum, Math.max(ListWidth.Minimum, width));
}
