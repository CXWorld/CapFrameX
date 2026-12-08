import { Injectable, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { filter, map } from 'rxjs';

import { CapabilityDto } from '../../data-access/contracts';
import { Capabilities } from '../service/capabilities';
import { AppMode } from './app-mode';
import { RAIL_ITEMS, RailItem } from './rail-items';

/** A rail entry as it is shown: whether it can be opened, and why not. */
export interface RailEntry {
  readonly item: RailItem;

  /** Whether it can be opened now. */
  readonly available: boolean;

  /** Why it cannot, in the service's words where it gave any; null where it can. */
  readonly reason: string | null;

  /** Its place in the rail, counted from one: the digit of its `Ctrl` shortcut, up to nine. */
  readonly position: number;
}

/** What the rail says while the service has not said what it can do. */
export const WAITING_FOR_SERVICE = 'Waiting for the service.';

/** What it says about a capability the service never named. */
export const NOT_OFFERED = 'The service does not offer this.';

/**
 * Which rail entries there are and which of them can be opened.
 *
 * Kept apart from the rail component because the shortcuts outlive it: `Ctrl+1..9` open the
 * entries of the app mode also where the compact layout draws no rail at all, and the compact
 * header's menu lists them.
 *
 * An entry whose capability is not available stays visible and says why (UI plan 6.3). While the
 * service has not answered, such an entry waits rather than guessing: whether this machine can
 * capture is the service's to say, not the platform's.
 */
@Injectable({ providedIn: 'root' })
export class RailState {
  private readonly capabilities = inject(Capabilities);
  private readonly router = inject(Router);
  private readonly mode = inject(AppMode);

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  /** The entries the app mode shows, in the order of the rail. */
  readonly entries = computed<readonly RailEntry[]>(() => {
    const shown = this.mode.profile().railItems;

    return RAIL_ITEMS.filter((item) => shown.includes(item.path)).map((item, index) => this.entry(item, index + 1));
  });

  /** The entry of the open view, if the open view is one. */
  readonly active = computed(() => {
    const path = this.url().split(/[?#]/)[0];

    return this.entries().find((entry) => path === entry.item.path || path.startsWith(entry.item.path + '/')) ?? null;
  });

  /**
   * Opens the entry at that place, counting from one, as `Ctrl` and that digit do.
   *
   * Returns whether it did: an entry that is not available, or a place with no entry, opens
   * nothing.
   */
  open(position: number): boolean {
    const entry = this.entries().find((candidate) => candidate.position === position);

    if (!entry?.available) {
      return false;
    }

    void this.router.navigateByUrl(entry.item.path);

    return true;
  }

  private entry(item: RailItem, position: number): RailEntry {
    if (!item.capability) {
      return { item, position, available: true, reason: null };
    }

    if (!this.capabilities.known()) {
      return { item, position, available: false, reason: WAITING_FOR_SERVICE };
    }

    const capability = this.capabilities.find(item.capability);

    if (capability?.state === 'available') {
      return { item, position, available: true, reason: null };
    }

    return { item, position, available: false, reason: describe(capability) };
  }
}

/** Why a capability cannot be used, as the rail says it. */
function describe(capability: CapabilityDto | undefined): string {
  if (!capability) {
    return NOT_OFFERED;
  }

  if (capability.reason) {
    return capability.reason;
  }

  // The service gave no reason; its state is all there is to say.
  return capability.state === 'planned' ? 'Not available yet.' : 'Not available on this system.';
}
