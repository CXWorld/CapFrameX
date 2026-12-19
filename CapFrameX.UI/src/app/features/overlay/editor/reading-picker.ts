import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';

import { OverlayReadingDto, OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { Icon } from '../../../ui/icon/icon';

/** Readings under one heading. */
export interface SourceGroup {
  readonly title: string;
  readonly sources: readonly OverlaySourceDto[];
}

/**
 * What is offered for a search: the readings every PC has by what they belong to, then this PC's sensors by device.
 * Every word has to be found, in whatever order.
 *
 * @param everything Whether the single sensors are listed without a search as well.
 */
export function offered(sources: readonly OverlaySourceDto[], search: string, everything: boolean): readonly SourceGroup[] {
  const words = search.toLowerCase().split(/\s+/).filter(Boolean);
  const groups = new Map<string, OverlaySourceDto[]>();

  for (const source of sources) {
    const text = `${source.name} ${source.category} ${source.device ?? ''} ${source.unit}`.toLowerCase();

    if (words.every((word) => text.includes(word)) && (source.device === null || everything || words.length > 0)) {
      const title = source.device ?? source.category;

      groups.set(title, [...(groups.get(title) ?? []), source]);
    }
  }

  return [...groups].map(([title, found]) => ({ title, sources: found }));
}

const POSITIONS: ConnectedPosition[] = [
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
  { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
  { originX: 'start', originY: 'center', overlayX: 'end', overlayY: 'center', offsetX: -8 },
];

let pickers = 0;

/**
 * Chooses what a tile reads.
 *
 * A reading by its meaning ("GPU temperature") fits any PC, so those are offered first; the sensors of this PC one by
 * one come with a search or on demand. What this PC does not have stays in the list, greyed, so nobody looks for it.
 */
@Component({
  selector: 'cx-reading-picker',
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
      [attr.aria-label]="label() + ': ' + (reading()?.name ?? 'None')"
      [disabled]="disabled()"
      (click)="toggle()"
    >
      <span class="name" [class.none]="!reading()">{{ reading()?.name ?? 'None' }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>
    @if (missing()) {
      <span class="missing">Nothing on this PC reads it.</span>
    }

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
          placeholder="Search readings and sensors"
          [attr.aria-label]="'Search: ' + label()"
          [attr.aria-controls]="id"
          [attr.aria-activedescendant]="active() || at() < 0 ? id + '-' + at() : null"
          [value]="text()"
          (input)="look($any($event.target).value)"
          (keydown)="key($event)"
        />
        <div #list class="list" role="listbox" tabindex="-1" [id]="id" [attr.aria-label]="label()">
          @if (first() < 0) {
            <button type="button" class="option none" role="option" tabindex="-1" [id]="id + '--1'" [class.active]="at() < 0" [attr.aria-selected]="reading() === null" (click)="pick(null)">None</button>
          }
          @for (group of groups(); track group.title) {
            <div role="group" [attr.aria-label]="group.title">
              <div class="title">{{ group.title }}</div>
              @for (source of group.sources; track source.key) {
                <button
                  type="button"
                  class="option"
                  role="option"
                  tabindex="-1"
                  [id]="id + '-' + places().get(source.key)"
                  [class.active]="source === active()"
                  [attr.aria-selected]="source.key === reading()?.key"
                  [attr.aria-disabled]="!usable(source)"
                  [title]="reason(source)"
                  (click)="pick(source)"
                >
                  <span class="what">{{ source.name }}</span>
                  <span class="unit">{{ source.device ? source.category : '' }} {{ source.unit }}</span>
                </button>
              }
            </div>
          } @empty {
            <p class="note">{{ sources() === null ? 'Looking for the sensors…' : 'Nothing is called that.' }}</p>
          }
        </div>
        @if (!text() && !everything() && sensors() > 0) {
          <button type="button" class="cx-button" (click)="everything.set(true)">All {{ sensors() }} sensors of this PC</button>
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

    .missing {
      display: block;
      margin-top: 3px;
      color: var(--cx-text-muted);
      font-size: 11px;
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
export class ReadingPicker {
  /** What the reading is for. */
  readonly label = input.required<string>();

  /** What the tile reads now. */
  readonly reading = input.required<OverlayReadingDto | null>();

  /** What there is; null while the service still looks for the hardware. */
  readonly sources = input.required<readonly OverlaySourceDto[] | null>();

  /** Whether the tile can show a text. */
  readonly texts = input(true);

  /** Whether it can do without a reading. */
  readonly clearable = input(false);
  readonly disabled = input(false);

  readonly picked = output<OverlaySourceDto | null>();

  protected readonly id = `cx-reading-picker-${++pickers}`;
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

  protected readonly groups = computed(() => offered(this.sources() ?? [], this.text(), this.everything()));
  private readonly flat = computed(() => this.groups().flatMap((group) => group.sources));
  protected readonly places = computed(() => new Map(this.flat().map((source, place) => [source.key, place])));
  protected readonly active = computed(() => this.flat()[this.at()] ?? null);
  protected readonly sensors = computed(() => (this.sources() ?? []).filter((source) => source.device !== null).length);

  /** Whether this PC has nothing for the reading the tile has. */
  protected readonly missing = computed(() => {
    const reading = this.reading();
    const sources = this.sources();

    return reading !== null && sources !== null && sources.find((source) => source.key === reading.key)?.available !== true;
  });

  protected usable(source: OverlaySourceDto): boolean {
    return source.available && (this.texts() || !source.isText);
  }

  protected reason(source: OverlaySourceDto): string {
    return this.usable(source) ? '' : source.available ? 'This tile shows numbers only' : 'Nothing on this PC reads it';
  }

  protected toggle(): void {
    this.text.set('');
    this.everything.set(false);
    this.at.set(Math.max(this.first(), this.flat().findIndex((source) => source.key === this.reading()?.key)));
    this.open.set(!this.open());

    // On the page at once: a click that comes before the page is drawn again would not find it, and leave it open.
    this.changes.detectChanges();
  }

  protected opened(): void {
    // The panel has its place now: the reading the tile has is in sight, and the search has the keys.
    setTimeout(() => {
      this.search()?.nativeElement.focus();
      this.reveal();
    });
  }

  protected look(text: string): void {
    this.text.set(text);
    this.at.set(Math.max(0, this.flat().findIndex((source) => this.usable(source))));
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

  protected pick(source: OverlaySourceDto | null): void {
    if (source === null || this.usable(source)) {
      this.open.set(false);

      if (source?.key !== this.reading()?.key) {
        this.picked.emit(source);
      }
    }
  }

  /** To the next one that can be chosen. */
  private go(by: number): void {
    const flat = this.flat();

    for (let place = this.at() + by; place >= this.first() && place < flat.length; place += by) {
      if (place < 0 || this.usable(flat[place])) {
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
