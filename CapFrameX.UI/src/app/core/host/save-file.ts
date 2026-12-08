/**
 * Saves a file the page made.
 *
 * In a browser that is a download; the desktop host is to turn it into a save dialog, which is why
 * this lives with the host and every view saves through it rather than each making its own link.
 * Nothing here knows what the file holds.
 */
export function saveFile(file: Blob, name: string): void {
  const link = document.createElement('a');
  const url = URL.createObjectURL(file);

  link.href = url;
  link.download = name;
  link.click();

  // The download has its own reference by the time the next task runs.
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
