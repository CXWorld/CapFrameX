import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse, HttpEventType, HttpResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, lastValueFrom, tap } from 'rxjs';

import { saveFile, wordsFor } from '../core/host/save-file';
import { ErrorSurface } from '../core/http/error-surface';
import { describeError } from '../core/http/problem-details';
import { fileNameOf, readRefusal } from '../data-access/record-files-client';
import { ShareClient } from '../data-access/share-client';
import { ShareRequest } from '../data-access/share-contracts';
import { captures, fileSize } from '../library/import-wording';
import { readEnd } from '../library/record-export';
import { openDialog } from '../ui/dialog/dialog';
import { SharedFileData, SharedFileDialog } from './shared-file-dialog';
import { LARGEST_FILE, SHARED_EXTENSION } from './share-wording';

/**
 * Captures from one user to another, in a file they pass on however they like: a chat, a mail, a folder both can see.
 *
 * No server of ours is between them. The service puts the file together and takes it apart; this page gets the one from it and hands it the
 * other, so neither names a path to it.
 */
@Injectable({ providedIn: 'root' })
export class SharedFiles {
  private readonly client = inject(ShareClient);
  private readonly dialog = inject(Dialog);
  private readonly errors = inject(ErrorSurface);

  /** Whether one is being made or opened; the next one waits for the user to ask again. */
  readonly busy = signal(false);

  /** Makes a file and saves it. Answers what to say of it; nothing where the user changed their mind or was told already. */
  async save(request: ShareRequest, progress: (said: string) => void = () => undefined): Promise<string> {
    if (this.busy()) {
      return '';
    }

    this.busy.set(true);
    progress('Preparing…');

    try {
      const last = await lastValueFrom(
        this.client.make(request).pipe(
          tap((event) => {
            if (event.type === HttpEventType.DownloadProgress) {
              progress(`Preparing… ${fileSize(event.loaded)}`);
            }
          }),
        ),
      );
      const answer = last as HttpResponse<Blob>;
      const file = answer.body!;
      const { exported, total } = await readEnd(file);

      if (exported === 0) {
        throw new Error(total === 1 ? 'The capture could not be read.' : `None of the ${captures(total)} could be read.`);
      }

      // Nothing is said as long as the dialog of the desktop is open.
      progress('');
      const said = wordsFor(await saveFile(file, fileNameOf(answer) ?? `CapFrameX captures${SHARED_EXTENSION}`));

      return said === '' || exported === total ? said : `${said}. ${captures(total - exported)} could not be read and ${total - exported === 1 ? 'is' : 'are'} not in it.`;
    } catch (failure) {
      this.errors.report(
        failure instanceof HttpErrorResponse
          ? describeError(await readRefusal(failure))
          : { status: 0, title: 'The file was not made.', detail: failure instanceof Error ? failure.message : undefined },
      );

      return '';
    } finally {
      this.busy.set(false);
    }
  }

  /** The file the user has opened with this program. The host gives it out once. */
  async openFromHost(name: string): Promise<void> {
    const answer = await fetch('/host/opened');

    if (!answer.ok) {
      this.errors.report({ status: 0, title: `${name} was not opened.`, detail: `It could not be read, or has more than ${fileSize(LARGEST_FILE)}.` });

      return;
    }

    const file = await answer.blob();

    // Asked for outside of this window, so it waits for whatever is open in it, and is not forgotten.
    while (this.busy() || this.dialog.openDialogs.length > 0) {
      await new Promise((resolve) => setTimeout(resolve, 200));
    }

    await this.open(file, name);
  }

  /** Looks into a file and asks what to take over from it. */
  async open(file: Blob, name: string): Promise<void> {
    // Whoever is asked something already answers that first.
    if (this.busy() || this.dialog.openDialogs.length > 0) {
      return;
    }

    if (file.size > LARGEST_FILE) {
      this.errors.report({ status: 0, title: `${name} was not opened.`, detail: `It has ${fileSize(file.size)}. CapFrameX opens files of up to ${fileSize(LARGEST_FILE)}.` });

      return;
    }

    this.busy.set(true);

    try {
      const found = await firstValueFrom(this.client.look(file));

      openDialog<void, SharedFileData>(this.dialog, SharedFileDialog, {
        width: '520px',
        ariaLabelledBy: 'cx-shared-title',
        autoFocus: '[cdkFocusInitial]',
        data: { file, name, found },
      });
    } catch (failure) {
      this.errors.report(
        failure instanceof HttpErrorResponse
          ? { ...describeError(failure), title: `${name} was not opened.` }
          : { status: 0, title: `${name} was not opened.`, detail: failure instanceof Error ? failure.message : undefined },
      );
    } finally {
      this.busy.set(false);
    }
  }
}
