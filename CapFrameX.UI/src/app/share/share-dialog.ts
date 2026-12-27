import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, Injector, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { RecordSummaryDto } from '../data-access/contracts';
import { captures } from '../library/import-wording';
import { recordName } from '../library/record-wording';
import { openDialog } from '../ui/dialog/dialog';
import { Icon } from '../ui/icon/icon';
import { SharedFiles } from './shared-files';

/** Asks what goes into a file for somebody else, and makes it. Answers what came of it; nothing where the user changed their mind. */
export async function openShare(injector: Injector, records: readonly RecordSummaryDto[]): Promise<string> {
  const ref = openDialog<string, readonly RecordSummaryDto[]>(injector.get(Dialog), ShareDialog, {
    width: '480px',
    ariaLabelledBy: 'cx-share-title',
    autoFocus: '[cdkFocusInitial]',
    data: records,
  });

  return (await firstValueFrom(ref.closed)) ?? '';
}

/**
 * Captures from one user to another, without a server between them: they become a file, with a title and a note. How it gets to the other side is
 * the user's - a chat, a mail, a folder both can see.
 *
 * 1.x uploaded captures to a server, under an account, and handed out a number for them. 2.0 has neither (the owner, 2026-12-27), and so no page for it:
 * the list of captures shares, wherever it is.
 */
@Component({
  selector: 'cx-share-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <form class="cx-dialog" (submit)="save($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-share-title" class="cx-dialog-title">{{ heading() }}</h2>
        <p class="cx-dialog-subtitle">As one file, to send however you like</p>
      </header>

      <div class="cx-dialog-body">
        <ul aria-label="Captures for the file">
          @for (record of records(); track record.id) {
            <li>
              <span class="name" [title]="name(record)">{{ name(record) }}</span>
              <span class="when">{{ when(record.createdAt) }}</span>
              @if (records().length > 1) {
                <button type="button" class="cx-icon-button" [disabled]="files.busy()" [attr.aria-label]="'Leave out ' + name(record)" (click)="leaveOut(record)">
                  <cx-icon name="x" [size]="13" />
                </button>
              }
            </li>
          }
        </ul>

        <label class="cx-field">
          <span>Title</span>
          <input cdkFocusInitial name="title" autocomplete="off" maxlength="200" placeholder="What the file is about" [value]="title()" (input)="title.set(typed($event))" />
        </label>
        <label class="cx-field">
          <span>Note</span>
          <textarea name="note" rows="3" maxlength="4000" placeholder="What the other side should know" [value]="note()" (input)="note.set(typed($event))"></textarea>
        </label>
        <p>
          The captures are in it as they are, with the hardware, the comments and the sensor data. CapFrameX 2.0 opens the file; unpacked as a ZIP archive, it
          has files for CapFrameX 1.9.
        </p>
      </div>

      <footer class="cx-dialog-actions">
        <span class="start" role="status">{{ said() }}</span>
        <button type="button" class="cx-button" (click)="ref.close()">Cancel</button>
        <button type="submit" class="cx-button primary" [disabled]="files.busy()">Save file…</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    ul {
      display: flex;
      flex: none;
      flex-direction: column;
      max-height: 186px;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      list-style: none;
      scrollbar-width: thin;
    }

    li {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-4);
      min-height: 30px;
      color: var(--cx-text);
    }

    li + li {
      border-top: 1px solid var(--cx-line);
    }

    .name {
      flex: 1;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .when {
      color: var(--cx-text-muted);
    }

    .start {
      align-self: center;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }
  `,
})
export class ShareDialog {
  protected readonly ref = inject<DialogRef<string>>(DialogRef);
  protected readonly files = inject(SharedFiles);

  protected readonly records = signal(inject<readonly RecordSummaryDto[]>(DIALOG_DATA));
  protected readonly title = signal('');
  protected readonly note = signal('');
  protected readonly said = signal('');
  protected readonly heading = computed(() => (this.records().length === 1 ? 'Share this capture' : `Share ${captures(this.records().length)}`));
  protected readonly name = recordName;

  protected when(at: string): string {
    return new Date(at).toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  }

  protected typed(event: Event): string {
    return (event.target as HTMLInputElement | HTMLTextAreaElement).value;
  }

  protected leaveOut(record: RecordSummaryDto): void {
    this.records.update((records) => records.filter((one) => one !== record));
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();

    const said = await this.files.save({ ids: this.records().map((record) => record.id), title: this.title().trim(), note: this.note().trim() }, (progress) =>
      this.said.set(progress),
    );

    // Not saved, or not yet: whoever closed the desktop's dialog may want another name for it.
    if (said) {
      this.ref.close(said);
    } else {
      this.said.set('');
    }
  }
}
