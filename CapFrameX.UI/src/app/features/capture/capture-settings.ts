import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { CaptureSettingsPatch } from '../../data-access/capture-contracts';
import { Icon } from '../../ui/icon/icon';
import { Switch } from '../../ui/switch/switch';
import { numberIn } from '../settings/settings-fields';
import { CaptureStore } from './capture-store';

/**
 * The capture settings of CapFrameX 1.x: hotkey, capture time, start delay, hotkey sound, and the
 * switches for the overlay, the sensor log and the aggregation.
 *
 * A field is sent when it is left or Enter is pressed, and the service checks it: a hotkey nobody
 * can press is refused with the reason, and the field goes back to what is stored. The compact
 * capture window shows the first three fields only (`variant="compact"`).
 */
@Component({
  selector: 'cx-capture-settings',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Switch],
  host: { class: 'cx-capture-settings', '[class.compact]': 'variant() === "compact"' },
  template: `
    @if (variant() === 'card') {
      <div class="card-h">
        <cx-icon name="adjustments-horizontal" [size]="15" />
        <h4>Capture settings</h4>
      </div>
    }

    @if (store.settings(); as settings) {
      <div class="fields">
        <label class="field" [class.order-last]="variant() === 'compact'">
          <span [attr.title]="hotkeyNote()">Hotkey</span>
          <span class="input">
            <cx-icon name="keyboard" [size]="14" />
            <input
              type="text"
              aria-label="Capture hotkey"
              [value]="settings.hotkey"
              (change)="send({ hotkey: $any($event.target).value }, $event)"
              (keydown.enter)="$any($event.target).blur()"
            />
          </span>
        </label>
        <label class="field">
          <span>Capture time</span>
          <span class="input">
            <input
              type="number"
              min="0"
              step="1"
              aria-label="Capture time in seconds, 0 records until stopped"
              [value]="settings.captureTimeSeconds"
              (change)="sendNumber('captureTimeSeconds', $event)"
              (keydown.enter)="$any($event.target).blur()"
            />
            <span class="end">s</span>
          </span>
        </label>
        <label class="field">
          <span>Start delay</span>
          <span class="input">
            <input
              type="number"
              min="0"
              step="1"
              aria-label="Start delay in seconds"
              [value]="settings.startDelaySeconds"
              (change)="sendNumber('startDelaySeconds', $event)"
              (keydown.enter)="$any($event.target).blur()"
            />
            <span class="end">s</span>
          </span>
        </label>
        @if (variant() === 'card') {
          <label class="field wide" [attr.title]="soundReason()">
            <span>Hotkey sound</span>
            <span class="input sound" [class.off]="soundReason() !== null">
              <select
                aria-label="Hotkey sound"
                [disabled]="soundReason() !== null"
                [value]="settings.hotkeySound"
                (change)="send({ hotkeySound: $any($event.target).value }, $event)"
              >
                <option value="none">None</option>
                <option value="sound">Sound</option>
                <option value="voice">Voice</option>
              </select>
              <input
                type="range"
                min="0"
                max="100"
                aria-label="Hotkey sound volume"
                [disabled]="settings.hotkeySound === 'none' || soundReason() !== null"
                [value]="settings.hotkeySoundVolume"
                (change)="sendNumber('hotkeySoundVolume', $event)"
              />
              <span class="end">{{ settings.hotkeySoundVolume }}</span>
            </span>
          </label>
        }
      </div>

      @if (variant() === 'card') {
        <div class="options">
          <span class="option">
            <cx-switch
              label="Hide overlay while capturing"
              [checked]="settings.hideOverlayWhileCapturing"
              (checkedChange)="send({ hideOverlayWhileCapturing: $event })"
            />
            Hide overlay while capturing
          </span>
          <span class="option">
            <cx-switch label="Log sensors" [checked]="settings.logSensors" (checkedChange)="send({ logSensors: $event })" />
            Log sensors
          </span>
          <span class="option">
            <cx-switch
              label="Save aggregated result only"
              [checked]="settings.saveAggregationOnly"
              [disabled]="!settings.aggregate"
              (checkedChange)="send({ saveAggregationOnly: $event })"
            />
            Save aggregated result only
          </span>
        </div>
      }
    } @else {
      <p class="faint">Asking the service…</p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
      container-type: inline-size;
    }

    :host(.compact) {
      padding: 0;
      border: 0;
      background: none;
      box-shadow: none;
    }

    .card-h {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h4 {
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .fields {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr)) 1.6fr;
      gap: var(--cx-space-5);
    }

    :host(.compact) .fields {
      grid-template-columns: repeat(3, minmax(0, 1fr));
    }

    /*
     * A narrow card - a narrow window, a wide list - cannot hold four fields in a row without
     * cutting their values off. The sound takes a row of its own first, then the three fields
     * become two columns. Asked of the card, whose width is what the fields have.
     */
    @container (max-width: 500px) {
      :host(:not(.compact)) .fields {
        grid-template-columns: repeat(3, minmax(0, 1fr));
      }

      :host(:not(.compact)) .wide {
        grid-column: 1 / -1;
      }
    }

    @container (max-width: 340px) {
      :host(:not(.compact)) .fields {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }

    .order-last {
      order: 3;
    }

    .field {
      display: flex;
      flex-direction: column;
      gap: 5px;
      min-width: 0;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .input {
      display: flex;
      align-items: center;
      gap: var(--cx-space-2);
      height: var(--cx-field-height);
      padding: 0 var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text-muted);
    }

    .input:focus-within {
      border-color: var(--cx-line-accent);
    }

    .input input,
    .input select {
      flex: 1;
      min-width: 0;
      height: 100%;
      padding: 0;
      border: 0;
      background: transparent;
      color: var(--cx-text);
      outline: 0;
    }

    .input select {
      flex: none;
      cursor: pointer;
    }

    .input input[type='range'] {
      accent-color: var(--cx-accent);
      cursor: pointer;
    }

    .input.off {
      opacity: 0.55;
    }

    .end {
      flex: none;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .options {
      display: flex;
      flex-wrap: wrap;
      gap: var(--cx-space-3) var(--cx-space-6);
    }

    .option {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-3);
      font-size: var(--cx-text-12);
    }

    .faint {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }
  `,
})
export class CaptureSettings {
  protected readonly store = inject(CaptureStore);

  private readonly capabilities = inject(Capabilities);

  /** Where the game gets a pressed hotkey too (Linux), the service's word on it; nothing elsewhere. */
  protected readonly hotkeyNote = computed(() => this.capabilities.find('hotkeys.reachTheGame')?.reason ?? null);

  /**
   * Why the service plays no sound, in its words; nothing where it does, or while it has not said.
   * A press then still captures, it just makes no noise.
   */
  protected readonly soundReason = computed(() => {
    const capability = this.capabilities.find('capture.sound');

    return capability && capability.state !== 'available' ? (capability.reason ?? 'This service plays no sounds.') : null;
  });

  /** The whole card (the capture view), or the three fields of the compact window. */
  readonly variant = input<'card' | 'compact'>('card');

  /** Sends a change; on a refusal the field shows the stored value again. */
  protected async send(patch: CaptureSettingsPatch, event?: Event): Promise<void> {
    await this.store.saveSettings(patch);

    if (this.store.problem() && event?.target instanceof HTMLInputElement) {
      const settings = this.store.settings();
      const key = Object.keys(patch)[0] as keyof CaptureSettingsPatch;

      if (settings && key in settings) {
        event.target.value = String(settings[key]);
      }
    }
  }

  /** Sends a number. A field left empty shows the stored value again: 0 would record until stopped, or drop the delay. */
  protected async sendNumber(field: 'captureTimeSeconds' | 'startDelaySeconds' | 'hotkeySoundVolume', event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const value = numberIn(input);

    if (value === null) {
      input.value = String(this.store.settings()?.[field] ?? '');

      return;
    }

    await this.send({ [field]: value }, event);
  }
}
