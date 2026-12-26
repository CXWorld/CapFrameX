import { HttpClient, httpResource } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, filter, firstValueFrom } from 'rxjs';

import { UpdatesDto } from '../../data-access/updates';
import { BridgeEvents } from '../bridge/bridge-events';
import { silently } from '../http/silent';

/**
 * Updates of CapFrameX: what the service says about them, and what the user asks it to do.
 *
 * One for the window: the status bar says that there is one, the settings do the rest. It is the service that looks, downloads and runs the
 * setup, also with no window open.
 */
@Injectable({ providedIn: 'root' })
export class Updates {
  private readonly http = inject(HttpClient);

  // Silent: a service from before it could do this leaves the page empty, which says so.
  private readonly resource = httpResource<UpdatesDto>(() => ({ url: '/api/updates', context: silently() }));

  /** How it is, or nothing while the service has not said. */
  readonly current = computed(() => (this.resource.hasValue() ? this.resource.value() : null));

  /** Whether the service answered, one way or the other. */
  readonly settled = computed(() => !this.resource.isLoading());

  /** The version a user should hear of without asking: newer than his, and waiting for him. */
  readonly news = computed(() => {
    const now = this.current();

    return now?.release && !now.release.older && (now.state === 'available' || now.state === 'ready') ? now.release.version : null;
  });

  constructor() {
    const bridge = inject(BridgeEvents);

    bridge.connect();
    bridge.events
      .pipe(
        filter(({ type }) => type === 'updates.changed'),
        takeUntilDestroyed(inject(DestroyRef)),
      )
      .subscribe(({ payload }) => this.resource.set(payload as UpdatesDto));
  }

  /** Has the service look for updates. */
  check(): Promise<void> {
    return this.ask(this.http.post<UpdatesDto>('/api/updates/check', null));
  }

  /** Has the service download a version. */
  download(version: string): Promise<void> {
    return this.ask(this.http.post<UpdatesDto>('/api/updates/download', { version }));
  }

  /** Stops the download. */
  cancel(): Promise<void> {
    return this.ask(this.http.delete<UpdatesDto>('/api/updates/download'));
  }

  /** Has the service run the setup of the version that is here, which closes this window. */
  install(version: string): Promise<void> {
    return this.ask(this.http.post<UpdatesDto>('/api/updates/install', { version }));
  }

  /** The event may have been quicker than the answer, and then it knows more. */
  private async ask(request: Observable<UpdatesDto>): Promise<void> {
    const before = this.current();

    try {
      const now = await firstValueFrom(request);

      if (this.current() === before) {
        this.resource.set(now);
      }
    } catch {
      // The reason is in the status bar, as that of every request that failed.
    }
  }
}
