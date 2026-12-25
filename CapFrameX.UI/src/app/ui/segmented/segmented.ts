import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

/** One choice. */
export interface SegmentedOption {
  readonly id: string;
  readonly label: string;
}

/**
 * A choice of one out of a few, all of them visible.
 *
 * A radio group to a screen reader and to the keyboard: one stop in the tab order, the arrow keys
 * inside it. Its shape is the skin's - a trough with a raised segment, libadwaita's toggle group,
 * or Breeze's row of joined buttons with the chosen one tinted.
 */
@Component({
  selector: 'cx-segmented',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.stretch]': 'stretch()' },
  template: `
    <div role="radiogroup" [attr.aria-label]="label()">
      @for (option of options(); track option.id) {
        <button
          type="button"
          role="radio"
          [class.active]="option.id === selected()"
          [attr.aria-checked]="option.id === selected()"
          [attr.tabindex]="option.id === focusable() ? 0 : -1"
          (click)="selectedChange.emit(option.id)"
          (keydown.arrowright)="move(1, $event)"
          (keydown.arrowleft)="move(-1, $event)"
        >
          {{ option.label }}
        </button>
      }
    </div>
  `,
  styles: `
    :host {
      display: inline-block;
      flex: none;
    }

    [role='radiogroup'] {
      display: inline-flex;
      gap: 2px;
      padding: 2px;
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius);
      background: var(--cx-bg-inset);
    }

    button {
      height: 24px;
      padding: 0 var(--cx-space-4);
      border: 0;
      border-radius: calc(var(--cx-radius) - 2px);
      background: transparent;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      font-weight: var(--cx-weight-medium);
      white-space: nowrap;
      cursor: pointer;
    }

    button:hover {
      color: var(--cx-text);
    }

    /* Across the whole width, the options sharing it: a row of its own above a list. */
    :host(.stretch) {
      display: block;
    }

    :host(.stretch) [role='radiogroup'] {
      display: flex;
    }

    /* The width is shared out, so the space beside a label is only what it needs at least. */
    :host(.stretch) button {
      flex: 1;
      padding: 0 var(--cx-space-2);
    }

    button.active {
      background: var(--cx-bg-raised);
      box-shadow: 0 1px 2px rgb(0 0 0 / 0.22);
      color: var(--cx-text);
    }

    /* GNOME: a toggle group - a borderless trough, the chosen segment lighter than it. */
    :host-context([data-cx-skin='gnome']) [role='radiogroup'] {
      padding: 3px;
      border: 0;
      background: var(--cx-hover-strong);
    }

    :host-context([data-cx-skin='gnome']) button {
      border-radius: 6px;
      font-weight: 600;
    }

    :host-context([data-cx-skin='gnome']) button.active {
      background: var(--cx-line-strong);
      box-shadow: none;
    }

    :host-context([data-cx-skin='gnome'][data-cx-theme='light']) button.active {
      background: #ffffff;
      box-shadow: 0 1px 3px rgb(0 0 6 / 0.18);
    }

    /* KDE Plasma: joined buttons, the chosen one tinted with the accent and outlined in it. */
    :host-context([data-cx-skin='kde']) [role='radiogroup'] {
      gap: 0;
      padding: 0;
      border: 0;
      background: transparent;
    }

    :host-context([data-cx-skin='kde']) button {
      height: 28px;
      margin-left: -1px;
      border: 1px solid var(--cx-line-strong);
      border-radius: 0;
      background: var(--cx-bg-raised);
    }

    :host-context([data-cx-skin='kde']) button:first-child {
      margin-left: 0;
      border-radius: 5px 0 0 5px;
    }

    :host-context([data-cx-skin='kde']) button:last-child {
      border-radius: 0 5px 5px 0;
    }

    :host-context([data-cx-skin='kde']) button.active {
      position: relative;
      border-color: var(--cx-line-accent);
      background: var(--cx-bg-accent);
      box-shadow: none;
    }
  `,
})
export class Segmented {
  readonly options = input.required<readonly SegmentedOption[]>();
  readonly selected = input.required<string>();
  readonly label = input('Options');

  /** Whether it spans the width it is given, the options sharing it evenly. */
  readonly stretch = input(false);

  readonly selectedChange = output<string>();

  /**
   * The option the Tab key reaches: the chosen one, or the first while none is - a group without
   * a stop in the tab order could not be reached from the keyboard at all.
   */
  protected readonly focusable = computed(() => {
    const options = this.options();

    return options.some((option) => option.id === this.selected()) ? this.selected() : options[0]?.id;
  });

  protected move(step: number, event: Event): void {
    const options = this.options();
    const current = options.findIndex((option) => option.id === this.selected());

    if (current < 0) {
      return;
    }

    const next = (current + step + options.length) % options.length;

    this.selectedChange.emit(options[next].id);
    focusSibling(event, next);
  }
}

/** Moves the keyboard to the button at that place: in a radio group it goes with the choice. */
function focusSibling(event: Event, index: number): void {
  (event.currentTarget as HTMLElement).parentElement?.querySelectorAll<HTMLElement>('button')[index]?.focus();
}
