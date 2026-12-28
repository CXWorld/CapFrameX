import { RecordDetailDto, RecordSummaryDto } from '../../data-access/contracts';

/**
 * What a capture is called in a comparison.
 *
 * 1.x names every capture of a comparison by up to two facts about it, which the user picks
 * (`EComparisonContext`): when it was taken, the processor, the graphics card, the memory, the
 * comment, the driver or the API. The same choices, under the same names, plus the game.
 */
export type LabelContext = 'datetime' | 'cpu' | 'gpu' | 'ram' | 'comment' | 'driver' | 'api' | 'game' | 'none';

/** A choice of the label menu. */
export interface LabelOption {
  readonly id: LabelContext;
  readonly label: string;
}

/** The choices, in 1.x's order; the game, which 1.x put above every label by itself, after them. */
export const LABEL_CONTEXTS: readonly LabelOption[] = [
  { id: 'datetime', label: 'Date and time' },
  { id: 'cpu', label: 'CPU' },
  { id: 'gpu', label: 'GPU' },
  { id: 'ram', label: 'RAM' },
  { id: 'comment', label: 'Comment' },
  { id: 'driver', label: 'GPU driver' },
  { id: 'api', label: 'API' },
  { id: 'game', label: 'Game' },
  { id: 'none', label: 'None' },
];

/** How the label menu names a context. */
export function contextName(context: LabelContext): string {
  return LABEL_CONTEXTS.find((option) => option.id === context)?.label ?? context;
}

/** Whether a string is one of the contexts, for what is read back from a saved set. */
export function isLabelContext(value: string | null | undefined): value is LabelContext {
  return LABEL_CONTEXTS.some((option) => option.id === value);
}

/** What a label is made of. */
export interface LabelChoice {
  readonly first: LabelContext;
  readonly second: LabelContext;
}

/**
 * The label a comparison opens with: the comment, as the mockup names its captures ("8P + 16E").
 *
 * 1.x opens with the date and time. A comparison is usually of captures of one game, taken to tell
 * one setting from another, and the comment is where a user writes which; a capture without one
 * falls back to the date and time (`labelOf`), so the default never leaves a row blank.
 */
export const DEFAULT_LABEL: LabelChoice = { first: 'comment', second: 'none' };

/** One fact about a capture, as a label shows it; empty where the capture does not say. */
export function contextValue(
  context: LabelContext,
  summary: RecordSummaryDto,
  detail: RecordDetailDto | null | undefined,
): string {
  const info = detail?.info;

  switch (context) {
    case 'datetime':
      return formatDateTime(summary.createdAt);
    case 'cpu':
      return clean(info?.processor ?? summary.processor);
    case 'gpu':
      return clean(info?.gpu ?? summary.gpu);
    case 'ram':
      return clean(info?.systemRam);
    case 'comment':
      return clean(info?.comment ?? summary.comment);
    case 'driver':
      return clean(info?.gpuDriverVersion);
    case 'api':
      return clean(info?.apiInfo);
    case 'game':
      return clean(info?.gameName ?? summary.gameName ?? summary.name);
    default:
      return '';
  }
}

/**
 * The label of one capture: what the user typed for it in this comparison, else the two facts the
 * label is made of, else when it was taken - a row with no name cannot be told from the others.
 */
export function labelOf(
  summary: RecordSummaryDto,
  detail: RecordDetailDto | null | undefined,
  choice: LabelChoice,
  custom?: string | null,
): string {
  const typed = clean(custom);

  if (typed) {
    return typed;
  }

  const parts = [contextValue(choice.first, summary, detail), contextValue(choice.second, summary, detail)].filter(
    (part, index, all) => part !== '' && all.indexOf(part) === index,
  );

  return parts.length > 0 ? parts.join(' · ') : formatDateTime(summary.createdAt);
}

/** What tells captures with the same label apart. */
export interface LabelledCapture {
  readonly label: string;
  readonly game: string;
  readonly createdAt: string;
}

/**
 * The names of captures where only the name tells one from another, as in a legend.
 *
 * Captures of one PC easily have the same label: the same comment, or none and the same processor. As in 1.x those get the
 * game beside it where they are of several, and the time they were taken where the game is there more than once; to the
 * second where the minute is not enough.
 */
export function distinctNames(captures: readonly LabelledCapture[]): readonly string[] {
  return captures.map((capture, at) => {
    const alike = captures.filter(({ label }) => label === capture.label);

    if (alike.length === 1) {
      return capture.label;
    }

    const ofTheGame = alike.filter(({ game }) => game === capture.game);
    const parts = [capture.label, ofTheGame.length < alike.length ? capture.game : ''];

    if (ofTheGame.length > 1) {
      const tells = [formatDateTime, formatTimeToTheSecond].find(
        (tell) => new Set(ofTheGame.map(({ createdAt }) => tell(createdAt))).size === ofTheGame.length,
      );

      // Twice the same capture at the same second, such as one that was copied: a number is all there is left.
      parts.push(tells ? tells(capture.createdAt) : `${captures.slice(0, at + 1).filter((other) => ofTheGame.includes(other)).length}`);
    }

    return parts.filter((part) => part !== '').join(' · ');
  });
}

/** "20:18:31". */
function formatTimeToTheSecond(iso: string): string {
  const when = new Date(iso);

  return Number.isNaN(when.getTime()) ? '' : when.toLocaleTimeString('en-GB');
}

/** "26 Oct 2026, 20:18". */
export function formatDateTime(iso: string): string {
  const when = new Date(iso);

  if (Number.isNaN(when.getTime())) {
    return '';
  }

  return `${formatDate(iso)}, ${when.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

/** "26 Oct 2026". */
export function formatDate(iso: string): string {
  const when = new Date(iso);

  return Number.isNaN(when.getTime())
    ? ''
    : when.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

/** "6,291 frames". */
export function formatFrames(count: number): string {
  return `${count.toLocaleString('en-US')} frame${count === 1 ? '' : 's'}`;
}

function clean(value: string | null | undefined): string {
  return (value ?? '').replace(/\s+/g, ' ').trim();
}
