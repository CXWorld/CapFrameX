import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, effect, inject, input, signal, untracked } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { Icon } from '../../ui/icon/icon';
import { OverlayPictures } from './overlay-pictures';
import { OverlayEntry } from './overlay-store';

/**
 * The picture of a design in the list: its upper part in its full width.
 *
 * Whole designs are tall and narrow, and shrunk to the height of a row they all look the same; the
 * head of one, with its colours and its first readings, does not. A flat design shows whole.
 *
 * Asked for when the row is scrolled into view. Decoration: the row says the name.
 */
@Component({
  selector: 'cx-overlay-thumb',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { class: 'cx-overlay-thumb', 'aria-hidden': 'true' },
  template: `
    @if (url(); as url) {
      <img [src]="url" alt="" />
    } @else {
      <cx-icon name="eye" [size]="15" />
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      align-items: center;
      /* A design taller than the box starts at its top; a flatter one lies in the middle. */
      justify-content: safe center;
      width: var(--cx-thumb-width, 68px);
      height: var(--cx-thumb-height, 46px);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius-sm);
      /* What the overlay lies on in a game, in either theme: designs are drawn for that. */
      background: #1d232d;
      color: #8893a5;
      overflow: hidden;
    }

    img {
      display: block;
      flex: none;
      width: 100%;
      height: auto;
    }
  `,
})
export class OverlayThumb {
  private readonly pictures = inject(OverlayPictures);
  private readonly capabilities = inject(Capabilities);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly entry = input.required<OverlayEntry>();

  private readonly seen = signal(false);

  protected readonly url = computed(() => {
    const entry = this.entry();

    // A changed design has its picture in another signal.
    return untracked(() => this.pictures.of(entry))();
  });

  constructor() {
    const destroyed = inject(DestroyRef);

    afterNextRender(() => {
      if (typeof IntersectionObserver === 'undefined') {
        this.seen.set(true);

        return;
      }

      const observer = new IntersectionObserver((entries) => this.seen.set(entries[entries.length - 1].isIntersecting));

      observer.observe(this.host.nativeElement);
      destroyed.onDestroy(() => observer.disconnect());
    });

    effect(() => {
      const entry = this.entry();

      if (this.seen() && this.capabilities.available('overlay.preview')) {
        untracked(() => this.pictures.want(entry));
      }
    });
  }
}
