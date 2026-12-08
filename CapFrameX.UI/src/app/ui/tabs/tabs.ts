import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** One tab. */
export interface TabItem {
  readonly id: string;
  readonly label: string;

  /** Whether it cannot be chosen - a feature this machine cannot offer. */
  readonly disabled?: boolean;

  /** Why not, shown as its tooltip. */
  readonly reason?: string | null;
}

/**
 * Tabs with a roving tabindex.
 *
 * One stop in the tab order for the whole set and the arrow keys inside it, which is what the
 * pattern asks for: tabbing through four tabs to reach the chart is four presses nobody wants.
 *
 * How the selected tab is marked is the one thing here a token cannot say, so the skins are
 * spelled out below: an underline in the uniform look, Fluent's short accent line on Windows, a
 * filled pill on GNOME, a framed tab with the accent on its top edge on Plasma.
 */
@Component({
  selector: 'cx-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div role="tablist" [attr.aria-label]="label()">
      @for (tab of tabs(); track tab.id) {
        <button
          type="button"
          role="tab"
          [class.active]="tab.id === selected()"
          [attr.aria-selected]="tab.id === selected()"
          [attr.tabindex]="tab.id === selected() ? 0 : -1"
          [disabled]="tab.disabled ?? false"
          [attr.title]="tab.reason ?? null"
          (click)="selectedChange.emit(tab.id)"
          (keydown.arrowright)="move(1, $event)"
          (keydown.arrowleft)="move(-1, $event)"
        >
          {{ tab.label }}
        </button>
      }
    </div>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
    }

    [role='tablist'] {
      display: flex;
      align-items: flex-end;
      gap: 2px;
      border-bottom: 1px solid var(--cx-line);
    }

    button {
      position: relative;
      margin-bottom: -1px;
      padding: 8px 11px;
      border: 0;
      border-bottom: 2px solid transparent;
      background: transparent;
      color: var(--cx-text-muted);
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      white-space: nowrap;
      cursor: pointer;
    }

    button:hover {
      color: var(--cx-text);
    }

    button.active {
      border-bottom-color: var(--cx-text-accent);
      color: var(--cx-text);
    }

    button:disabled {
      color: var(--cx-text-faint);
      cursor: default;
    }

    /* Windows: the pivot's short accent line instead of an underline across the tab. */
    :host-context([data-cx-skin='windows']) button {
      margin-bottom: 0;
      border-bottom: 0;
    }

    :host-context([data-cx-skin='windows']) button.active::after {
      position: absolute;
      bottom: 0;
      left: 50%;
      width: 18px;
      height: 3px;
      margin-left: -9px;
      border-radius: 2px;
      background: var(--cx-text-accent);
      content: '';
    }

    /* GNOME: an inline view switcher. No line under the row; the selected tab is a filled pill. */
    :host-context([data-cx-skin='gnome']) [role='tablist'] {
      align-items: center;
      gap: 4px;
      border-bottom: 0;
    }

    :host-context([data-cx-skin='gnome']) button {
      margin: 0;
      padding: 6px 12px;
      border: 0;
      border-radius: 9px;
    }

    :host-context([data-cx-skin='gnome']) button.active {
      background: var(--cx-hover-strong);
      font-weight: 700;
    }

    /* KDE Plasma: a Breeze tab - framed, in the view's colour, the accent along its top edge. */
    :host-context([data-cx-skin='kde']) [role='tablist'] {
      border-bottom-color: var(--cx-line-strong);
    }

    :host-context([data-cx-skin='kde']) button {
      padding: 7px 12px;
      border: 1px solid transparent;
      border-bottom: 0;
      border-radius: 5px 5px 0 0;
    }

    :host-context([data-cx-skin='kde']) button.active {
      border-color: var(--cx-line-strong);
      background: var(--cx-card-bg);
      box-shadow: inset 0 2px var(--cx-accent);
    }
  `,
})
export class Tabs {
  readonly tabs = input.required<readonly TabItem[]>();
  readonly selected = input.required<string>();
  readonly label = input('Views');

  readonly selectedChange = output<string>();

  protected move(step: number, event: Event): void {
    const tabs = this.tabs();
    const current = tabs.findIndex((tab) => tab.id === this.selected());

    if (current < 0) {
      return;
    }

    // Wraps, so the arrow keys never dead-end.
    const next = (current + step + tabs.length) % tabs.length;
    this.selectedChange.emit(tabs[next].id);

    // The keyboard goes with the selection, or its ring would stay on a tab that is no longer it.
    (event.currentTarget as HTMLElement).parentElement?.querySelectorAll<HTMLElement>('button')[next]?.focus();
  }
}
