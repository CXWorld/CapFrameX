import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';

import { captures } from '../../library/import-wording';
import { RecordLibrary } from '../../library/record-library';
import { RecordLibraryStore } from '../../library/record-library-store';
import { recordName } from '../../library/record-wording';
import { OPENED } from '../../share/share-wording';
import { SharedFiles } from '../../share/shared-files';
import { Card } from '../../ui/card/card';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Workspace } from '../../ui/workspace/workspace';

/** How long is said what came of it. */
const SHOWN_MS = 8000;

/**
 * Captures from one user to another, without a server between them: the ones chosen in the list become a file, and a file somebody has sent is
 * opened. How it gets from the one to the other is theirs - a chat, a mail, a folder both can see.
 *
 * 1.x uploaded captures to a server and handed out a number for them; the owner's decision of 2026-12-27 is a file instead.
 */
@Component({
  selector: 'cx-share-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Icon, PageHeader, RecordLibrary, Workspace],
  template: `
    <cx-record-library selection="multiple" scope="share" />

    <cx-workspace>
      <cx-page-header heading="Share" subheading="Captures as one file, to send however you like" />

      <div class="cards">
        <cx-card heading="Make a file">
          @if (chosen().length === 0) {
            <p class="about">Choose the captures in the list. A comparison is shared from its own page, under Export.</p>
          } @else {
            <ul aria-label="Captures for the file">
              @for (record of chosen(); track record.id) {
                <li>
                  <span class="name" [title]="name(record)">{{ name(record) }}</span>
                  <span class="when">{{ when(record.createdAt) }}</span>
                  <button type="button" class="cx-icon-button" [attr.aria-label]="'Leave out ' + name(record)" (click)="selection.toggle(record.id)">
                    <cx-icon name="x" [size]="13" />
                  </button>
                </li>
              }
            </ul>
          }

          <label class="cx-field">
            <span>Title</span>
            <input name="title" maxlength="200" placeholder="What the file is about" [value]="title()" (input)="title.set(typed($event))" />
          </label>
          <label class="cx-field">
            <span>Note</span>
            <textarea name="note" rows="4" maxlength="4000" placeholder="What the other side should know" [value]="note()" (input)="note.set(typed($event))"></textarea>
          </label>

          <div class="action">
            <button type="button" class="cx-button primary" [disabled]="chosen().length === 0 || files.busy()" (click)="save()">
              <cx-icon name="share" [size]="15" />
              {{ label() }}
            </button>
            <span class="said" role="status">{{ said() }}</span>
          </div>
          <p class="about">The file has the captures as they are, with the hardware, the comments and the sensor data in them. It can be opened with CapFrameX 2.0; unpacked as a ZIP archive, it has files for CapFrameX 1.9.</p>
        </cx-card>

        <cx-card heading="Open a file">
          <div class="drop">
            <cx-icon name="file-import" [size]="26" />
            <p>Drag a file into the window, or choose one.</p>
            <button type="button" class="cx-button" [disabled]="files.busy()" (click)="picker.click()">Choose file…</button>
            <input #picker type="file" class="cx-visually-hidden" tabindex="-1" aria-hidden="true" [accept]="opened" (change)="pick(picker)" />
          </div>
          <p class="about">You see what is in it before anything is imported. Captures of CapFrameX 1.x (.json) and archives of them (.zip) open as well.</p>
        </cx-card>
      </div>
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .cards {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(300px, 1fr));
      align-items: start;
      gap: var(--cx-space-5);
      max-width: 980px;
      min-height: 0;
      overflow-y: auto;
    }

    .cx-field + .cx-field,
    ul + .cx-field,
    .about + .cx-field {
      margin-top: var(--cx-space-5);
    }

    ul {
      display: flex;
      flex-direction: column;
      max-height: 232px;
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
      font-size: var(--cx-text-12);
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

    .when,
    .about,
    .said {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    .action {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-3) var(--cx-space-5);
      margin: var(--cx-space-6) 0 var(--cx-space-4);
    }

    .drop {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-4);
      margin-bottom: var(--cx-space-4);
      padding: var(--cx-space-7) var(--cx-space-5);
      border: 1px dashed var(--cx-line-strong);
      border-radius: var(--cx-card-radius);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      text-align: center;
    }
  `,
})
export class ShareView {
  protected readonly files = inject(SharedFiles);
  protected readonly selection = inject(RecordLibraryStore).selection('share');

  protected readonly chosen = this.selection.records;
  protected readonly title = signal('');
  protected readonly note = signal('');
  protected readonly said = signal('');
  protected readonly opened = OPENED;
  protected readonly name = recordName;
  protected readonly label = computed(() => (this.chosen().length === 0 ? 'Save file…' : `Save ${captures(this.chosen().length)} as a file…`));

  private clearing: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.clearing));
  }

  protected when(at: string): string {
    return new Date(at).toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  }

  protected typed(event: Event): string {
    return (event.target as HTMLInputElement | HTMLTextAreaElement).value;
  }

  protected async save(): Promise<void> {
    clearTimeout(this.clearing);
    this.said.set(
      await this.files.save({ ids: this.chosen().map((record) => record.id), title: this.title().trim(), note: this.note().trim() }, (said) => this.said.set(said)),
    );
    this.clearing = setTimeout(() => this.said.set(''), SHOWN_MS);
  }

  protected pick(picker: HTMLInputElement): void {
    const file = picker.files?.[0];

    // The same file chosen again is another choice.
    picker.value = '';

    if (file) {
      void this.files.open(file, file.name);
    }
  }
}
