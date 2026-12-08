import { httpResource } from '@angular/common/http';
import { Injectable, computed, effect, inject, untracked } from '@angular/core';

import { CapabilitiesResponse, CapabilityDto } from '../../data-access/contracts';
import { silently } from '../http/silent';
import { ServiceStatus } from './service-status';

/**
 * What the service can do on this machine, and why not where it cannot.
 *
 * The one place that asks `/api/capabilities`. A rail item, a tab or a control whose capability
 * is not available stays visible and says the service's reason (UI plan 6.3); nothing in the
 * frontend decides by platform what exists.
 *
 * Until the service answered, nothing counts as available and nothing has a reason: a view shows
 * neither a feature that may not exist nor an explanation nobody gave.
 */
@Injectable({ providedIn: 'root' })
export class Capabilities {
  private readonly status = inject(ServiceStatus);

  // Silent: a service that is not there yet is the status bar's news, not an error of this request.
  private readonly response = httpResource<CapabilitiesResponse>(() => ({
    url: '/api/capabilities',
    context: silently(),
  }));

  /** Every capability the service named. */
  readonly all = computed<readonly CapabilityDto[]>(() =>
    this.response.hasValue() ? this.response.value().capabilities : [],
  );

  /** Whether the service answered. */
  readonly known = computed(() => this.response.hasValue());

  constructor() {
    // The frontend may start before the service does. The first question then fails, and nothing
    // would ask again; the service coming online is the moment to.
    effect(() => {
      if (this.status.online()) {
        untracked(() => {
          if (!this.response.hasValue() && !this.response.isLoading()) {
            this.response.reload();
          }
        });
      }
    });
  }

  /** The capability of that id, or nothing while the service has not named it. */
  find(id: string): CapabilityDto | undefined {
    return this.all().find((capability) => capability.id === id);
  }

  /** Whether it can be used. */
  available(id: string): boolean {
    return this.find(id)?.state === 'available';
  }

  /** Why it cannot be used, in the service's words; nothing where it can or the service gave none. */
  reason(id: string): string | null {
    const capability = this.find(id);

    return capability && capability.state !== 'available' ? (capability.reason ?? null) : null;
  }

  /** Asks again: after something changed that the service does not announce, a device plugged in. */
  refresh(): void {
    this.response.reload();
  }
}
