/** What became of a file the page made, and what it is called now: the user may have named it anew. */
export interface SavedFile {
  readonly outcome: 'saved' | 'cancelled' | 'failed';
  readonly name: string;
}

/**
 * Saves a file the page made.
 *
 * In a browser that is a download, and nobody hears more of it. The desktop host makes a save dialog of it and says what came of
 * that, which is why every view saves through here and none claims by itself that a file was saved. Nothing here knows what the
 * file holds.
 */
export async function saveFile(file: Blob, name: string): Promise<SavedFile> {
  // Asked before the download begins, so the host knows whom to tell.
  const answer = window.cxHost?.files?.saved?.(name);
  const link = document.createElement('a');
  const url = URL.createObjectURL(file);

  link.href = url;
  link.download = name;
  link.click();

  // The download has its own reference by the time the next task runs.
  setTimeout(() => URL.revokeObjectURL(url), 0);

  if (!answer) {
    return { outcome: 'saved', name };
  }

  const said = (await answer) ?? 'failed';

  return said.startsWith('saved:')
    ? { outcome: 'saved', name: said.slice('saved:'.length) }
    : { outcome: said === 'cancelled' ? 'cancelled' : 'failed', name };
}

/** What a view says of it; nothing where the user changed their mind. */
export function wordsFor(saved: SavedFile): string {
  switch (saved.outcome) {
    case 'saved':
      return `Saved ${saved.name}`;
    case 'cancelled':
      return '';
    case 'failed':
      return `${saved.name} was not saved`;
  }
}
