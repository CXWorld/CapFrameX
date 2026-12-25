import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { OverlayStateName } from '../../data-access/overlay-contracts';
import { Chip } from '../../ui/chip/chip';
import { OverlayStore } from './overlay-store';

/** The states in words, and whether something is right, pending or wrong. */
const STATES: Readonly<Record<OverlayStateName, { readonly label: string; readonly tone: 'good' | 'idle' | 'warn' | 'bad' }>> = {
  off: { label: 'No overlay is active', tone: 'idle' },
  waiting: { label: 'Waiting for a game', tone: 'idle' },
  unreachable: { label: 'Not in the game', tone: 'warn' },
  drawing: { label: 'Drawing', tone: 'good' },
  hidden: { label: 'Hidden', tone: 'idle' },
  rejected: { label: 'Design refused', tone: 'bad' },
  failed: { label: 'Cannot draw', tone: 'bad' },
};

/** The ways into a game (`OverlayDeliveryPaths` of the service). */
const PATHS: Readonly<Record<string, string>> = { vulkanLayer: 'Vulkan layer', hook: 'DXGI hook', hookFree: 'Window above the game', rtss: 'RTSS' };

/**
 * What became of the overlay in the game: in which, how it gets there, how large the game's
 * picture is, and the service's reason where it does not.
 *
 * About the active design, which need not be the one looked at; then it names it and leads there.
 */
@Component({
  selector: 'cx-overlay-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Chip],
  host: { class: 'cx-overlay-status' },
  template: `
    @if (store.state(); as state) {
      @if (!state.available) {
        <cx-chip class="warn"><i aria-hidden="true"></i>Not available on this PC</cx-chip>
        <span class="detail">{{ state.unavailableReason ?? 'This service cannot show an overlay.' }}</span>
      } @else {
        <cx-chip [class]="shown().tone" role="status"><i aria-hidden="true"></i>{{ shown().label }}</cx-chip>
        @if (state.targetProcessName; as game) {
          <cx-chip>{{ game }}</cx-chip>
        }
        @if (path(); as path) {
          <cx-chip>{{ path }}</cx-chip>
        }
        @if (state.width && state.height) {
          <cx-chip>{{ state.width }} × {{ state.height }}</cx-chip>
        }
        @if (detail(); as detail) {
          <span class="detail">{{ detail }}</span>
        }
        @if (state.warning; as warning) {
          <span class="detail caution" role="note">{{ warning }}</span>
        }
        @if (state.profileId && !store.selectedIsActive()) {
          <span class="detail">
            Active is
            <button type="button" class="link" (click)="store.choose(state.profileId)">{{ state.profileName }}</button>
          </span>
        }
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-2) var(--cx-space-3);
      min-height: 24px;
    }

    cx-chip {
      gap: var(--cx-space-2);
    }

    i {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: var(--cx-text-faint);
    }

    .good i {
      background: var(--cx-good);
    }

    .warn i {
      background: var(--cx-warn);
    }

    .bad i {
      background: var(--cx-alert);
    }

    .detail {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      line-height: 1.4;
    }

    .caution {
      color: var(--cx-warn);
    }

    .link {
      padding: 0;
      border: 0;
      background: none;
      color: var(--cx-text-accent);
      font: inherit;
      font-weight: var(--cx-weight-medium);
      cursor: pointer;
    }

    .link:hover {
      text-decoration: underline;
    }
  `,
})
export class OverlayStatus {
  protected readonly store = inject(OverlayStore);

  protected readonly shown = computed(() => {
    const state = this.store.state();

    // With a design it is the setting that says so.
    return state?.state === 'off' && state.profileId ? { label: 'Switched off', tone: 'idle' } : (STATES[state?.state ?? 'off'] ?? STATES.waiting);
  });

  protected readonly path = computed(() => {
    const path = this.store.state()?.deliveryPath;

    return path ? (PATHS[path] ?? path) : null;
  });

  /** The service's words, unless the chip has said the same. */
  protected readonly detail = computed(() => {
    const state = this.store.state();

    return state?.state === 'waiting' && state.detail === 'No game is presenting.' ? 'Start one, and the overlay appears in it.' : (state?.detail ?? null);
  });
}
