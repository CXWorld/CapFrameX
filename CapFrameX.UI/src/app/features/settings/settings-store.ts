import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { Injectable, computed, inject, signal } from '@angular/core';

import { silently } from '../../core/http/silent';
import { AppSettings } from '../../core/settings/app-settings';
import { AppPathsDto } from '../../data-access/app-paths';
import { AutostartDto } from '../../data-access/autostart';
import {
  AppSettingsDto,
  AppSettingsPatch,
  AppVersionDto,
  ImportResultDto,
  ImportSourcesResponse,
} from '../../data-access/contracts';
import { RecordLibraryStore } from '../../library/record-library-store';

/**
 * What the settings view works with: the user's settings, what they start as, and what importing
 * does.
 *
 * The settings themselves are the core's (`AppSettings`), because the shell needs the look before
 * this view is ever opened. What is added here belongs to the view alone: the defaults "Reset this
 * page" goes back to, the service's version and folders for About, where captures could be
 * imported from, and the import.
 */
@Injectable({ providedIn: 'root' })
export class SettingsStore {
  private readonly http = inject(HttpClient);
  private readonly app = inject(AppSettings);
  private readonly library = inject(RecordLibraryStore);

  private readonly sourcesResource = httpResource<ImportSourcesResponse>(() => '/api/records/import/sources');

  // Silent, all of them: a service from before an endpoint existed leaves a part of a page empty,
  // which the page says, rather than an error nobody can act on.
  private readonly defaultsResource = httpResource<AppSettingsDto>(() => ({
    url: '/api/settings/defaults',
    context: silently(),
  }));

  private readonly versionResource = httpResource<AppVersionDto>(() => ({ url: '/api/app/version', context: silently() }));

  private readonly pathsResource = httpResource<AppPathsDto>(() => ({ url: '/api/app/paths', context: silently() }));

  private readonly autostartResource = httpResource<AutostartDto>(() => ({ url: '/api/app/autostart', context: silently() }));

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

  /** What a fresh installation starts with, or nothing while the service has not said. */
  readonly defaults = computed(() => (this.defaultsResource.hasValue() ? this.defaultsResource.value() : null));

  /** The service's version, or nothing while it has not said. */
  readonly version = computed(() => (this.versionResource.hasValue() ? this.versionResource.value() : null));

  /** Where the service keeps its files, or nothing while it has not said. */
  readonly paths = computed(() => (this.pathsResource.hasValue() ? this.pathsResource.value() : null));

  /** Whether the service answered about its folders, one way or the other. */
  readonly pathsSettled = computed(() => !this.pathsResource.isLoading());

  /** Whether the service starts with the system, or nothing while it has not said. */
  readonly autostart = computed(() => (this.autostartResource.hasValue() ? this.autostartResource.value() : null));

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

  /** Has the service start with the system, or no longer. What the system refuses goes back to what it was. */
  async setAutostart(enabled: boolean): Promise<void> {
    const before = this.autostart();

    if (!before) {
      return;
    }

    this.autostartResource.set({ ...before, enabled });

    try {
      this.autostartResource.set(await firstValueFrom(this.http.put<AutostartDto>('/api/app/autostart', { enabled })));
    } catch {
      // The reason is in the status bar, as that of every request that failed.
      this.autostartResource.set(before);
    }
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
