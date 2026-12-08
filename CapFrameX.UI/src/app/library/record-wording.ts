import { RecordSummaryDto } from '../data-access/contracts';
import { ConfirmOptions } from '../ui/dialog/dialog';

/** What a record is called in a sentence: the game, or the file where no game is recorded. */
export function recordName(record: RecordSummaryDto): string {
  return record.gameName || record.name;
}

/**
 * The question before a record is deleted.
 *
 * It names the record by the game and the moment, because that is how the list shows it, and says
 * where the capture goes: a deleted record is hours of benchmarking, and the trash - the recycle
 * bin on Windows - is where it can be had back. "Trash" for every platform: the frontend does not
 * ask which one it runs on.
 */
export function deletePrompt(record: RecordSummaryDto, returnFocusTo?: HTMLElement): ConfirmOptions {
  const when = new Date(record.createdAt).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });

  return {
    title: 'Delete this capture?',
    message: `${recordName(record)}, captured ${when}, is moved to the trash, where it can be restored from.`,
    confirm: 'Delete',
    danger: true,
    returnFocusTo,
  };
}
