import { HttpClient, httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, firstValueFrom } from 'rxjs';

import { AppSettingsDto, AppSettingsPatch } from '../../data-access/contracts';
import { BridgeEvents } from '../bridge/bridge-events';
import { Skin } from '../host/skin';
import { rereader } from '../reread';
import { Theme, ThemePreference } from '../theme/theme';

/**
 * The user's settings as the service holds them.
 *
 * The service owns them: it validates a patch as a whole and answers with what the settings now
 * are, so nothing here is a copy to reconcile. This lives in the core rather than with the
 * settings view because the shell needs two of them before any view is opened - the theme and
 * whether the interface adapts to the desktop - and a look that only applies once somebody visits
 * the settings is a look that is wrong at every start.
 */
@Injectable({ providedIn: 'root' })
export class AppSettings {
  private readonly http = inject(HttpClient);
  private readonly theme = inject(Theme);
  private readonly skin = inject(Skin);
  private readonly bridge = inject(BridgeEvents);

  private readonly resource = httpResource<AppSettingsDto>(() => '/api/settings');

  /** How many changes are on their way: a switch and a number field may be quicker than the service. */
  private readonly outstanding = signal(0);

  /** Whether a change is on its way to the service. */
  readonly saving = computed(() => this.outstanding() > 0);

  /** The settings as the service last reported them. */
  readonly settings = computed(() => (this.resource.hasValue() ? this.resource.value() : null));

  /** Whether the service draws the L-shape over the frame rate, and not over the frame times. */
  readonly lShapeOfFps = computed(() => this.settings()?.analysis?.lShapeMetric?.toLowerCase() === 'fps');

  /** Whether the first answer is still on its way. */
  readonly loading = this.resource.isLoading;

  constructor() {
    // The stylesheet has to be told what the service says about the look.
    effect(() => {
      const appearance = this.settings()?.appearance;

      if (appearance) {
        untracked(() => {
          this.theme.prefer(appearance.theme as ThemePreference);
          // A service from before the setting existed does not send it; adapting is the default.
          this.skin.setAdapt(appearance.adaptToDesktop ?? true);
        });
      }
    });

    // A change made in another window is announced on the event stream. While one of ours is on its
    // way, its answer may be from before that change.
    const reread = rereader(this.resource, this.saving);

    this.bridge.connect();
    this.bridge.events
      .pipe(
        filter((event) => event.type === 'settings.changed'),
        takeUntilDestroyed(),
      )
      .subscribe(reread);
  }

  /** Sends a patch and keeps what the service answers. */
  async save(patch: AppSettingsPatch): Promise<void> {
    this.outstanding.update((count) => count + 1);

    try {
      // What the service answers is what the settings now are: it validates the patch as a
      // whole, so a value it refused never reaches the form.
      this.resource.set(await firstValueFrom(this.http.patch<AppSettingsDto>('/api/settings', patch)));
    } finally {
      this.outstanding.update((count) => count - 1);
    }
  }
}
