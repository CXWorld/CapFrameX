import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';

import { HostFiles } from '../../core/host/host-files';
import { ImportProgress } from '../../library/import-progress';
import { ImportRun } from '../../library/import-run';
import { captures, fileSize } from '../../library/import-wording';
import { RecordExport } from '../../library/record-export';
import { Card } from '../../ui/card/card';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Paths and storage: the folder the service watches, importing captures from elsewhere, and getting them out again.
 *
 * A path is the service's to resolve and check (UI plan 6.3): what is typed is sent as it is, and
 * the field shows what the service made of it. The desktop host can ask for one with the dialog of
 * the system; what comes of that takes the same way.
 */
@Component({
  selector: 'cx-paths-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, ImportProgress, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="paths" (resetPage)="resetFolder()" />

    @if (store.settings(); as settings) {
      <div class="cards">
        <cx-card heading="Capture folder">
          <p class="lead">
            New captures go into the database. Capture files that lie in this folder, or in one below it, are in the list as well
            and can be imported. Empty: the folder this platform keeps captures in.
          </p>
          <div class="row">
            <input
              [value]="settings.paths.captureDirectory"
              (change)="saveDirectory($event)"
              aria-label="Capture folder"
            />
            @if (files.available) {
              <button type="button" class="cx-button" (click)="chooseDirectory()">Browse…</button>
              <button type="button" class="cx-button" (click)="files.open('captures')">Open folder</button>
            }
          </div>
        </cx-card>

        <cx-card heading="Import">
          <p class="lead">
            An import copies captures into the database, so a record opens whether or not the file it came from is still
            there. The files stay as they are.
          </p>

          @if (import.running() || import.ended()) {
            <div class="run">
              <cx-import-progress />
              @if (import.running()) {
                <button type="button" class="cx-button" (click)="import.stop()">Stop</button>
              } @else {
                <button type="button" class="cx-button" (click)="import.dismiss()">Close</button>
              }
            </div>
          }

          @if (import.sources().length > 0) {
            <ul class="sources">
              @for (source of import.sources(); track source.path) {
                <li>
                  <p class="path">{{ source.path }}</p>
                  <p class="origin">{{ source.origin }} · {{ captures(source.captureCount) }} · {{ size(source.bytes) }}</p>
                </li>
              }
            </ul>
            <div class="row all">
              <p class="origin">
                @if (import.tooLarge()) {
                  In the database they need about {{ size(import.databaseBytes()) }}, and only {{ size(import.freeBytes() ?? 0) }} are free on its drive.
                } @else {
                  These captures are only files so far.
                }
              </p>
              <button
                type="button"
                class="cx-button primary"
                [disabled]="import.running() || import.tooLarge()"
                (click)="import.start()"
              >
                Import {{ captures(import.captureCount()) }}
              </button>
            </div>
          } @else if (import.settled() && !import.running()) {
            <p class="lead">CapFrameX knows of no other captures to import. To import some from elsewhere, name their folder.</p>
          }

          <div class="row">
            <input
              [value]="folder()"
              (input)="folder.set($any($event.target).value)"
              placeholder="Folder holding capture files"
              aria-label="Folder to import from"
            />
            @if (files.available) {
              <button type="button" class="cx-button" (click)="chooseSource()">Browse…</button>
            }
            <button type="button" class="cx-button" [disabled]="import.running() || !folder().trim()" (click)="importFolder()">
              Import folder
            </button>
          </div>

          @if (import.refusal(); as refusal) {
            <p class="refusal" role="alert">{{ refusal }}</p>
          }
        </cx-card>

        <cx-card heading="Export">
          <p class="lead">
            As files, captures can be copied, passed on and opened with CapFrameX 1.9. Whoever goes back to 1.9 exports them first:
            it does not see what is in the database of 2.0. The archive holds one file for each capture.
          </p>
          <div class="row export">
            <button type="button" class="cx-button" [disabled]="exports.running()" (click)="exports.several(null, 'settings')">
              Export all captures…
            </button>
            <p class="origin" role="status">{{ exports.messageIn('settings') }}</p>
          </div>
        </cx-card>
      </div>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    `
    .lead {
      margin-bottom: var(--cx-space-3);
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    .row {
      display: flex;
      gap: var(--cx-space-3);
    }

    .row input {
      flex: 1;
      min-width: 0;
    }

    .sources {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-2);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .sources li {
      padding: var(--cx-space-3) var(--cx-space-4);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius);
      background: var(--cx-bg);
    }

    .path {
      font-size: var(--cx-text-12);
      word-break: break-all;
    }

    .origin {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .sources {
      margin-bottom: var(--cx-space-3);
    }

    .all {
      align-items: center;
      justify-content: space-between;
      margin-bottom: var(--cx-space-5);
    }

    .export {
      align-items: center;
    }

    .export p {
      min-width: 0;
      overflow-wrap: anywhere;
    }

    .run {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: var(--cx-space-3);
      margin-bottom: var(--cx-space-5);
    }

    .run cx-import-progress {
      width: 100%;
    }

    .refusal {
      margin-top: var(--cx-space-3);
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
    }
  `,
  ],
})
export class PathsPage {
  protected readonly store = inject(SettingsStore);
  protected readonly files = inject(HostFiles);
  protected readonly import = inject(ImportRun);
  protected readonly exports = inject(RecordExport);
  protected readonly folder = signal('');
  protected readonly captures = captures;
  protected readonly size = fileSize;

  constructor() {
    this.import.watch();
  }

  protected importFolder(): void {
    void this.import.start(this.folder().trim());
  }

  protected async chooseSource(): Promise<void> {
    this.folder.set((await this.files.choose('import')) ?? this.folder());
  }

  /** A folder the service refuses is named by the error surface, as every refused change is. */
  protected async chooseDirectory(): Promise<void> {
    const captureDirectory = await this.files.choose('captures');

    if (captureDirectory) {
      await this.store.save({ paths: { captureDirectory } }).catch(() => undefined);
    }
  }

  protected async saveDirectory(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const current = this.store.settings()?.paths.captureDirectory ?? '';

    try {
      await this.store.save({ paths: { captureDirectory: input.value } });
    } catch {
      input.value = current;
    }
  }

  /** An empty folder is the service's word for "this platform's own", which is the default. */
  protected resetFolder(): void {
    void this.store.save({ paths: { captureDirectory: '' } }).catch(() => undefined);
  }
}
