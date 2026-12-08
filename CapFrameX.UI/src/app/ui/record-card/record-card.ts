import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { RecordSummaryDto } from '../../data-access/contracts';
import { Sparkline } from '../sparkline/sparkline';

/**
 * How a card says when the capture was taken.
 *
 * A list in sections already says part of it - "Today", a month, a game - and a card that says it
 * again only pushes the comment off its line. `time` is "16:10", `weekday` "Thu", `date` "26 Oct",
 * `datetime` "26 Oct · 16:10"; a date outside the current year carries the year.
 */
export type RecordWhen = 'time' | 'weekday' | 'date' | 'datetime';

/**
 * What a card is titled by.
 *
 * `game` is the default. Under a section that already names the game, `comment` titles it by what
 * the user noted - "8P + 16E", "RT Overdrive" - or by the file's name where there is no comment,
 * and the second line leaves the comment out.
 */
export type RecordTitle = 'game' | 'comment';

/**
 * One capture in the library list.
 *
 * The game and when on the left, the average and the shape of the capture on the right. The game
 * rather than the file's name: a folder of captures of one game is a column of file names that
 * differ only past the point where they are cut off. The file's name is the tooltip. The second
 * line is when, how long and the user's comment, which is what tells two captures of one game
 * apart. Every card carries its sparkline: small and in the faint text colour it reads as texture,
 * not as a wall of ink, and it is what tells two captures of the same game apart before either is
 * opened. Only the selected one is drawn in the accent.
 *
 * In a list that chooses several, a card is `checkable`: a box in front of it says whether it is
 * chosen (`checked`), in the colour it has in the charts (`color`) where it has one. The box is a
 * picture, not a control of its own - the card is the option the keyboard and a screen reader know
 * - so a click on it reaches whoever listens to the card. That listener can tell a click on the box
 * by its target: `(event.target as Element).closest('[data-check]')`.
 */
@Component({
  selector: 'cx-record-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Sparkline],
  host: {
    class: 'cx-record-card',
    '[class.selected]': 'selected()',
    '[class.checkable]': 'checkable()',
    '[class.checked]': 'checkable() && checked()',
    '[style.--cx-record-color]': 'color()',
    '[attr.aria-current]': 'selected() ? "true" : null',
    '[attr.title]': 'tooltip()',
    '[attr.data-record-id]': 'record().id',
    role: 'option',
    '[attr.aria-selected]': 'checkable() ? checked() : selected()',
  },
  template: `
    @if (checkable()) {
      <span class="check" data-check aria-hidden="true"></span>
    }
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

    /* The box in front of a card that can be chosen, spanning both lines. */
    :host(.checkable) {
      grid-template-columns: 16px minmax(0, 1fr) auto;
    }

    .check {
      display: inline-grid;
      grid-row: span 2;
      place-items: center;
      width: 15px;
      height: 15px;
      border: 1.5px solid var(--cx-line-strong);
      border-radius: 4px;
    }

    :host(.checked) {
      --cx-sparkline: var(--cx-record-color, var(--cx-text-accent));
    }

    :host(.checked) .check {
      border-color: var(--cx-record-color, var(--cx-accent));
      background: var(--cx-record-color, var(--cx-accent));
    }

    :host(.checked) .check::after {
      content: '';
      width: 7px;
      height: 4px;
      border: solid #ffffff;
      border-width: 0 0 1.6px 1.6px;
      transform: translateY(-1px) rotate(-45deg);
    }

    :host-context([data-cx-skin='gnome']) .check {
      border-radius: 5px;
    }

    :host-context([data-cx-skin='kde']) .check {
      border-radius: 3px;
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

  /** How much of when the capture was taken the card says; see `RecordWhen`. */
  readonly when = input<RecordWhen>('datetime');

  /** What the card is titled by; see `RecordTitle`. */
  readonly titledBy = input<RecordTitle>('game');

  /** Whether the card has a box that says whether it is chosen. */
  readonly checkable = input(false);

  /** Whether it is chosen. */
  readonly checked = input(false);

  /** Its colour in the charts, for the box and the sparkline while it is chosen: any CSS colour. */
  readonly color = input<string | null>(null);

  /** What the capture is called in the list: the game, or the file's name where no game is recorded. */
  protected readonly title = computed(() => {
    const record = this.record();

    return this.titledBy() === 'comment'
      ? record.comment?.trim() || record.name
      : record.gameName || record.name;
  });

  /** The average frame rate without decimals: the list is for telling captures apart, not for reading results. */
  protected readonly average = computed(() => {
    const average = this.record().averageFps;

    return average === null || average === undefined ? null : Math.round(average);
  });

  protected readonly meta = computed(() => {
    const record = this.record();
    const parts = [formatWhen(new Date(record.createdAt), this.when())];

    // A capture of several runs is read as their aggregate, so the runs say more than the length.
    if (record.runCount > 1) {
      parts.push(`${record.runCount} runs`);
    } else if (record.durationSeconds > 0) {
      parts.push(formatDuration(record.durationSeconds));
    }

    const comment = record.comment?.trim();

    if (comment && this.titledBy() === 'game') {
      parts.push(comment);
    }

    return parts.join(' · ');
  });

  /** The file's name, and the comment in full: on the card it is often cut off. */
  protected readonly tooltip = computed(() => {
    const record = this.record();
    const comment = record.comment?.trim();

    return comment ? `${record.name}
${comment}` : record.name;
  });
}

/**
 * Made once: a formatter made for every call is what makes formatting a date slow, and a scrolling
 * list formats a few dates every frame.
 */
const TIME = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
const WEEKDAY = new Intl.DateTimeFormat(undefined, { weekday: 'short' });
const DATE = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' });
const DATE_OF_YEAR = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short', year: 'numeric' });

function formatWhen(when: Date, style: RecordWhen): string {
  switch (style) {
    case 'time':
      return formatTime(when);
    case 'weekday':
      return WEEKDAY.format(when);
    case 'date':
      return formatDate(when);
    default:
      return `${isToday(when) ? 'Today' : formatDate(when)} · ${formatTime(when)}`;
  }
}

function formatDate(when: Date): string {
  return (when.getFullYear() === new Date().getFullYear() ? DATE : DATE_OF_YEAR).format(when);
}

function isToday(when: Date): boolean {
  const today = new Date();

  return (
    when.getFullYear() === today.getFullYear() &&
    when.getMonth() === today.getMonth() &&
    when.getDate() === today.getDate()
  );
}

function formatTime(when: Date): string {
  return TIME.format(when);
}

/** Seconds up to two minutes, whole minutes beyond. */
function formatDuration(seconds: number): string {
  return seconds < 120 ? `${Math.round(seconds)} s` : `${Math.round(seconds / 60)} min`;
}
