import { Injectable, Injector, computed, effect, inject, untracked } from '@angular/core';

import { AppSettings } from '../../core/settings/app-settings';

/**
 * Whether this is the first start, and the page for it (`WelcomeDialog`) if it is.
 *
 * The service says so (`settings.welcome.answered`), not the page: the user may open another window, or another desktop's first
 * start may be somebody's hundredth here. A service from before the page does not say it, and then nobody is asked.
 *
 * The dialog is a chunk of its own. Everybody needs these few lines at every start, and the dialog once.
 */
@Injectable({ providedIn: 'root' })
export class Welcome {
  private readonly settings = inject(AppSettings);
  private readonly injector = inject(Injector);

  /** Whether the user still has to be asked. */
  readonly due = computed(() => this.settings.settings()?.welcome?.answered === false);

  private opened = false;

  constructor() {
    effect(() => {
      if (this.due()) {
        untracked(() => void this.open());
      }
    });
  }

  private async open(): Promise<void> {
    if (this.opened) {
      return;
    }

    this.opened = true;

    try {
      const { openWelcome } = await import('./welcome-dialog');

      // Answered in another window while the chunk was on its way.
      if (this.due()) {
        openWelcome(this.injector);
      }
    } catch {
      // Without the chunk the application is what it always was, and the next start asks.
    }
  }
}
