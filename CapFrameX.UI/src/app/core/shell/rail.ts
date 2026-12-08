import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';

import { Icon } from '../../ui/icon/icon';
import { Logo } from '../../ui/logo/logo';
import { Skin } from '../host/skin';
import { ModeSwitch } from './mode-switch';
import { RailEntry, RailState } from './rail-state';

/**
 * The navigation rail.
 *
 * An icon over a short label for each view: nine destinations are too many to learn from icons
 * alone, and a labelled rail is what both Windows applications and the Linux desktops show. The
 * list is ordered once in `RAIL_ITEMS` and rendered in two groups, because Settings belongs at the
 * bottom and is not a view like the others. Above it, the switch of the app mode; the mode decides
 * which entries the rail shows.
 *
 * An entry is named by what it prints - "Compare", not "Comparison" - so speech input can say what
 * it sees (WCAG 2.5.3); the full name is the tooltip.
 *
 * One stop in the tab order: Tab enters at the open view and leaves for the list, the arrow keys
 * move inside (a roving tabindex, as the tabs have). An entry whose capability the service does
 * not offer can still be reached - a screen reader has to find it to hear why it cannot be opened
 * - but not opened; its tooltip and its accessible description are the service's reason.
 *
 * How the open view is marked is the skin's: an accent line beside a tinted button in the uniform
 * look and on Windows, a neutral fill on GNOME, the accent-tinted outline of a Breeze selection on
 * Plasma. On GNOME, which has no title bar, the logo sits at the top of the rail.
 */
@Component({
  selector: 'cx-rail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Logo, ModeSwitch, NgTemplateOutlet, RouterLink],
  host: { class: 'cx-rail' },
  template: `
    @if (skin.name() === 'gnome') {
      <span class="logo"><cx-logo [size]="24" /></span>
    }

    <nav aria-label="Views">
      @for (entry of leading(); track entry.item.path) {
        <ng-container [ngTemplateOutlet]="link" [ngTemplateOutletContext]="{ $implicit: entry }" />
      }
    </nav>

    <div class="spacer"></div>

    <!-- Deferred: the menu brings the CDK's overlay, which the first paint does not need. -->
    @defer (on immediate) {
      <cx-mode-switch variant="rail" />
    } @placeholder {
      <span class="mode-slot"></span>
    }

    <nav aria-label="Application">
      @for (entry of trailing(); track entry.item.path) {
        <ng-container [ngTemplateOutlet]="link" [ngTemplateOutletContext]="{ $implicit: entry }" />
      }
    </nav>

    <ng-template #link let-entry>
      <a
        [routerLink]="entry.available ? entry.item.path : null"
        [class.active]="entry.item.path === activePath()"
        [class.unavailable]="!entry.available"
        [attr.role]="entry.available ? null : 'link'"
        [attr.aria-disabled]="entry.available ? null : 'true'"
        [attr.aria-current]="entry.item.path === activePath() ? 'page' : null"
        [attr.aria-label]="entry.item.short ?? entry.item.label"
        [attr.aria-describedby]="entry.reason ? reasonId(entry) : null"
        [attr.aria-keyshortcuts]="entry.position <= 9 ? 'Control+' + entry.position : null"
        [attr.title]="tooltip(entry)"
        [attr.tabindex]="entry.item.path === tabStop() ? 0 : -1"
        [attr.data-path]="entry.item.path"
        (focus)="focused.set(entry.item.path)"
        (keydown)="move($event)"
      >
        <cx-icon [name]="entry.item.icon" [size]="20" />
        <span aria-hidden="true">{{ entry.item.short ?? entry.item.label }}</span>
        @if (entry.reason) {
          <span class="cx-visually-hidden" [id]="reasonId(entry)">{{ entry.reason }}</span>
        }
      </a>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-1);
      width: var(--cx-rail-width);
      padding: var(--cx-space-3) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-rail-bg);
    }

    /* Where a pane has a header of its own, the rail's is the logo. */
    .logo {
      display: grid;
      flex: none;
      place-items: center;
      height: var(--cx-pane-header);
      margin-top: calc(-1 * var(--cx-space-3));
    }

    nav {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-1);
    }

    a {
      position: relative;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 3px;
      width: calc(var(--cx-rail-width) - 8px);
      height: var(--cx-rail-button);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-weight: var(--cx-weight-medium);
      text-decoration: none;
      cursor: pointer;
    }

    a:hover {
      background: var(--cx-hover);
      color: var(--cx-text);
    }

    a.active {
      border-color: var(--cx-rail-select-border);
      background: var(--cx-select-bg);
      color: var(--cx-select-text);
    }

    /* The accent line beside the open view, where the skin has one. */
    a.active::before {
      position: absolute;
      top: 13px;
      bottom: 13px;
      left: -5px;
      display: var(--cx-rail-indicator);
      width: 3px;
      border-radius: 2px;
      background: var(--cx-text-accent);
      content: '';
    }

    /* Present, so it is not missed, and plainly out of reach. */
    a.unavailable {
      cursor: default;
      opacity: 0.45;
    }

    a.unavailable:hover {
      background: transparent;
      color: var(--cx-text-faint);
    }

    .spacer {
      flex: 1;
    }

    .mode-slot {
      display: block;
      flex: none;
      height: var(--cx-rail-button);
    }
  `,
})
export class Rail {
  protected readonly skin = inject(Skin);
  private readonly state = inject(RailState);

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly leading = computed(() => this.state.entries().filter((entry) => !entry.item.trailing));
  protected readonly trailing = computed(() => this.state.entries().filter((entry) => entry.item.trailing));

  protected readonly activePath = computed(() => this.state.active()?.item.path ?? null);

  /** The entry the keyboard last stood on, while it is still in the rail. */
  protected readonly focused = signal<string | null>(null);

  /** The one entry Tab stops at: where the keyboard last was, else the open view, else the first. */
  protected readonly tabStop = computed(() => {
    const entries = this.state.entries();
    const focused = this.focused();

    if (focused && entries.some((entry) => entry.item.path === focused)) {
      return focused;
    }

    return this.activePath() ?? entries[0]?.item.path ?? null;
  });

  protected reasonId(entry: RailEntry): string {
    return `cx-rail-reason${entry.item.path.replace(/\//g, '-')}`;
  }

  protected tooltip(entry: RailEntry): string {
    if (entry.reason) {
      return `${entry.item.label}: ${entry.reason}`;
    }

    return entry.position <= 9 ? `${entry.item.label} (Ctrl+${entry.position})` : entry.item.label;
  }

  /** Up and down through the rail, wrapping, so the keys never dead-end; Home and End to its ends. */
  protected move(event: KeyboardEvent): void {
    // In the order they are drawn, which the template keeps the order of the rail.
    const links = Array.from(this.host.nativeElement.querySelectorAll<HTMLElement>('a[data-path]'));
    const current = links.indexOf(event.currentTarget as HTMLElement);
    let next: number;

    switch (event.key) {
      case 'ArrowDown':
        next = (current + 1) % links.length;
        break;
      case 'ArrowUp':
        next = (current - 1 + links.length) % links.length;
        break;
      case 'Home':
        next = 0;
        break;
      case 'End':
        next = links.length - 1;
        break;
      default:
        return;
    }

    event.preventDefault();
    links[next]?.focus();
  }
}
