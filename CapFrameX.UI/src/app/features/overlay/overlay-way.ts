import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { OverlayDeliveryName, OverlaySettingsPatch } from '../../data-access/overlay-contracts';
import { Segmented } from '../../ui/segmented/segmented';
import { OverlayStore } from './overlay-store';

const LABELS: Readonly<Record<OverlayDeliveryName, string>> = { inGame: 'In the game', hookFree: 'Window above', rtss: 'RTSS', off: 'Off' };

/**
 * Where the overlay is drawn: in the game, in a window above it, by RTSS, or not at all. A choice the service offers for this PC, so a way it does
 * not have is not there to choose. It holds for a game that runs at once.
 */
@Component({
  selector: 'cx-overlay-way',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Segmented],
  host: { class: 'cx-overlay-way' },
  template: `
    <h4>Where it is drawn</h4>
    <cx-segmented [stretch]="true" label="Where the overlay is drawn" [options]="options()" [selected]="store.delivery()" (selectedChange)="choose({ delivery: $any($event) })" />
    <p>{{ about() }}</p>

    @if (displays(); as displays) {
      <label>
        <span>Display for the window</span>
        <select #display (change)="choose({ display: display.value }, display)">
          @for (option of displays; track option.id) {
            <option [value]="option.id" [selected]="option.id === (store.placement().display ?? '')">{{ option.label }}</option>
          }
        </select>
      </label>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    p,
    label {
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    p {
      line-height: 1.45;
    }

    label {
      display: flex;
      flex-direction: column;
      gap: 4px;
      min-width: 0;
    }

    select {
      width: 100%;
    }
  `,
})
export class OverlayWay {
  protected readonly store = inject(OverlayStore);

  protected readonly options = computed(() => (this.store.ways()?.deliveries ?? []).map((id) => ({ id, label: LABELS[id] ?? id })));

  private readonly hasWindow = computed(() => this.store.ways()?.deliveries.includes('hookFree') === true);

  /** What the choice comes to. */
  protected readonly about = computed(() => {
    switch (this.store.delivery()) {
      case 'hookFree':
        return 'Nothing of CapFrameX goes into the game. What only the game can tell, such as its upscaler, stays empty.';
      case 'rtss':
        return 'RTSS shows the readings and charts of the design as rows of text, like the preview. Pictures and the backgrounds of the design are left out. The font and what lies behind the text are those set in RTSS.';
      case 'off':
        return 'No overlay in any game. The active design stays chosen.';
      default:
        return this.hasWindow()
          ? 'The game draws it. Games with an anti-cheat that forbids it and games with Direct3D 9 get the window instead.'
          : 'The game draws it.';
    }
  });

  /** The displays to choose from; null where there is no choice. */
  protected readonly displays = computed(() => {
    const displays = this.store.ways()?.displays ?? [];
    const chosen = this.store.placement().display;
    const gone = chosen !== null && !displays.some((display) => display.id === chosen);

    if (!this.hasWindow() || this.store.delivery() === 'off' || this.store.delivery() === 'rtss' || (displays.length < 2 && chosen === null)) {
      return null;
    }

    return [
      { id: '', label: 'The one the game is on' },
      ...displays.map(({ id, name, width, height, primary }) => ({ id, label: `${name} - ${width} × ${height}${primary ? ' (primary)' : ''}` })),
      ...(gone ? [{ id: chosen, label: `${chosen.replace(/^[^\w]+/, '')} - not connected` }] : []),
    ];
  });

  /** Changes a setting; one the service refuses stays as it is, and the error surface says why. */
  protected async choose(patch: OverlaySettingsPatch, display?: HTMLSelectElement): Promise<void> {
    try {
      await this.store.place(patch);
    } catch {
      // Said already.
      if (display) {
        display.value = this.store.placement().display ?? '';
      }
    }
  }
}
