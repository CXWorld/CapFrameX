import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { OverlayReadingDto, OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { ChoiceGroup, ListPicker } from './list-picker';

/** Readings under one heading. */
export interface SourceGroup {
  readonly title: string;
  readonly sources: readonly OverlaySourceDto[];
}

/**
 * What stands behind a reading in a list: its unit, and for a sensor what it measures - or, where the design gets the
 * reading every PC has in place of the sensor, what that is called.
 */
export function noteOf(source: OverlaySourceDto, sources: readonly OverlaySourceDto[]): string {
  const meaning = source.meaning ? sources.find(({ key }) => key === source.meaning) : undefined;

  return (meaning ? `as ${meaning.name}, ${source.unit}` : `${source.device ? source.category : ''} ${source.unit}`).trim();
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

/**
 * Chooses what a tile reads.
 *
 * A reading by its meaning ("GPU temperature") fits any PC, so those are offered first; the sensors of this PC one by
 * one come with a search or on demand. One that such a reading stands for says so, and the design gets the reading.
 */
@Component({
  selector: 'cx-reading-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ListPicker],
  template: `
    <cx-list-picker
      placeholder="Search readings and sensors"
      [label]="label()"
      [current]="reading()"
      [offer]="offer()"
      [waiting]="sources() === null ? 'Looking for the sensors…' : null"
      [more]="sensors() > 0 ? 'All ' + sensors() + ' sensors of this PC' : ''"
      [clearable]="clearable()"
      [disabled]="disabled()"
      (picked)="pick($event?.key ?? null)"
    />
    @if (missing()) {
      <span class="missing">Nothing on this PC reads it.</span>
    }
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }

    .missing {
      display: block;
      margin-top: 3px;
      color: var(--cx-text-muted);
      font-size: 11px;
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

  protected readonly sensors = computed(() => (this.sources() ?? []).filter((source) => source.device !== null).length);

  protected readonly offer = computed(() => {
    const [sources, texts] = [this.sources() ?? [], this.texts()];

    return (search: string, everything: boolean): readonly ChoiceGroup[] =>
      offered(sources, search, everything).map(({ title, sources: found }) => ({
        title,
        choices: found.map((source) => ({
          key: source.key,
          name: source.name,
          detail: noteOf(source, sources),
          reason: !source.available ? 'Nothing on this PC reads it' : source.isText && !texts ? 'This tile shows numbers only' : undefined,
        })),
      }));
  });

  /** Whether this PC has nothing for the reading the tile has. */
  protected readonly missing = computed(() => {
    const reading = this.reading();
    const sources = this.sources();

    return reading !== null && sources !== null && sources.find((source) => source.key === reading.key)?.available !== true;
  });

  protected pick(key: string | null): void {
    this.picked.emit(this.sources()?.find((source) => source.key === key) ?? null);
  }
}
