import { HttpErrorResponse, HttpEventType, HttpResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, lastValueFrom, tap } from 'rxjs';

import { saveFile, wordsFor } from '../core/host/save-file';
import { ErrorSurface } from '../core/http/error-surface';
import { describeError } from '../core/http/problem-details';
import { RecordFilesClient, fileNameOf, readRefusal } from '../data-access/record-files-client';
import { captures, fileSize } from './import-wording';

/** The parts of the window that export captures. */
export type ExportPlace = 'list' | 'analysis' | 'settings';

/** How the service ends an archive that is whole. One without it broke off on the way. */
const END = /CapFrameX export: (\d+) of (\d+)$/;

/** How many of the captures are in an archive the service made. Throws where it is not whole. */
export async function readEnd(archive: Blob): Promise<{ exported: number; total: number }> {
  const end = END.exec(await archive.slice(-64).text());

  if (!end) {
    throw new Error('The service broke it off. Nothing was saved.');
  }

  return { exported: Number(end[1]), total: Number(end[2]) };
}

/**
 * Captures out of the database as files, which CapFrameX 1.9 opens and an import reads.
 *
 * One capture is a file, several are an archive. A browser saves either as a download, the desktop host asks where to; the service
 * is never told a folder. One at a time, whichever part of the window asked for it; that part shows how it goes (`messageIn`).
 */
@Injectable({ providedIn: 'root' })
export class RecordExport {
  /** How long a result is shown. */
  static readonly ShownMs = 8000;

  private readonly client = inject(RecordFilesClient);
  private readonly errors = inject(ErrorSurface);

  private readonly message = signal('');
  private readonly place = signal<ExportPlace>('list');

  /** Whether one is being made; a second one waits for the user to ask again. */
  readonly running = signal(false);

  private clearing: ReturnType<typeof setTimeout> | null = null;

  /** What an export that was started there is doing, or what came of it, for a moment. */
  messageIn(place: ExportPlace): string {
    return place === this.place() ? this.message() : '';
  }

  /** One capture, as its file. */
  one(id: string, place: ExportPlace): Promise<void> {
    return this.run(place, async () => {
      const answer = await firstValueFrom(this.client.one(id));

      return this.save(answer.body!, fileNameOf(answer) ?? 'capture.json');
    });
  }

  /** Those captures, or all there are. A single one is a file and no archive. */
  several(ids: readonly string[] | null, place: ExportPlace): Promise<void> {
    if (ids?.length === 1) {
      return this.one(ids[0], place);
    }

    return this.run(place, async () => {
      const last = await lastValueFrom(
        this.client.archive(ids).pipe(
          tap((event) => {
            if (event.type === HttpEventType.DownloadProgress) {
              this.say(`Preparing… ${fileSize(event.loaded)}`);
            }
          }),
        ),
      );
      const answer = last as HttpResponse<Blob>;
      const archive = answer.body!;
      const { exported, total } = await readEnd(archive);

      if (exported === 0) {
        throw new Error(total === 1 ? 'The capture could not be read.' : `None of the ${captures(total)} could be read.`);
      }

      const said = await this.save(archive, fileNameOf(answer) ?? 'CapFrameX-captures.zip');

      return said !== '' && exported < total ? `${said}. ${captures(total - exported)} could not be read; the archive names them.` : said;
    });
  }

  /** Says for a moment what came of captures that left some other way. */
  tell(place: ExportPlace, message: string): void {
    this.place.set(place);
    this.say(message);
    this.clearing = setTimeout(() => this.message.set(''), RecordExport.ShownMs);
  }

  private async save(file: Blob, name: string): Promise<string> {
    // Nothing is said as long as the dialog of the desktop is open.
    this.say('');

    return wordsFor(await saveFile(file, name));
  }

  private async run(place: ExportPlace, work: () => Promise<string>): Promise<void> {
    if (this.running()) {
      return;
    }

    this.place.set(place);
    this.running.set(true);
    this.say('Preparing…');

    try {
      this.tell(place, await work());
    } catch (failure) {
      this.say('');
      this.errors.report(
        failure instanceof HttpErrorResponse
          ? describeError(await readRefusal(failure))
          : { status: 0, title: 'The export failed.', detail: failure instanceof Error ? failure.message : undefined },
      );
    } finally {
      this.running.set(false);
    }
  }

  private say(message: string): void {
    if (this.clearing !== null) {
      clearTimeout(this.clearing);
      this.clearing = null;
    }

    this.message.set(message);
  }
}
