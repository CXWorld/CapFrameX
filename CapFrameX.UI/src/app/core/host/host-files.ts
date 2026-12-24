import { DOCUMENT, Injectable, inject } from '@angular/core';

import { ErrorSurface } from '../http/error-surface';
import { CxHostFiles } from './host-window';

/** The folders of CapFrameX by the names the host knows; which ones they are, the service says. */
export type HostFolder = 'captures' | 'configuration' | 'data' | 'logs';

/** What the user is asked to choose a folder for. */
export type FolderPurpose = 'captures' | 'import';

/**
 * Folders and files, as far as the desktop host shows or asks for them (UI plan 6.2).
 *
 * The page names what it means - a folder by its word, a record by its id - and never a path: the host asks the service for
 * that. The one path that comes back is the one the user has just chosen. In a browser tab there is no host, `available` says
 * so, and what would lead here is not offered.
 */
@Injectable({ providedIn: 'root' })
export class HostFiles {
  private readonly document = inject(DOCUMENT);
  private readonly errors = inject(ErrorSurface);

  /** Whether there is a host that can do it. It is there before the page is, so this does not change. */
  readonly available = this.host() !== undefined;

  /** The folder the user chooses, or null where nothing was chosen. */
  async choose(purpose: FolderPurpose): Promise<string | null> {
    return (await this.host()?.chooseFolder?.(purpose)) ?? null;
  }

  /** Shows a folder in the file manager. */
  async open(folder: HostFolder): Promise<void> {
    this.tell(await this.host()?.openFolder?.(folder), 'The folder was not opened.', 'It does not exist yet, or no more.');
  }

  /** Shows the file of a record in its folder. */
  async reveal(record: string): Promise<void> {
    this.tell(
      await this.host()?.revealRecord?.(record),
      'The file was not shown.',
      'This capture has no file any more; it is in the database.',
    );
  }

  private tell(answer: string | null | undefined, title: string, missing: string): void {
    if (answer === 'missing') {
      this.errors.report({ status: 0, title, detail: missing });
    } else if (answer === 'failed') {
      this.errors.report({ status: 0, title, detail: 'The file manager or the service did not answer.' });
    }
  }

  private host(): CxHostFiles | undefined {
    return this.document.defaultView?.cxHost?.files;
  }
}
