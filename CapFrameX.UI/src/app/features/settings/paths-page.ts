import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';

import { HostFiles } from '../../core/host/host-files';
import { Card } from '../../ui/card/card';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Paths and storage: the folder the service watches, and importing captures from elsewhere.
 *
 * A path is the service's to resolve and check (UI plan 6.3): what is typed is sent as it is, and
 * the field shows what the service made of it. The desktop host can ask for one with the dialog of
 * the system; what comes of that takes the same way.
 */
@Component({
  selector: 'cx-paths-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="paths" (resetPage)="resetFolder()" />

    @if (store.settings(); as settings) {
      <div class="cards">
        <cx-card heading="Capture folder">
          <p class="lead">
            Where the service watches for new captures, with its subfolders. Empty: the folder this
            platform keeps captures in.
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
            Captures are read into the database, so a record opens whether or not the file it came
            from is still there.
          </p>

          @if (store.sources().length > 0) {
            <ul class="sources">
              @for (source of store.sources(); track source.path) {
                <li>
                  <div>
                    <p class="path">{{ source.path }}</p>
                    <p class="origin">{{ source.origin }} · {{ source.captureCount }} captures</p>
                  </div>
                  <button
                    type="button"
                    class="cx-button"
                    [disabled]="store.importing()"
                    (click)="importFrom(source.path)"
                  >
                    Import
                  </button>
                </li>
              }
            </ul>
          } @else {
            <p class="lead">Nothing to suggest. Name a folder below.</p>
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
            <button
              type="button"
              class="cx-button primary"
              [disabled]="store.importing() || !folder()"
              (click)="importFrom(folder())"
            >
              {{ store.importing() ? 'Importing…' : 'Import folder' }}
            </button>
          </div>

          @if (store.lastImport(); as result) {
            <p class="result" role="status">
              {{ result.imported }} imported, {{ result.alreadyKnown }} already known,
              {{ result.failed }} unreadable.
            </p>
          }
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
      margin: 0 0 var(--cx-space-4);
      padding: 0;
      list-style: none;
    }

    .sources li {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: var(--cx-space-4);
      padding: var(--cx-space-3) var(--cx-space-4);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius);
      background: var(--cx-bg);
    }

    .path {
      font-size: var(--cx-text-12);
      word-break: break-all;
    }

    .origin,
    .result {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .result {
      margin-top: var(--cx-space-3);
    }
  `,
  ],
})
export class PathsPage {
  protected readonly store = inject(SettingsStore);
  protected readonly files = inject(HostFiles);
  protected readonly folder = signal('');

  protected importFrom(path: string): void {
    void this.store.import(path);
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
