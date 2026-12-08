import { RecordSummaryDto } from '../data-access/contracts';
import { RecordTitle, RecordWhen } from '../ui/record-card/record-card';

/**
 * The rows of the record list: section labels, cards, and a last row while more is coming.
 *
 * Pure, so the grouping can be tested without a browser, and so the virtual list can be told every
 * row's height before it draws one.
 */

/** A card's height plus the gap below it. Fixed, so the virtual list knows every row's place. */
export const RECORD_ROW_HEIGHT = 52;

/** The gap below a card, inside its row. */
export const RECORD_GAP = 2;

/** A section label: its line, the room above it, and the gap to the first card under it. */
export const SECTION_ROW_HEIGHT = 34;

/** The label at the top of the list, which needs less room above it: the list's own gap is there. */
export const LEAD_SECTION_ROW_HEIGHT = 28;

/** The last row while more records exist than the list holds: where the next page appears. */
export const MORE_ROW_HEIGHT = 36;

/**
 * How the list is divided.
 *
 * - `recent`: by how long ago - today, yesterday, this week, last week, earlier this month, then
 *   by month. The list opens this way.
 * - `date`: one section per day.
 * - `game`: one section per game.
 * - `none`: no sections, for an order the sections would cut into pieces (the fastest first).
 */
export type LibraryGrouping = 'recent' | 'date' | 'game' | 'none';

/** A section label. */
export interface SectionRow {
  readonly kind: 'section';
  readonly key: string;
  readonly label: string;

  /** How many records it holds, where that is worth saying and known: the section is complete. */
  readonly count: number | null;

  /** Whether it is the first row of the list. */
  readonly lead: boolean;
}

/** One capture. */
export interface RecordRow {
  readonly kind: 'record';
  readonly key: string;
  readonly record: RecordSummaryDto;

  /** How the card says when it was captured: what its section label already says is left out. */
  readonly when: RecordWhen;

  /** What the card is titled by: under a game's label, not by the game again. */
  readonly titledBy: RecordTitle;
}

/** The end of what is loaded, while there is more. */
export interface MoreRow {
  readonly kind: 'more';
  readonly key: string;
}

export type LibraryRow = SectionRow | RecordRow | MoreRow;

/**
 * Where a record goes, and what its card leaves to the label.
 *
 * The label is a function, called only where a section begins: a date written out in words costs
 * tens of microseconds, and the list is rebuilt for every page - five thousand of them each time
 * cost whole frames while the user scrolled.
 */
interface Placement {
  readonly key: string;
  readonly label: () => string;
  readonly when: RecordWhen;
}

/** Made once: a formatter made for every call is what makes formatting a date slow. */
const MONTH = new Intl.DateTimeFormat(undefined, { month: 'long', year: 'numeric' });
const DAY = new Intl.DateTimeFormat(undefined, { weekday: 'short', day: 'numeric', month: 'short' });
const DAY_OF_YEAR = new Intl.DateTimeFormat(undefined, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' });

/**
 * The rows of the list.
 *
 * Sections follow the order the records come in, so a grouping only makes sense with an order that
 * keeps each section together - the store pairs them. A section label is repeated if the order
 * returns to it rather than merged, because merging would move records out of the order the user
 * chose.
 *
 * @param records The records in the order of the list.
 * @param grouping How to divide them.
 * @param complete Whether the list holds every record there is; otherwise the last section may
 *   continue on the next page, so its count is not known yet.
 * @param now What counts as today, for the recent sections.
 */
export function buildRows(
  records: readonly RecordSummaryDto[],
  grouping: LibraryGrouping,
  complete: boolean,
  now: Date = new Date(),
): LibraryRow[] {
  const rows: LibraryRow[] = [];
  const place = placer(grouping, now);

  // The section being filled: which one, where its label is, and how many records it has so far.
  let current = null as { key: string; index: number; size: number } | null;

  // Only a game's section says how many captures it holds: a date's says when, and its count is
  // what the eye takes in anyway.
  const close = (last: boolean) => {
    if (current && grouping === 'game' && (!last || complete)) {
      rows[current.index] = { ...(rows[current.index] as SectionRow), count: current.size };
    }
  };

  for (const record of records) {
    const placement = place(record);

    if (grouping !== 'none' && placement.key !== current?.key) {
      close(false);

      // The place goes into the row's key: should the order ever return to a section, the two
      // labels are two rows.
      current = { key: placement.key, index: rows.length, size: 0 };
      rows.push({
        kind: 'section',
        key: `${placement.key}@${rows.length}`,
        label: placement.label(),
        count: null,
        lead: rows.length === 0,
      });
    }

    if (current) {
      current.size++;
    }

    rows.push({
      kind: 'record',
      key: record.id,
      record,
      when: placement.when,
      titledBy: grouping === 'game' ? 'comment' : 'game',
    });
  }

  close(true);

  if (!complete) {
    rows.push({ kind: 'more', key: 'more' });
  }

  return rows;
}

/** How tall a row is, in pixels. */
export function rowHeight(row: LibraryRow): number {
  switch (row.kind) {
    case 'section':
      return row.lead ? LEAD_SECTION_ROW_HEIGHT : SECTION_ROW_HEIGHT;
    case 'record':
      return RECORD_ROW_HEIGHT;
    default:
      return MORE_ROW_HEIGHT;
  }
}

function placer(grouping: LibraryGrouping, now: Date): (record: RecordSummaryDto) => Placement {
  switch (grouping) {
    case 'recent': {
      const recent = recentBuckets(now);

      return (record) => recent(new Date(record.createdAt));
    }

    case 'date':
      return (record) => {
        const when = new Date(record.createdAt);

        return { key: `d:${dayKey(when)}`, label: () => dayLabel(when, now), when: 'time' };
      };

    case 'game':
      return (record) => {
        const game = record.gameName?.trim();

        return { key: `g:${(game ?? '').toLowerCase()}`, label: () => game || 'No game recorded', when: 'datetime' };
      };

    default:
      return () => ({ key: '', label: () => '', when: 'datetime' });
  }
}

/**
 * Today, yesterday, this week, last week, earlier this month, then one section per month.
 *
 * The thresholds are checked from the newest down, each one only for what the one before let
 * through, so every section is one stretch of time and none overlaps another - also on a Monday,
 * when this week has no days before yesterday, or early in a month, when last week began in the
 * month before.
 */
function recentBuckets(now: Date): (when: Date) => Placement {
  const today = startOfDay(now);
  const yesterday = addDays(today, -1);

  // Weeks begin on Monday, as ISO 8601 and most of the places CapFrameX is used have them.
  const thisWeek = addDays(today, -((today.getDay() + 6) % 7));
  const lastWeek = addDays(thisWeek, -7);
  const thisMonth = new Date(today.getFullYear(), today.getMonth(), 1);

  return (when) => {
    if (when >= today) {
      return { key: 'today', label: () => 'Today', when: 'time' };
    }

    if (when >= yesterday) {
      return { key: 'yesterday', label: () => 'Yesterday', when: 'time' };
    }

    if (when >= thisWeek) {
      return { key: 'this-week', label: () => 'This week', when: 'weekday' };
    }

    if (when >= lastWeek) {
      return { key: 'last-week', label: () => 'Last week', when: 'weekday' };
    }

    if (when >= thisMonth) {
      return { key: 'this-month', label: () => 'Earlier this month', when: 'date' };
    }

    return { key: `m:${when.getFullYear()}-${when.getMonth()}`, label: () => MONTH.format(when), when: 'date' };
  };
}

function dayLabel(when: Date, now: Date): string {
  const day = startOfDay(when).getTime();
  const today = startOfDay(now);

  if (day === today.getTime()) {
    return 'Today';
  }

  if (day === addDays(today, -1).getTime()) {
    return 'Yesterday';
  }

  return (when.getFullYear() === now.getFullYear() ? DAY : DAY_OF_YEAR).format(when);
}

function dayKey(when: Date): string {
  return `${when.getFullYear()}-${when.getMonth() + 1}-${when.getDate()}`;
}

function startOfDay(when: Date): Date {
  return new Date(when.getFullYear(), when.getMonth(), when.getDate());
}

/** Calendar days rather than multiples of 24 hours, which a change to or from summer time breaks. */
function addDays(day: Date, days: number): Date {
  return new Date(day.getFullYear(), day.getMonth(), day.getDate() + days);
}
