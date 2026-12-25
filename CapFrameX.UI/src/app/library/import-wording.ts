import { ImportRunDto } from '../data-access/import-contracts';

/** "1 capture", "306 captures". */
export function captures(count: number): string {
  return `${count.toLocaleString('en-US')} ${count === 1 ? 'capture' : 'captures'}`;
}

/** A size as the file manager says it: "483 MB", "1.6 GB". */
export function fileSize(bytes: number): string {
  // The file managers of all three desktops differ in whether a megabyte is 1000 or 1024 kilobytes; Windows, where most captures
  // of 1.x are, takes 1024.
  const units = ['KB', 'MB', 'GB', 'TB'];
  let value = bytes / 1024;
  let unit = 0;

  while (value >= 1000 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }

  const text = value >= 10 ? Math.round(value).toLocaleString('en-US') : value.toFixed(unit === 0 ? 0 : 1);

  return `${text} ${units[unit]}`;
}

/** What an import did, in one line. */
export function outcome(run: ImportRunDto): string {
  const parts = [`${run.imported.toLocaleString('en-US')} imported`];

  if (run.alreadyKnown > 0) {
    parts.push(`${run.alreadyKnown.toLocaleString('en-US')} in the database already`);
  }

  if (run.failed > 0) {
    parts.push(`${run.failed.toLocaleString('en-US')} failed`);
  }

  return parts.join(' · ');
}

/** How an import ended, as a heading. */
export function ending(run: ImportRunDto): string {
  switch (run.state) {
    case 'finished':
      return run.total === 0 ? 'No captures found' : 'Import finished';
    case 'cancelled':
      return 'Import stopped';
    default:
      return 'Import failed';
  }
}

/** The name of a file without its folders, on either kind of path. */
export function fileName(path: string): string {
  return path.slice(Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\')) + 1);
}
