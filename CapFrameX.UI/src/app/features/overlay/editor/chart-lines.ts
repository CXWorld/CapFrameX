import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { OverlayChartLineDto } from '../../../data-access/overlay-editor-client';
import { Icon } from '../../../ui/icon/icon';
import { TypedValue } from '../typed-value';
import { ColorField } from './color-field';
import { OverlayEditorStore } from './editor-store';
import { CHART_SERIES } from './tile-fields';

const KINDS: Readonly<Record<string, string>> = { value: 'The values', stutter: 'A stutter threshold' };

/** As many as a chart has at most. */
const PLACES = [0, 1, 2, 3];

/**
 * The lines of a chart. One with a single line has none here: it is the chart's own series and colour. What a line can be
 * beside the others the service says.
 */
@Component({
  selector: 'cx-chart-lines',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ColorField, Icon, TypedValue],
  template: `
    @for (line of lines(); track $index; let at = $index) {
      <div class="line" role="group" [attr.aria-label]="'Line ' + (at + 1)">
        <div class="head">
          <select [attr.aria-label]="'Series of line ' + (at + 1)" [disabled]="!store.canEdit()" (change)="choose(at, 'series', $any($event.target))">
            @for (series of line.seriesChoices; track series) {
              <option [value]="series" [selected]="series === line.series">{{ names[series] }}</option>
            }
          </select>
          <button type="button" class="cx-icon-button" [attr.aria-label]="'Remove line ' + (at + 1)" title="Remove this line" [disabled]="!store.canEdit()" (click)="remove(at)">
            <cx-icon name="x" [size]="14" />
          </button>
        </div>
        @if (line.kindChoices.length > 1) {
          <div class="pair">
            <label class="cx-field">
              <span>Draws</span>
              <select [disabled]="!store.canEdit()" (change)="choose(at, 'kind', $any($event.target))">
                @for (kind of line.kindChoices; track kind) {
                  <option [value]="kind" [selected]="kind === line.kind">{{ kinds[kind] }}</option>
                }
              </select>
            </label>
            @if (line.factor !== null) {
              <label class="cx-field" title="A frame counts as a stutter when it takes this many times the average of those around it, as in the analysis">
                <span>× average</span>
                <input #factor="cxTypedValue" type="number" min="1" max="10" step="0.1" [cxTypedValue]="line.factor" [disabled]="!store.canEdit()" (change)="write(at, 'factor', $any($event.target), factor)" (keydown.enter)="$any($event.target).blur()" />
              </label>
            }
          </div>
        }
        <cx-color-field caption="Colour" [value]="line.color" [effective]="line.effective" [palette]="store.document()?.palette ?? []" [disabled]="!store.canEdit()" [save]="savers[at]" />
        <label class="cx-field">
          <span>Name in the legend</span>
          <input #label="cxTypedValue" type="text" maxlength="64" [cxTypedValue]="line.label" [disabled]="!store.canEdit()" (change)="write(at, 'label', $any($event.target), label)" (keydown.enter)="$any($event.target).blur()" />
        </label>
      </div>
    }
    <div class="buttons">
      <button type="button" class="cx-button" [disabled]="!store.canEdit() || !chart()?.canAddLine" (click)="add()">Add a line</button>
      <button type="button" class="cx-button" [disabled]="!store.canEdit() || !chart()?.canAddThreshold" title="Draws the limit above which a frame counts as a stutter" (click)="add('stutter')">Add a threshold</button>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
    }

    .line {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
      padding-bottom: var(--cx-space-4);
      border-bottom: 1px solid var(--cx-line);
    }

    .head {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .head select {
      flex: 1;
    }

    .pair {
      display: grid;
      grid-template-columns: minmax(0, 1fr) 72px;
      gap: var(--cx-space-4);
    }

    input,
    select {
      width: 100%;
      min-width: 0;
      box-sizing: border-box;
    }

    input:disabled,
    select:disabled,
    .cx-icon-button:disabled {
      opacity: 0.55;
    }

    .buttons {
      display: flex;
      gap: var(--cx-space-3);
    }

    .buttons .cx-button {
      flex: 1;
      justify-content: center;
      padding: 0 var(--cx-space-3);
      white-space: nowrap;
    }
  `,
})
export class ChartLines {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly names = CHART_SERIES;
  protected readonly kinds = KINDS;

  protected readonly chart = computed(() => this.store.selected()?.chart ?? null);
  protected readonly lines = computed<readonly OverlayChartLineDto[]>(() => this.chart()?.lines ?? []);

  /** The same functions for good, so the fields are left alone. */
  protected readonly savers = PLACES.map((at) => (color: string | null) => this.change(at, { color }));

  protected add(kind?: 'stutter'): void {
    void this.store.edit([{ op: 'addChartLine', path: this.path(), ...(kind ? { values: { kind } } : {}) }]);
  }

  protected remove(index: number): void {
    void this.store.edit([{ op: 'removeChartLine', path: this.path(), index }]);
  }

  protected async choose(index: number, name: 'series' | 'kind', select: HTMLSelectElement): Promise<void> {
    if (!(await this.change(index, { [name]: select.value }))) {
      select.value = this.lines()[index]?.[name] ?? '';
    }
  }

  protected async write(index: number, name: 'factor' | 'label', input: HTMLInputElement, typed: TypedValue): Promise<void> {
    const value = name === 'label' ? input.value : input.valueAsNumber;

    if ((typeof value === 'number' && !Number.isFinite(value)) || !(await this.change(index, { [name]: value }))) {
      typed.again();
    }
  }

  private change(index: number, values: Readonly<Record<string, unknown>>): Promise<boolean> {
    return this.store.edit([{ op: 'updateChartLine', path: this.path(), index, values }]);
  }

  private path(): string {
    return this.store.selected()!.path;
  }
}
