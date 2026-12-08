import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { Injectable, computed, inject, signal } from '@angular/core';

import { AppSettings } from '../../core/settings/app-settings';
import { AppSettingsPatch, ImportResultDto, ImportSourcesResponse } from '../../data-access/contracts';
import { RecordLibraryStore } from '../../library/record-library-store';

/**
 * What the settings view works with: the user's settings, and what importing does.
 *
 * The settings themselves are the core's (`AppSettings`), because the shell needs the look before
 * this view is ever opened. What is added here belongs to the view alone: where captures could be
 * imported from, and the import.
 */
@Injectable({ providedIn: 'root' })
export class SettingsStore {
  private readonly http = inject(HttpClient);
  private readonly app = inject(AppSettings);
  private readonly library = inject(RecordLibraryStore);

  private readonly sourcesResource = httpResource<ImportSourcesResponse>(() => '/api/records/import/sources');

  /** Whether a change is on its way to the service. */
  readonly saving = this.app.saving;

  /** Whether an import is running. */
  readonly importing = signal(false);

  /** What the last import did, until the next one. */
  readonly lastImport = signal<ImportResultDto | null>(null);

  /** The settings as the service last reported them. */
  readonly settings = this.app.settings;

  /** Whether the first answer is still on its way. */
  readonly loading = this.app.loading;

  /** Folders worth offering to import from. */
  readonly sources = computed(() =>
    this.sourcesResource.hasValue() ? this.sourcesResource.value().sources : [],
  );

  /** Whether the user has already been asked about the first import. */
  readonly importOffered = computed(() =>
    this.sourcesResource.hasValue() ? this.sourcesResource.value().offered : true,
  );

  /** Sends a patch and keeps what the service answers. */
  save(patch: AppSettingsPatch): Promise<void> {
    return this.app.save(patch);
  }

  /** Imports every capture in a folder. */
  async import(path: string): Promise<void> {
    this.importing.set(true);

    try {
      const result = await firstValueFrom(
        this.http.post<ImportResultDto>('/api/records/import', { path, recursive: true }),
      );

      this.lastImport.set(result);

      if (result.imported > 0) {
        // The service announces this on the event stream as well; asking now means the list is
        // right by the time the user switches back to it.
        this.library.refresh();
      }

      this.sourcesResource.reload();
    } finally {
      this.importing.set(false);
    }
  }
}
