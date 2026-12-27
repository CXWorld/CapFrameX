import { httpResource } from '@angular/common/http';
import { Injectable, Injector, computed, effect, inject, untracked } from '@angular/core';

import { silently } from '../../core/http/silent';
import { AppSettings } from '../../core/settings/app-settings';
import { CrashReportDto } from '../../data-access/crash-report';
import { Welcome } from '../welcome/welcome';

/**
 * Whether CapFrameX ended with an error the last time, and the question what becomes of the report (`CrashReportDialog`) if it did.
 *
 * Asked once for a window, after the page of the first start where that is due. The dialog is a chunk of its own, as few ever see it.
 */
@Injectable({ providedIn: 'root' })
export class CrashReport {
  private readonly settings = inject(AppSettings);
  private readonly welcome = inject(Welcome);
  private readonly injector = inject(Injector);

  // Silent: a service from before there were reports has none, and nobody needs to hear of that.
  private readonly resource = httpResource<CrashReportDto>(() => ({ url: '/api/crash-report', context: silently() }));

  /** The report that waits for an answer, once it can be asked for one. */
  readonly due = computed(() =>
    this.settings.settings() && !this.welcome.due() && this.resource.hasValue() ? (this.resource.value() ?? null) : null,
  );

  private opened = false;

  constructor() {
    effect(() => {
      const report = this.due();

      if (report) {
        untracked(() => void this.open(report));
      }
    });
  }

  private async open(report: CrashReportDto): Promise<void> {
    if (this.opened) {
      return;
    }

    this.opened = true;

    try {
      const { openCrashReport } = await import('./crash-report-dialog');

      openCrashReport(this.injector, report);
    } catch {
      // The report stays, and the next start asks.
    }
  }
}
