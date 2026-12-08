import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';

import { ListWidth } from './list-width';

/** How far an arrow key moves the edge, and with Shift held. */
const STEP = 8;
const LARGE_STEP = 40;

/**
 * The right edge of the context list, which can be dragged (UI plan 2.2).
 *
 * A window splitter in the ARIA sense: focusable, the arrow keys move it, Home and End go to the
 * limits, and Enter - like a double click - puts it back where the skin has it. It lies over the
 * list's border, not beside it, so the layout of the views does not change for it.
 *
 * In the tab order it comes after the workspace: a stop between the rail and the list would be
 * passed on every way into the list, and resizing is the rarer errand.
 */
@Component({
  selector: 'cx-list-splitter',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    role: 'separator',
    tabindex: '0',
    'aria-orientation': 'vertical',
    'aria-label': 'Width of the list',
    'aria-controls': 'cx-workspace',
    '[attr.aria-valuenow]': 'list.width()',
    '[attr.aria-valuemin]': 'minimum',
    '[attr.aria-valuemax]': 'maximum',
    '[attr.aria-valuetext]': "list.width() + ' pixels'",
    '[class.dragging]': 'dragging()',
    title: 'Drag to resize the list, double-click to reset it',
    '(pointerdown)': 'start($event)',
    '(pointermove)': 'drag($event)',
    '(pointerup)': 'stop($event)',
    '(pointercancel)': 'stop($event)',
    '(dblclick)': 'list.reset()',
    '(keydown)': 'key($event)',
  },
  template: '',
  styles: `
    :host {
      position: absolute;
      z-index: 2;
      top: 0;
      bottom: 0;
      left: calc(var(--cx-rail-width) + var(--cx-list-width) - 4px);
      width: 7px;
      cursor: col-resize;
      touch-action: none;
    }

    /* The line it draws over the list's border while it is hovered, held or has the keyboard. */
    :host::after {
      position: absolute;
      top: 0;
      bottom: 0;
      left: 3px;
      width: 2px;
      background: transparent;
      content: '';
      transition: background-color 120ms;
    }

    :host(:hover)::after,
    :host(.dragging)::after,
    :host(:focus-visible)::after {
      background: var(--cx-line-accent);
    }

    :host(:focus-visible) {
      outline: 0;
    }

    :host(:focus-visible)::after {
      background: var(--cx-text-accent);
    }
  `,
})
export class ListSplitter {
  protected readonly list = inject(ListWidth);

  protected readonly minimum = ListWidth.Minimum;
  protected readonly maximum = ListWidth.Maximum;
  protected readonly dragging = signal(false);

  private origin = 0;
  private startWidth = 0;

  protected start(event: PointerEvent): void {
    if (event.button !== 0) {
      return;
    }

    // Holding the pointer keeps the resize cursor over whatever it passes, and the prevented
    // default keeps the text it passes from being selected.
    event.preventDefault();
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    this.origin = event.clientX;
    this.startWidth = this.list.width();
    this.dragging.set(true);
  }

  protected drag(event: PointerEvent): void {
    if (this.dragging()) {
      this.list.set(this.startWidth + event.clientX - this.origin, false);
    }
  }

  protected stop(event: PointerEvent): void {
    if (!this.dragging()) {
      return;
    }

    (event.currentTarget as HTMLElement).releasePointerCapture?.(event.pointerId);
    this.dragging.set(false);
    this.list.remember();
  }

  protected key(event: KeyboardEvent): void {
    const step = event.shiftKey ? LARGE_STEP : STEP;

    switch (event.key) {
      case 'ArrowLeft':
        this.list.set(this.list.width() - step);
        break;
      case 'ArrowRight':
        this.list.set(this.list.width() + step);
        break;
      case 'Home':
        this.list.set(ListWidth.Minimum);
        break;
      case 'End':
        this.list.set(ListWidth.Maximum);
        break;
      case 'Enter':
        this.list.reset();
        break;
      default:
        return;
    }

    event.preventDefault();
  }
}
