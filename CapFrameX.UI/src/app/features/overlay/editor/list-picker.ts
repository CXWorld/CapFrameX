import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';

import { Icon } from '../../../ui/icon/icon';

/** Something that can be chosen. */
export interface Choice {
  readonly key: string;
  readonly name: string;

  /** What stands behind it, small. */
  readonly detail?: string;

  /** Why it cannot be chosen. */
  readonly reason?: string;

  /** The font its name is written in. */
  readonly font?: string;
}

/** Choices under one heading. */
export interface ChoiceGroup {
  readonly title: string;
  readonly choices: readonly Choice[];
}

const POSITIONS: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
  { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
  { originX: 'start', originY: 'center', overlayX: 'end', overlayY: 'center', offsetX: -8 },
];

let pickers = 0;

/**
 * Chooses one of many things, with a search. A field of the inspector that opens a list; which things the list has for a
 * search says who uses it.
 *
 * What cannot be chosen stays in the list, greyed, so nobody looks for it.
 */
@Component({
  selector: 'cx-list-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkConnectedOverlay, CdkOverlayOrigin, Icon],
  template: `
    <button
      #origin="cdkOverlayOrigin"
      cdkOverlayOrigin
      type="button"
      class="field"
      aria-haspopup="listbox"
      [attr.aria-expanded]="open()"
      [attr.aria-label]="label() + ': ' + (current()?.name ?? 'None')"
      [disabled]="disabled()"
      (click)="toggle()"
    >
      <span class="name" [class.none]="!current()" [style.font-family]="current()?.font">{{ current()?.name ?? 'None' }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>

    <ng-template
      cdkConnectedOverlay
      [cdkConnectedOverlayOrigin]="origin"
      [cdkConnectedOverlayOpen]="open()"
      [cdkConnectedOverlayPositions]="positions"
      (overlayOutsideClick)="open.set(false)"
      (attach)="opened()"
      (detach)="open.set(false)"
    >
      <div class="cx-menu panel">
        <input
          #search
          type="search"
          role="combobox"
          aria-expanded="true"
          aria-autocomplete="list"
          [placeholder]="placeholder()"
          [attr.aria-label]="'Search: ' + label()"
          [attr.aria-controls]="id"
          [attr.aria-activedescendant]="active() || at() < 0 ? id + '-' + at() : null"
          [value]="text()"
          (input)="look($any($event.target).value)"
          (keydown)="key($event)"
        />
        <div #list class="list" role="listbox" tabindex="-1" [id]="id" [attr.aria-label]="label()">
          @if (first() < 0) {
            <button type="button" class="option none" role="option" tabindex="-1" [id]="id + '--1'" [class.active]="at() < 0" [attr.aria-selected]="current() === null" (click)="pick(null)">None</button>
          }
          @for (group of groups(); track group.title) {
            <div role="group" [attr.aria-label]="group.title">
              <div class="title">{{ group.title }}</div>
              @for (choice of group.choices; track choice.key) {
                <button
                  type="button"
                  class="option"
                  role="option"
                  tabindex="-1"
                  [id]="id + '-' + places().get(choice.key)"
                  [class.active]="choice === active()"
                  [attr.aria-selected]="choice.key === current()?.key"
                  [attr.aria-disabled]="!!choice.reason"
                  [title]="choice.reason ?? ''"
                  (click)="pick(choice)"
                >
                  <span class="what" [style.font-family]="choice.font">{{ choice.name }}</span>
                  <span class="unit">{{ choice.detail }}</span>
                </button>
              }
            </div>
          } @empty {
            <p class="note">{{ waiting() ?? 'Nothing is called that.' }}</p>
          }
        </div>
        @if (!text() && !everything() && more()) {
          <button type="button" class="cx-button" (click)="everything.set(true)">{{ more() }}</button>
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }

    .field {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      width: 100%;
      height: var(--cx-field-height);
      padding: 0 var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
      text-align: left;
      cursor: pointer;
    }

    .field:disabled {
      opacity: 0.55;
      cursor: default;
    }

    .name {
      flex: 1;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .name.none {
      color: var(--cx-text-faint);
    }

    .panel {
      gap: var(--cx-space-3);
      width: 320px;
      max-width: 320px;
      padding: var(--cx-space-4);
      color: var(--cx-text);
    }

    .list {
      max-height: 320px;
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .title {
      position: sticky;
      top: 0;
      padding: 6px var(--cx-space-3) 3px;
      background: var(--cx-bg-raised);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .option {
      display: flex;
      align-items: baseline;
      gap: var(--cx-space-4);
      width: 100%;
      padding: 4px var(--cx-space-3);
      border: 0;
      border-radius: 4px;
      background: none;
      color: inherit;
      font: inherit;
      font-size: var(--cx-text-12);
      text-align: left;
      cursor: pointer;
    }

    .option:hover,
    .option.active {
      background: var(--cx-hover-strong);
    }

    .option[aria-selected='true'] {
      background: var(--cx-select-bg);
      font-weight: var(--cx-weight-medium);
    }

    .option[aria-disabled='true'] {
      color: var(--cx-text-faint);
      cursor: default;
    }

    .option.none {
      color: var(--cx-text-muted);
    }

    .what {
      flex: 1;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .unit {
      flex: none;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: 400;
    }

    .note {
      padding: var(--cx-space-5);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      text-align: center;
    }
  `,
})
export class ListPicker {
  /** What is chosen here. */
  readonly label = input.required<string>();

  /** What is chosen now. */
  readonly current = input.required<Choice | null>();

  /** What there is for a search; with `everything` also what is else left out without one. */
  readonly offer = input.required<(search: string, everything: boolean) => readonly ChoiceGroup[]>();
  readonly placeholder = input('Search');

  /** What an empty list says while nobody knows yet what there is. */
  readonly waiting = input<string | null>(null);

  /** What the button says that shows everything; empty where nothing is left out. */
  readonly more = input('');

  /** Whether nothing can be chosen, too. */
  readonly clearable = input(false);
  readonly disabled = input(false);

  /** Another choice; null for none. */
  readonly picked = output<Choice | null>();

  protected readonly id = `cx-list-picker-${++pickers}`;
  protected readonly positions = POSITIONS;
  protected readonly open = signal(false);
  protected readonly text = signal('');
  protected readonly everything = signal(false);

  /** The place of the one the arrow keys are at; -1 is "None". */
  protected readonly at = signal(0);
  protected readonly first = computed(() => (this.clearable() && !this.text() ? -1 : 0));

  private readonly changes = inject(ChangeDetectorRef);
  private readonly search = viewChild<ElementRef<HTMLInputElement>>('search');
  private readonly list = viewChild<ElementRef<HTMLElement>>('list');

  /** Nothing is looked for before somebody opens the list. */
  protected readonly groups = computed(() => (this.open() ? this.offer()(this.text(), this.everything()) : []));
  private readonly flat = computed(() => this.groups().flatMap((group) => group.choices));
  protected readonly places = computed(() => new Map(this.flat().map((choice, place) => [choice.key, place])));
  protected readonly active = computed(() => this.flat()[this.at()] ?? null);

  protected toggle(): void {
    this.text.set('');
    this.everything.set(false);
    this.open.set(!this.open());
    this.at.set(Math.max(this.first(), this.flat().findIndex((choice) => choice.key === this.current()?.key)));

    // On the page at once: a click that comes before the page is drawn again would not find it, and leave it open. And a
    // key would go to the button.
    this.changes.detectChanges();
    this.search()?.nativeElement.focus({ preventScroll: true });
  }

  protected opened(): void {
    // The panel has its place then: what is chosen is in sight.
    setTimeout(() => this.reveal());
  }

  protected look(text: string): void {
    this.text.set(text);
    this.at.set(Math.max(0, this.flat().findIndex((choice) => !choice.reason)));
  }

  protected key(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      this.go(event.key === 'ArrowDown' ? 1 : -1);
    } else if (event.key === 'Enter') {
      event.preventDefault();

      if (this.active() || this.at() < 0) {
        this.pick(this.active());
      }
    } else if (event.key === 'Escape') {
      // The editor has a meaning of its own for it.
      event.preventDefault();
      event.stopPropagation();
      this.open.set(false);
    }
  }

  protected pick(choice: Choice | null): void {
    if (!choice?.reason) {
      this.open.set(false);

      if (choice?.key !== this.current()?.key) {
        this.picked.emit(choice);
      }
    }
  }

  /** To the next one that can be chosen. */
  private go(by: number): void {
    const flat = this.flat();

    for (let place = this.at() + by; place >= this.first() && place < flat.length; place += by) {
      if (place < 0 || !flat[place].reason) {
        this.at.set(place);
        setTimeout(() => this.reveal());

        return;
      }
    }
  }

  private reveal(): void {
    this.list()?.nativeElement.querySelector('.active')?.scrollIntoView?.({ block: 'nearest' });
  }
}
