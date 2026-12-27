import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { silently } from '../../core/http/silent';
import { relatedMetricChoices, runMetricChoices } from '../../core/metrics/run-metrics';
import { Capabilities } from '../../core/service/capabilities';
import { MetricInfoDto } from '../../data-access/analysis-contracts';
import { CaptureSettingsDto, CaptureSettingsPatch } from '../../data-access/capture-contracts';
import { Card } from '../../ui/card/card';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { Switch } from '../../ui/switch/switch';
import { SETTINGS_FIELD_STYLES, sendNumber, sendText } from './settings-fields';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/** The capture settings this page edits as numbers. */
type NumberField = 'captureTimeSeconds' | 'startDelaySeconds' | 'hotkeySoundVolume' | 'historyRuns' | 'outlierPercentage';

/** The capture settings this page edits as text. */
type TextField = 'hotkey' | 'resetHistoryHotkey' | 'hotkeySound' | 'secondMetric' | 'thirdMetric';

const SOUNDS: readonly { readonly id: CaptureSettingsDto['hotkeySound']; readonly label: string }[] = [
  { id: 'none', label: 'None' },
  { id: 'sound', label: 'Sound' },
  { id: 'voice', label: 'Voice' },
];

/** What happens to a run that is an outlier, in the words of what the user then sees. */
const HANDLINGS: readonly SegmentedOption[] = [
  { id: 'replace', label: 'Capture again' },
  { id: 'ignore', label: 'Mark only' },
];

/**
 * Capture: everything the service keeps about capturing.
 *
 * The capture view shows the settings a benchmark session changes between runs - the hotkey, the
 * times, the sound and three switches. The rest is set once and is here: the second hotkey, how
 * many runs make a history and what they are measured by, and what an outlier is and what becomes
 * of it. Both write the same section of the settings, so a change in one shows in the other.
 *
 * A hotkey is typed as text and checked by the service, which knows the keys of its platform; one
 * nobody can press is refused with the reason.
 */
@Component({
  selector: 'cx-capture-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Segmented, SettingRow, SettingsPageHeader, Switch],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="capture" [canReset]="!!store.defaults()?.capture" [resettable]="!!capture()" (resetPage)="reset()" />

    @if (capture(); as capture) {
      @if (unavailable(); as reason) {
        <p class="missing" role="note">{{ reason }} The settings are kept for when it can.</p>
      }

      <div class="cards">
        <cx-card heading="Hotkeys">
          <cx-setting-row name="Start and stop" [hint]="hotkeyHint()">
            <input
              class="key"
              type="text"
              spellcheck="false"
              aria-label="Capture hotkey"
              [value]="capture.hotkey"
              (change)="saveText('hotkey', $event)"
              (keydown.enter)="$any($event.target).blur()"
            />
          </cx-setting-row>
          <cx-setting-row name="Reset the run history" hint="Empties the history, so the next capture is its first run.">
            <input
              class="key"
              type="text"
              spellcheck="false"
              aria-label="Reset history hotkey"
              [value]="capture.resetHistoryHotkey"
              (change)="saveText('resetHistoryHotkey', $event)"
              (keydown.enter)="$any($event.target).blur()"
            />
          </cx-setting-row>
          <cx-setting-row name="Sound" [hint]="soundReason() ?? 'What a press of a hotkey sounds like.'">
            <select
              aria-label="Hotkey sound"
              [disabled]="soundReason() !== null"
              [value]="capture.hotkeySound"
              (change)="saveText('hotkeySound', $event)"
            >
              @for (sound of sounds; track sound.id) {
                <option [value]="sound.id" [selected]="sound.id === capture.hotkeySound">{{ sound.label }}</option>
              }
            </select>
          </cx-setting-row>
          <cx-setting-row name="Volume" hint="Of that sound, 0 to 100.">
            <input
              type="number"
              min="0"
              max="100"
              step="5"
              aria-label="Hotkey sound volume"
              [disabled]="capture.hotkeySound === 'none' || soundReason() !== null"
              [value]="capture.hotkeySoundVolume"
              (change)="saveNumber('hotkeySoundVolume', $event)"
            />
            <span class="unit">%</span>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Recording">
          <cx-setting-row name="Capture time" hint="How long a capture records. 0 records until it is stopped.">
            <input
              type="number"
              min="0"
              max="3600"
              step="1"
              aria-label="Capture time"
              [value]="capture.captureTimeSeconds"
              (change)="saveNumber('captureTimeSeconds', $event)"
            />
            <span class="unit">s</span>
          </cx-setting-row>
          <cx-setting-row name="Start delay" hint="How long a capture waits after it was asked for.">
            <input
              type="number"
              min="0"
              max="600"
              step="1"
              aria-label="Start delay"
              [value]="capture.startDelaySeconds"
              (change)="saveNumber('startDelaySeconds', $event)"
            />
            <span class="unit">s</span>
          </cx-setting-row>
          <cx-setting-row name="Hide the overlay while capturing" hint="It comes back when the capture ends.">
            <cx-switch
              label="Hide the overlay while capturing"
              [checked]="capture.hideOverlayWhileCapturing"
              (checkedChange)="save({ hideOverlayWhileCapturing: $event })"
            />
          </cx-setting-row>
          <cx-setting-row name="Log sensors" hint="Sensor values are recorded with the frames. Which ones is under Sensors.">
            <cx-switch label="Log sensors" [checked]="capture.logSensors" (checkedChange)="save({ logSensors: $event })" />
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Run history">
          <cx-setting-row name="Keep runs in the history" hint="Every capture of a session is a run in the capture view's table.">
            <cx-switch
              label="Keep runs in the history"
              [checked]="capture.useRunHistory"
              (checkedChange)="save({ useRunHistory: $event })"
            />
          </cx-setting-row>
          <cx-setting-row name="Runs" hint="How many runs make a complete history, 1 to 20.">
            <input
              type="number"
              min="1"
              max="20"
              step="1"
              aria-label="Runs of a history"
              [value]="capture.historyRuns"
              (change)="saveNumber('historyRuns', $event)"
            />
          </cx-setting-row>
          <cx-setting-row name="Second metric" hint="Beside the average of every run.">
            <select aria-label="Second metric of the run history" (change)="saveText('secondMetric', $event)">
              @for (choice of metrics(); track choice.key) {
                <option [value]="choice.key" [selected]="choice.key === capture.secondMetric">{{ choice.name }}</option>
              }
            </select>
          </cx-setting-row>
          <cx-setting-row name="Third metric">
            <select aria-label="Third metric of the run history" (change)="saveText('thirdMetric', $event)">
              @for (choice of metrics(); track choice.key) {
                <option [value]="choice.key" [selected]="choice.key === capture.thirdMetric">{{ choice.name }}</option>
              }
            </select>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Outliers and aggregation">
          <cx-setting-row name="An outlier lies beyond" hint="How far from the median of the runs a run may lie.">
            <input
              type="number"
              min="1"
              max="100"
              step="1"
              aria-label="Outlier percentage of the run history"
              [value]="capture.outlierPercentage"
              (change)="saveNumber('outlierPercentage', $event)"
            />
            <span class="unit">%</span>
          </cx-setting-row>
          <cx-setting-row name="Measured on" hint="Which of the three metrics the runs are compared by.">
            <cx-segmented
              [options]="related()"
              [selected]="capture.relatedMetric"
              label="Outliers of the run history are measured on"
              (selectedChange)="save({ relatedMetric: asRelated($event) })"
            />
          </cx-setting-row>
          <cx-setting-row name="An outlier is" hint="Captured again in its place, or kept and marked.">
            <cx-segmented
              [options]="handlings"
              [selected]="capture.outlierHandling"
              label="What becomes of an outlier"
              (selectedChange)="save({ outlierHandling: asHandling($event) })"
            />
          </cx-setting-row>
          <cx-setting-row name="Aggregate the runs" hint="A complete history is joined into one record.">
            <cx-switch label="Aggregate the runs" [checked]="capture.aggregate" (checkedChange)="save({ aggregate: $event })" />
          </cx-setting-row>
          <cx-setting-row name="Save the aggregated record only" hint="The runs themselves are not saved.">
            <cx-switch
              label="Save the aggregated record only"
              [checked]="capture.saveAggregationOnly"
              [disabled]="!capture.aggregate"
              (checkedChange)="save({ saveAggregationOnly: $event })"
            />
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Programs that are no games">
          <cx-setting-row
            name="Keep their list up to date"
            hint="Launchers, browsers and the like are ignored. Their list is fetched from CapFrameX' server once a day; your own changes stay."
          >
            <cx-switch
              label="Keep the list of ignored programs up to date"
              [checked]="capture.updateIgnoreList"
              (checkedChange)="save({ updateIgnoreList: $event })"
            />
          </cx-setting-row>
          <cx-setting-row
            name="Suggest my changes"
            hint="When you ignore a program or no longer do, its name is sent to CapFrameX, and nothing else. It helps to keep the list."
          >
            <cx-switch
              label="Suggest my changes to the list"
              [checked]="capture.suggestIgnored"
              (checkedChange)="save({ suggestIgnored: $event })"
            />
          </cx-setting-row>
        </cx-card>
      </div>
    } @else if (store.settings()) {
      <p class="missing">{{ unavailable() ?? 'This service has no capture settings.' }}</p>
    }
  `,
  styles: [SETTINGS_PAGE_STYLES, SETTINGS_FIELD_STYLES],
})
export class CapturePage {
  protected readonly store = inject(SettingsStore);
  protected readonly sounds = SOUNDS;
  protected readonly handlings = HANDLINGS;

  private readonly capabilities = inject(Capabilities);

  // Silent: without the list the pickers still show what is chosen.
  private readonly catalog = httpResource<MetricInfoDto[]>(() => ({ url: '/api/analysis/metrics', context: silently() }));

  /** The capture section, or nothing from a service that has none. */
  protected readonly capture = computed(() => this.store.settings()?.capture ?? null);

  /** Why this service cannot capture, in its words; nothing where it can or has not said. */
  protected readonly unavailable = computed(() => this.capabilities.reason('capture'));

  /**
   * What the hotkey field says. Where the game gets a pressed hotkey too (Linux), the service says so,
   * and that is what counts: a game may do something with the key itself.
   */
  protected readonly hotkeyHint = computed(
    () =>
      this.capabilities.find('hotkeys.reachTheGame')?.reason ?? 'A key, with Ctrl, Alt or Shift in front if wanted: F11, Ctrl+F11.',
  );

  /** Why it plays no sound, in its words; nothing where it does or has not said. */
  protected readonly soundReason = computed(() => {
    const capability = this.capabilities.find('capture.sound');

    return capability && capability.state !== 'available' ? (capability.reason ?? 'This service plays no sounds.') : null;
  });

  protected readonly metrics = computed(() => {
    const capture = this.capture();

    return runMetricChoices(this.catalog.hasValue() ? this.catalog.value() : [], capture ? [capture.secondMetric, capture.thirdMetric] : []);
  });

  protected readonly related = computed<SegmentedOption[]>(() => {
    const capture = this.capture();

    return relatedMetricChoices(capture?.secondMetric ?? 'none', capture?.thirdMetric ?? 'none');
  });

  protected save(patch: CaptureSettingsPatch): void {
    void this.store.save({ capture: patch }).catch(() => undefined);
  }

  protected saveNumber(field: NumberField, event: Event): Promise<void> {
    return sendNumber(event, this.capture()?.[field], (value) => this.store.save({ capture: { [field]: value } }));
  }

  protected saveText(field: TextField, event: Event): Promise<void> {
    return sendText(event, this.capture()?.[field], (value) => this.store.save({ capture: { [field]: value } }));
  }

  /** Every capture setting as a fresh installation has it. */
  protected reset(): void {
    const defaults = this.store.defaults()?.capture;

    if (defaults) {
      this.save({ ...defaults });
    }
  }

  protected asRelated(id: string): CaptureSettingsDto['relatedMetric'] {
    return id as CaptureSettingsDto['relatedMetric'];
  }

  protected asHandling(id: string): CaptureSettingsDto['outlierHandling'] {
    return id as CaptureSettingsDto['outlierHandling'];
  }
}
