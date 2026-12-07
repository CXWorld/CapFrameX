import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { RecordSummaryDto } from '../../data-access/contracts';
import { Sparkline } from '../sparkline/sparkline';

/**
 * One capture in the library list.
 *
 * The game and when on the left, the average and the shape of the capture on the right. The game
 * rather than the file's name: a folder of captures of one game is a column of file names that
 * differ only past the point where they are cut off. The file's name is the tooltip. Every card
 * carries its sparkline: small and in the faint text colour it reads as texture, not as a wall of
 * ink, and it is what tells two captures of the same game apart before either is opened. Only the
 * selected one is drawn in the accent.
 */
@Component({
  selector: 'cx-record-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Sparkline],
  host: {
    class: 'cx-record-card',
    '[class.selected]': 'selected()',
    '[attr.aria-current]': 'selected() ? "true" : null',
    '[attr.title]': 'record().name',
    '[attr.data-record-id]': 'record().id',
    role: 'option',
    '[attr.aria-selected]': 'selected()',
  },
  template: `
    <p class="title">{{ title() }}</p>
    <p class="value">
      @if (average() !== null) {
        {{ average() }}<span class="unit">fps</span>
      }
    </p>
    <p class="meta">{{ meta() }}</p>

    @if (record().sparkline.length > 1) {
      <cx-sparkline class="spark" [points]="record().sparkline" [width]="56" [height]="15" />
    }
  `,
  styles: `
    :host {
      display: grid;
      flex: none;
      grid-template-columns: minmax(0, 1fr) auto;
      align-items: center;
      gap: 1px var(--cx-space-4);
      padding: 7px var(--cx-space-4);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      cursor: pointer;

      --cx-sparkline: var(--cx-text-faint);
    }

    :host(:hover) {
      background: var(--cx-hover);
    }

    :host(.selected) {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);

      --cx-sparkline: var(--cx-text-accent);
    }

    .title {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .value {
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-semibold);
      text-align: right;
      white-space: nowrap;
    }

    .unit {
      margin-left: 2px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-weight: var(--cx-weight-normal);
    }

    .meta {
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    :host(.selected) .meta {
      color: var(--cx-text-muted);
    }

    .spark {
      justify-self: end;
      width: 56px;
      height: 15px;
    }
  `,
})
export class RecordCard {
  readonly record = input.required<RecordSummaryDto>();
  readonly selected = input(false);

  /** What the capture is called in the list: the game, or the file's name where no game is recorded. */
  protected readonly title = computed(() => this.record().gameName || this.record().name);

  /** The average frame rate without decimals: the list is for telling captures apart, not for reading results. */
  protected readonly average = computed(() => {
    const average = this.record().averageFps;

    return average === null || average === undefined ? null : Math.round(average);
  });

  protected readonly meta = computed(() => {
    const record = this.record();
    const when = new Date(record.createdAt);
    const parts = [formatDay(when), formatTime(when)];

    if (record.durationSeconds > 0) {
      parts.push(`${Math.round(record.durationSeconds)} s`);
    }

    return parts.join(' · ');
  });
}

function formatDay(when: Date): string {
  const today = new Date();
  const sameDay =
    when.getFullYear() === today.getFullYear() &&
    when.getMonth() === today.getMonth() &&
    when.getDate() === today.getDate();

  // "Today" is what a user scanning a list of this morning's runs actually reads for.
  return sameDay ? 'Today' : when.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
}

function formatTime(when: Date): string {
  return when.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
}
