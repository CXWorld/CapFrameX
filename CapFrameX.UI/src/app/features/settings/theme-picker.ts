import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

interface ThemeChoice {
  readonly id: string;
  readonly label: string;
}

const CHOICES: readonly ThemeChoice[] = [
  { id: 'system', label: 'System' },
  { id: 'light', label: 'Light' },
  { id: 'dark', label: 'Dark' },
];

/**
 * The theme, as three small pictures of the window (the mockup's Appearance page).
 *
 * A radio group to a screen reader and to the keyboard: one stop in the tab order, the arrow keys
 * inside it. Each picture shows its theme whatever the theme in force is, so its colours are the
 * themes' own surfaces - the values `tokens.css` gives the window, the rail and the list in light
 * and in dark - rather than tokens, which only ever hold the theme in force.
 */
@Component({
  selector: 'cx-theme-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div role="radiogroup" aria-label="Theme">
      @for (choice of choices; track choice.id) {
        <button
          type="button"
          role="radio"
          [class]="choice.id"
          [class.active]="choice.id === selected()"
          [attr.aria-checked]="choice.id === selected()"
          [attr.tabindex]="choice.id === selected() ? 0 : -1"
          (click)="selectedChange.emit(choice.id)"
          (keydown.arrowright)="move(1, $event)"
          (keydown.arrowleft)="move(-1, $event)"
        >
          <span class="picture" aria-hidden="true">
            <i class="rail"></i>
            <i class="list"></i>
            <i class="view"></i>
          </span>
          {{ choice.label }}
        </button>
      }
    </div>
  `,
  styles: `
    :host {
      display: block;

      --light-window: #ffffff;
      --light-rail: #eef0f4;
      --light-list: #f6f7f9;
      --dark-window: #0f1115;
      --dark-rail: #0b0d10;
      --dark-list: #171b22;
    }

    [role='radiogroup'] {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: var(--cx-space-4);
    }

    button {
      display: grid;
      gap: 7px;
      padding: var(--cx-space-2) var(--cx-space-2) var(--cx-space-3);
      border: 1px solid var(--cx-line-strong);
      border-radius: var(--cx-radius-lg);
      background: transparent;
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    button:hover {
      background: var(--cx-hover);
    }

    button.active {
      border-color: var(--cx-accent);
      box-shadow: 0 0 0 2px var(--cx-bg-accent);
    }

    .picture {
      display: grid;
      grid-template-columns: 12px 30% 1fr;
      height: 62px;
      overflow: hidden;
      border: 1px solid rgb(128 128 128 / 0.25);
      border-radius: var(--cx-radius-sm);
    }

    .picture i {
      display: block;
    }

    .light .rail {
      background: var(--light-rail);
    }

    .light .list {
      background: var(--light-list);
    }

    .light .view {
      background: var(--light-window);
    }

    .dark .rail {
      background: var(--dark-rail);
    }

    .dark .list {
      background: var(--dark-list);
    }

    .dark .view {
      background: var(--dark-window);
    }

    /* Half of each: the desktop decides. */
    .system .rail {
      background: var(--light-rail);
    }

    .system .list {
      background: linear-gradient(90deg, var(--light-list) 50%, var(--dark-list) 50%);
    }

    .system .view {
      background: var(--dark-window);
    }
  `,
})
export class ThemePicker {
  readonly selected = input.required<string>();
  readonly selectedChange = output<string>();

  protected readonly choices = CHOICES;

  protected move(step: number, event: Event): void {
    const current = CHOICES.findIndex((choice) => choice.id === this.selected());
    const next = CHOICES[(current + step + CHOICES.length) % CHOICES.length];

    this.selectedChange.emit(next.id);

    // The choice moves the tab stop with it; the keyboard follows it there.
    const group = (event.currentTarget as HTMLElement).parentElement;
    queueMicrotask(() => group?.querySelector<HTMLElement>(`.${next.id}`)?.focus());
  }
}
