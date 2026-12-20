import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Switch } from '../../../ui/switch/switch';
import { TypedValue } from '../typed-value';
import { OverlayEditorStore } from './editor-store';
import { FontPicker } from './font-picker';
import { INSPECTOR_STYLES } from './inspector-styles';
import { SliderField } from './slider-field';
import { shown } from './tiles';

/** Where a design lies that is as wide as the screen. */
const EDGES = [
  { value: 'anchor', label: 'Where the overlay is put' },
  { value: 'top', label: 'At the top' },
  { value: 'bottom', label: 'At the bottom' },
];

/**
 * What belongs to a design as a whole: its size, how it lies on the screen, what its tiles share, and how they are
 * arranged here.
 */
@Component({
  selector: 'cx-design-inspector',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FontPicker, SliderField, Switch, TypedValue],
  template: `
    @if (store.document(); as document) {
      <section class="card" aria-labelledby="cx-size-heading">
        <h4 id="cx-size-heading">Size</h4>
        <div class="fields">
          <label class="cx-field">
            <span>Width</span>
            <input #width="cxTypedValue" type="number" min="220" max="1600" step="any" [cxTypedValue]="shown(document.ownWidth)" (change)="write('width', $any($event.target), width)" (keydown.enter)="$any($event.target).blur()" />
          </label>
          @if (arranged()) {
            <label class="cx-field">
              <span>Columns</span>
              <select (change)="choose('columns', $any($event.target), document.columns)">
                @for (count of [1, 2, 3, 4]; track count) {
                  <option [value]="count" [selected]="count === document.columns">{{ count }}</option>
                }
              </select>
            </label>
          } @else {
            <label class="cx-field">
              <span>Height</span>
              <input #height="cxTypedValue" type="number" min="64" max="4096" step="any" [cxTypedValue]="shown(document.canvasHeight)" (change)="write('canvasHeight', $any($event.target), height)" (keydown.enter)="$any($event.target).blur()" />
            </label>
          }
        </div>
        @if (!arranged()) {
          <button type="button" class="cx-button" title="As wide as its tiles reach, and with two cells of the grid left below them" (click)="fit()">Fit to its tiles</button>
        }
        <cx-slider-field label="Scale" unit=" %" [minimum]="50" [maximum]="200" [step]="5" [value]="percent(document.scale)" [save]="saveScale" />
        <p class="about">How large the design is made. How large a game shows it is set for all overlays together.</p>
      </section>

      <section class="card" aria-labelledby="cx-look-heading">
        <h4 id="cx-look-heading">Look</h4>
        <div class="cx-field">
          <span>Font</span>
          <cx-font-picker [font]="document.fontFamily" [fonts]="store.fonts()" (picked)="set('fontFamily', $event)" />
        </div>
        <cx-slider-field label="Opacity of the tiles" unit=" %" [minimum]="0" [maximum]="100" [step]="5" [value]="percent(document.tileOpacity)" [save]="saveOpacity" />
        <cx-slider-field label="Roundness of the corners" [minimum]="0" [maximum]="32" [value]="document.radius" [save]="saveRadius" />
        <cx-slider-field label="Padding in the tiles" [minimum]="0" [maximum]="40" [value]="document.padding" [save]="savePadding" />
      </section>

      <section class="card" aria-labelledby="cx-grid-heading">
        <h4 id="cx-grid-heading">Arranging</h4>
        @if (arranged()) {
          <p class="about">This design arranges its tiles itself. Moving one, or the button, gives every tile the place it has now.</p>
          <button type="button" class="cx-button" (click)="settle()">Give the tiles places</button>
        }
        <cx-slider-field label="Space between tiles" [minimum]="0" [maximum]="40" [value]="document.gap" [save]="saveGap" />
        @if (!arranged()) {
          <p class="about">Beside another tile a moved one is caught at this distance. Those that have a place keep it.</p>
        }
        <span class="option">
          <cx-switch label="Snap to tiles" [(checked)]="store.snapToTiles" />
          <span>
            Snap to tiles
            <span class="hint">Edges, centres and equal distances. Hold Alt to place freely.</span>
          </span>
        </span>
        <span class="option">
          <cx-switch label="Snap to grid" [checked]="document.snapToGrid" (checkedChange)="set('snapToGrid', $event)" />
          Snap to grid
        </span>
        <span class="option">
          <cx-switch label="Show grid" [checked]="document.showGrid" (checkedChange)="set('showGrid', $event)" />
          Show grid
        </span>
        <div class="fields">
          <label class="cx-field">
            <span>Cell of the grid</span>
            <input #cell="cxTypedValue" type="number" min="1" max="128" [cxTypedValue]="document.gridSize" (change)="write('gridSize', $any($event.target), cell)" (keydown.enter)="$any($event.target).blur()" />
          </label>
        </div>
      </section>

      <section class="card" aria-labelledby="cx-screen-heading">
        <h4 id="cx-screen-heading">On the screen</h4>
        <span class="option">
          <cx-switch label="As wide as the screen" [checked]="document.fullWidth" (checkedChange)="set('fullWidth', $event)" />
          <span>
            As wide as the screen
            <span class="hint">The game stretches the tiles between its margins; their heights and texts stay. Here the design has its own width.</span>
          </span>
        </span>
        @if (document.fullWidth) {
          <label class="cx-field">
            <span>Lies</span>
            <select (change)="choose('edge', $any($event.target), document.edge)">
              @for (edge of edges; track edge.value) {
                <option [value]="edge.value" [selected]="edge.value === document.edge">{{ edge.label }}</option>
              }
            </select>
          </label>
        }
        <span class="option">
          <cx-switch label="Spare an OLED screen" [checked]="document.pixelShiftEnabled" (checkedChange)="set('pixelShiftEnabled', $event)" />
          <span>
            Spare an OLED screen
            <span class="hint">Moves the overlay by a pixel now and then. CapFrameX 1.9 does so with this design; this version only keeps the setting so far.</span>
          </span>
        </span>
        @if (document.pixelShiftEnabled) {
          <div class="fields">
            <label class="cx-field">
              <span>Every, seconds</span>
              <input #interval="cxTypedValue" type="number" min="10" max="3600" [cxTypedValue]="document.pixelShiftInterval" (change)="write('pixelShiftInterval', $any($event.target), interval)" (keydown.enter)="$any($event.target).blur()" />
            </label>
            <label class="cx-field">
              <span>At most, pixels</span>
              <input #radius="cxTypedValue" type="number" min="1" max="32" [cxTypedValue]="document.pixelShiftRadius" (change)="write('pixelShiftRadius', $any($event.target), radius)" (keydown.enter)="$any($event.target).blur()" />
            </label>
          </div>
        }
      </section>
    }
  `,
  styles: [
    INSPECTOR_STYLES,
    `
      :host {
        display: contents;
      }
    `,
  ],
})
export class DesignInspector {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly edges = EDGES;
  protected readonly shown = shown;
  protected readonly percent = (part: number) => Math.round(part * 100);

  /** Whether the design puts its tiles into columns itself. */
  protected readonly arranged = computed(() => this.store.document()?.layout === 'grid');

  protected readonly saveScale = (percent: number) => this.set('scale', percent / 100);
  protected readonly saveOpacity = (percent: number) => this.set('tileOpacity', percent / 100);
  protected readonly saveRadius = (radius: number) => this.set('radius', radius);
  protected readonly savePadding = (padding: number) => this.set('padding', padding);
  protected readonly saveGap = (gap: number) => this.set('gap', gap);

  constructor() {
    this.store.lookForFonts();
  }

  protected set(name: string, value: unknown): Promise<boolean> {
    return this.store.edit([{ op: 'setDocument', values: { [name]: value } }]);
  }

  /** Sends a field that was left; what is no number, or not taken, goes back. */
  protected async write(name: string, input: HTMLInputElement, typed: TypedValue): Promise<void> {
    const value = input.valueAsNumber;

    if (!Number.isFinite(value) || !(await this.set(name, value))) {
      typed.again();
    }
  }

  protected async choose(name: string, select: HTMLSelectElement, before: string | number): Promise<void> {
    const value = typeof before === 'number' ? Number(select.value) : select.value;

    if (!(await this.set(name, value))) {
      select.value = String(before);
    }
  }

  protected fit(): void {
    void this.store.edit([{ op: 'fitCanvas' }]);
  }

  protected settle(): void {
    void this.store.edit([{ op: 'enableCanvas' }]);
  }
}
