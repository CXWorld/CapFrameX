import { SharedCaptureDto, SharedFileDto, SharedImportDto } from '../data-access/share-contracts';
import { captures } from '../library/import-wording';

/** What such a file is called at its end. */
export const SHARED_EXTENSION = '.capframex';

/** What can be opened: such a file, an archive of an export, a capture of 1.x. */
export const OPENED = `${SHARED_EXTENSION},.zip,.json`;

/** The most the service takes, in bytes. */
export const LARGEST_FILE = 256 * 1024 * 1024;

/** Where a file comes from: "3 captures · CapFrameX 2.0.0.0 · 27 Dec 2026". */
export function originOf(file: SharedFileDto): string {
  const parts = [captures(file.captures.length)];

  if (file.createdBy) {
    parts.push(file.createdBy);
  }

  if (file.createdAt) {
    parts.push(day(file.createdAt));
  }

  return parts.join(' · ');
}

/** What a capture is called: its game, or its file where it names none. */
export function nameOf(capture: SharedCaptureDto): string {
  return capture.gameName || capture.processName || capture.file;
}

/** What tells it apart from others of the game: when, how long, and what was noted about it. */
export function detailOf(capture: SharedCaptureDto): string {
  const parts = [];

  if (capture.capturedAt) {
    parts.push(day(capture.capturedAt));
  }

  parts.push(`${Math.round(capture.durationSeconds).toLocaleString('en-US')} s`);

  if (capture.runCount > 1) {
    parts.push(`${capture.runCount} runs`);
  }

  if (capture.comment) {
    parts.push(capture.comment);
  }

  return parts.join(' · ');
}

/** What an import did: "2 captures imported · 1 was there already · comparison "Drivers" saved". */
export function resultOf(result: SharedImportDto): string {
  const parts = [];

  if (result.imported > 0) {
    parts.push(`${captures(result.imported)} imported`);
  }

  if (result.alreadyKnown > 0) {
    parts.push(`${result.alreadyKnown.toLocaleString('en-US')} ${result.alreadyKnown === 1 ? 'was' : 'were'} there already`);
  }

  if (result.failed > 0) {
    parts.push(`${result.failed.toLocaleString('en-US')} failed`);
  }

  if (result.comparisonName) {
    parts.push(`comparison "${result.comparisonName}" saved`);
  }

  return parts.join(' · ') || 'Nothing was imported';
}

function day(at: string): string {
  return new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}
