import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { OverlaySourceDto } from '../../../data-access/overlay-editor-client';
import { Switch } from '../../../ui/switch/switch';
import { ColorField } from './color-field';
import { OverlayEditorStore } from './editor-store';
import { GroupMembers } from './group-members';
import { PICTURE_TYPES, PictureError, readPicture } from './picture';
import { ReadingPicker } from './reading-picker';
import { TileField, sectionsOf, valueOf } from './tile-fields';
import { containersOf, kindName, shown, tileName } from './tiles';

/** The numbers of a tile's place, by the names the service has for them. */
const PLACE = [
  { id: 'x', label: 'X', of: 'x' },
  { id: 'y', label: 'Y', of: 'y' },
  { id: 'frameWidth', label: 'Width', of: 'width' },
  { id: 'frameHeight', label: 'Height', of: 'height' },
] as const;

/** The fonts both platforms draw alike. Any other one of the system can be typed. */
const FONTS = ['Bahnschrift', 'Segoe UI', 'Cascadia Mono', 'Consolas'];

/**
 * What can be changed about the selected tile and about the design.
 *
 * Which fields a tile has, its colours and their defaults come from the service, which knows them from 1.x's designer.
 * A field is sent when it is left or with Enter, as one step to take back. What the design does not take goes back to
 * what it was, and the reason stands above the preview.
 */
@Component({
  selector: 'cx-tile-inspector',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ColorField, GroupMembers, NgTemplateOutlet, ReadingPicker, Switch],
  host: { class: 'cx-tile-inspector' },
  template: `
    @if (store.selected(); as tile) {
      @if (store.several()) {
        <section class="card chosen" aria-labelledby="cx-chosen-heading">
          <h4 id="cx-chosen-heading">{{ store.selection().length }} tiles selected</h4>
          <p class="about">They are moved and removed together. The fields below are those of "{{ name(tile) }}" alone.</p>
          <button type="button" class="cx-button" [disabled]="!store.canEditAll()" (click)="contain()">Put into a container</button>
        </section>
      }

      @for (section of first(); track section.id) {
        <section class="card" [attr.aria-label]="section.title || kind(tile.kind)">
          <h4>{{ section.title || kind(tile.kind) }}</h4>
          <ng-container [ngTemplateOutlet]="fields" [ngTemplateOutletContext]="{ $implicit: section.fields }" />
        </section>
      }

      @if (tile.group) {
        <section class="card" aria-labelledby="cx-members-heading">
          <h4 id="cx-members-heading">Its readings</h4>
          <cx-group-members />
        </section>
      }

      @if (tile.kind === 'container') {
        <section class="card" aria-labelledby="cx-contents-heading">
          <h4 id="cx-contents-heading">What it holds</h4>
          <span class="option">
            <cx-switch label="Scale with the container" [(checked)]="store.scaleContents" />
            <span>
              Scale with the container
              <span class="hint">Switched off, only its frame changes, as far as its tiles let it.</span>
            </span>
          </span>
          <button type="button" class="cx-button" [disabled]="!store.canEdit() || tile.children.length === 0" title="Makes it as small as its tiles let it; they stay where they are" (click)="run('trimContainer')">Trim to its tiles</button>
        </section>
      }

      @if (tile.colors.length > 0) {
        <section class="card" aria-labelledby="cx-colors-heading">
          <h4 id="cx-colors-heading">Colours</h4>
          @for (color of tile.colors; track color.field) {
            <cx-color-field
              [caption]="color.caption"
              [value]="color.value"
              [effective]="color.effective"
              [palette]="store.document()?.palette ?? []"
              [disabled]="!store.canEdit()"
              [save]="savers()[color.field]"
            />
          }
          <div class="buttons">
            <button type="button" class="cx-button" [disabled]="!store.canEdit()" title="Gives every tile of this kind on this level the colours and the border of this one" (click)="run('copyStyle')">Copy to same kind</button>
            <button type="button" class="cx-button" [disabled]="!store.canEdit() || !colored()" (click)="run('resetColors')">Reset</button>
          </div>
        </section>
      }

      <section class="card" aria-labelledby="cx-place-heading">
        <h4 id="cx-place-heading">Place</h4>
        <div class="place">
          @for (number of place; track number.id) {
            <label class="cx-field">
              <span>{{ number.label }}</span>
              <input
                type="number"
                step="any"
                [value]="shown(tile.frame[number.of])"
                [disabled]="!store.canEdit() || (number.id === 'frameHeight' && tile.fixedHeight)"
                [attr.aria-label]="number.label + ' of ' + name(tile)"
                (change)="move(number.id, tile.frame[number.of], $any($event.target))"
                (keydown.enter)="$any($event.target).blur()"
              />
            </label>
          }
        </div>
        @if (tile.fixedHeight) {
          <p class="about">Its height follows from what it shows.</p>
        } @else if (tile.group?.canFit) {
          <button type="button" class="cx-button" [disabled]="!store.canEdit()" (click)="run('fitGroupToContent')">Fit the height to its readings</button>
        }
        @if (places().length > 1) {
          <label class="cx-field">
            <span>Lies in</span>
            <select [disabled]="!store.canEditAll()" (change)="moveTo($any($event.target))">
              @for (place of places(); track place.path) {
                <option [value]="place.path" [disabled]="place.locked" [selected]="place.path === store.level()">{{ place.name }}</option>
              }
            </select>
          </label>
        }
        <span class="option">
          <cx-switch label="Locked" [checked]="tile.locked" [disabled]="store.levelLocked()" (checkedChange)="change({ locked: $event })" />
          <span>
            Locked
            <span class="hint">{{ store.levelLocked() ? 'The container around it is locked.' : 'It cannot be moved or changed.' }}</span>
          </span>
        </span>
      </section>

      @for (section of more(); track section.id) {
        <details class="card">
          <summary>{{ section.title }}</summary>
          <ng-container [ngTemplateOutlet]="fields" [ngTemplateOutletContext]="{ $implicit: section.fields }" />
        </details>
      }
    }

    @if (store.document(); as document) {
      <section class="card" aria-labelledby="cx-design-heading">
        <h4 id="cx-design-heading">Whole design</h4>
        <label class="cx-field">
          <span>Font</span>
          <input type="text" list="cx-design-fonts" maxlength="128" [value]="document.fontFamily" (change)="font(document.fontFamily, $any($event.target))" (keydown.enter)="$any($event.target).blur()" />
          <datalist id="cx-design-fonts">
            @for (font of fonts; track font) {
              <option [value]="font"></option>
            }
          </datalist>
        </label>
        <label class="cx-field">
          <span>Opacity of the tiles: {{ percent(document.tileOpacity) }} %</span>
          <input type="range" min="0" max="100" step="5" [value]="percent(document.tileOpacity)" (change)="design({ tileOpacity: $any($event.target).valueAsNumber / 100 })" />
        </label>
      </section>

      <section class="card" aria-labelledby="cx-grid-heading">
        <h4 id="cx-grid-heading">Arranging</h4>
        @if (document.layout === 'grid') {
          <p class="about">This design arranges its tiles itself. Moving one gives every tile the place it has now.</p>
        }
        <span class="option">
          <cx-switch label="Snap to tiles" [(checked)]="store.snapToTiles" />
          <span>
            Snap to tiles
            <span class="hint">Edges, centres and equal distances. Hold Alt to place freely.</span>
          </span>
        </span>
        <span class="option">
          <cx-switch label="Snap to grid" [checked]="document.snapToGrid" (checkedChange)="design({ snapToGrid: $event })" />
          Snap to grid
        </span>
        <span class="option">
          <cx-switch label="Show grid" [checked]="document.showGrid" (checkedChange)="design({ showGrid: $event })" />
          Show grid
        </span>
        <label class="cx-field cell">
          <span>Cell of the grid</span>
          <input
            type="number"
            min="1"
            max="128"
            [value]="document.gridSize"
            (change)="cell(document.gridSize, $any($event.target))"
            (keydown.enter)="$any($event.target).blur()"
          />
        </label>
      </section>
    }

    <ng-template #fields let-list>
      <div class="fields">
        @for (field of asFields(list); track field.id) {
          @switch (field.input) {
            @case ('switch') {
              <span class="option wide">
                <cx-switch [label]="field.label" [checked]="field.off ? value(field) === true : value(field) !== false" [disabled]="!store.canEdit()" (checkedChange)="turn(field, $event)" />
                {{ field.label }}
              </span>
            }
            @case ('reading') {
              <div class="cx-field wide">
                <span>{{ field.label }}</span>
                <cx-reading-picker
                  [label]="field.label"
                  [reading]="field.id === 'key' ? store.selected()!.reading : store.selected()!.secondReading"
                  [sources]="store.sources()"
                  [texts]="store.selected()!.kind === 'metric' && field.id === 'key'"
                  [clearable]="field.id !== 'key'"
                  [disabled]="!store.canEdit()"
                  (picked)="read(field.id, $event)"
                />
              </div>
            }
            @case ('readings') {
              <label class="cx-field wide">
                <span>{{ field.label }}</span>
                <select [disabled]="!store.canEdit()" (change)="exchangeReadings($any($event.target))">
                  @if (foreign(); as name) {
                    <option value="" selected disabled>{{ name }}</option>
                  }
                  @for (group of store.groups(); track group.key) {
                    <option [value]="group.key" [selected]="group.key === value(field)">{{ group.name }} ({{ group.members.length }} × {{ group.unit }})</option>
                  }
                </select>
              </label>
            }
            @case ('rows') {
              <label class="cx-field" [class.wide]="!field.half">
                <span>{{ field.label }}</span>
                <select [disabled]="!store.canEdit()" (change)="arrange($any($event.target))">
                  @for (rows of store.selected()!.group?.bars?.rowChoices; track rows) {
                    <option [value]="rows" [selected]="rows === value(field)">{{ rows }}</option>
                  }
                </select>
              </label>
            }
            @case ('picture') {
              <div class="cx-field wide">
                <span>{{ field.label }}</span>
                <span class="picture">
                  <button type="button" class="cx-button" [disabled]="!store.canEdit()" (click)="file.click()">Choose…</button>
                  @if (store.selected()!.picture; as picture) {
                    {{ picture.width }} × {{ picture.height }}, {{ kilobytes(picture.bytes) }} KB
                  }
                </span>
                <input #file class="file" type="file" [accept]="pictures" tabindex="-1" aria-hidden="true" (change)="exchange(file)" />
              </div>
            }
            @case ('choice') {
              <label class="cx-field" [class.wide]="!field.half">
                <span>{{ field.label }}</span>
                <select [disabled]="!store.canEdit()" (change)="choose(field, $any($event.target))">
                  @for (option of field.choices; track option.value) {
                    <option [value]="option.value" [selected]="option.value === (value(field) ?? field.empty ?? '')">{{ option.label }}</option>
                  }
                </select>
              </label>
            }
            @case ('lines') {
              <label class="cx-field wide">
                <span>{{ field.label }}</span>
                <textarea rows="2" maxlength="500" [value]="value(field) ?? ''" [disabled]="!store.canEdit()" (change)="write(field, $any($event.target))" (keydown.enter)="apply($event)"></textarea>
              </label>
            }
            @default {
              <label class="cx-field" [class.wide]="!field.half">
                <span>{{ field.label }}</span>
                <input
                  step="any"
                  [type]="field.input"
                  [attr.min]="field.minimum"
                  [attr.max]="field.maximum"
                  [placeholder]="field.empty ?? ''"
                  [value]="field.input === 'number' ? number(field) : (value(field) ?? '')"
                  [disabled]="!store.canEdit()"
                  (change)="write(field, $any($event.target))"
                  (keydown.enter)="$any($event.target).blur()"
                />
              </label>
            }
          }
        }
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .card {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-4);
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    details.card {
      display: block;
    }

    details[open] summary {
      margin-bottom: var(--cx-space-4);
    }

    h4,
    summary {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    summary {
      cursor: pointer;
    }

    .place,
    .fields {
      display: grid;
      grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
      gap: var(--cx-space-3) var(--cx-space-4);
    }

    .wide {
      grid-column: 1 / -1;
    }

    input,
    select,
    textarea {
      width: 100%;
      min-width: 0;
      box-sizing: border-box;
    }

    input[type='range'] {
      padding: 0;
      accent-color: var(--cx-text-accent);
    }

    textarea {
      min-height: 46px;
      padding: 5px var(--cx-space-4);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font: inherit;
      font-size: var(--cx-text-12);
      resize: vertical;
    }

    input:disabled,
    select:disabled,
    textarea:disabled {
      opacity: 0.55;
    }

    .cell {
      width: 50%;
    }

    .picture {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
      font-variant-numeric: tabular-nums;
    }

    .file {
      display: none;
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

    .card > .cx-button {
      justify-content: center;
    }

    .chosen {
      border-color: var(--cx-select-border);
    }

    .option {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-4);
      font-size: var(--cx-text-12);
    }

    .hint,
    .about {
      display: block;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }
  `,
})
export class TileInspector {
  protected readonly store = inject(OverlayEditorStore);
  protected readonly place = PLACE;
  protected readonly fonts = FONTS;
  protected readonly kind = kindName;
  protected readonly name = tileName;
  protected readonly shown = shown;
  protected readonly pictures = PICTURE_TYPES;
  protected readonly kilobytes = (bytes: number) => Math.max(1, Math.round(bytes / 1024));
  protected readonly percent = (part: number) => Math.round(part * 100);

  /** A template has no types of its own. */
  protected readonly asFields = (list: unknown) => list as readonly TileField[];

  private readonly kindOfTile = computed(() => this.store.selected()?.kind ?? '');
  private readonly editable = computed(() => this.store.selected()?.editable ?? [], { equal: (a, b) => a.join() === b.join() });
  protected readonly first = computed(() => sectionsOf(this.kindOfTile(), this.editable(), 'first'));
  protected readonly more = computed(() => sectionsOf(this.kindOfTile(), this.editable(), 'more'));

  /**
   * Where the selected tiles can lie: in the design, or in a container that is none of them and in none of them.
   * A blank that does not break sets in what lies deeper.
   */
  protected readonly places = computed(() => {
    const moved = this.store.paths();
    const containers = containersOf(this.store.session()?.tiles ?? []);

    return [
      { path: '', name: 'The design itself', locked: false },
      ...containers
        .filter(({ tile: { path } }) => !moved.some((other) => path === other || path.startsWith(`${other}/`)))
        .map(({ tile, depth }) => ({ path: tile.path, name: '\u00a0\u00a0'.repeat(depth) + tileName(tile), locked: tile.locked })),
    ];
  });

  /** What a group reads that is none of this PC's: 1.x writes the sensors of one PC. */
  protected readonly foreign = computed(() => {
    const readings = this.store.selected()?.group?.readings;

    return readings && this.store.sources() !== null && !this.store.groups().some(({ key }) => key === readings.key) ? `${readings.name}, of one PC` : null;
  });

  /** Whether the tile has a colour of its own. */
  protected readonly colored = computed(() => this.store.selected()?.colors.some(({ value }) => value !== null) === true);

  /** One function per colour, the same one as long as the colours are the same, so their fields are left alone. */
  protected readonly savers = computed(() =>
    Object.fromEntries((this.store.selected()?.colors ?? []).map(({ field }) => [field, (color: string | null) => this.change({ [field]: color })])),
  );

  /**
   * What a label says that nobody wrote: a design holds the key of the reading there as long as the label is not
   * drawn, and a key is nothing to read. Null for a label of its own.
   */
  private readonly unwritten = computed(() => {
    const tile = this.store.selected();

    return tile?.reading && tile.fields['label'] === tile.fields['key'] ? tile.reading.name : null;
  });

  protected value(field: TileField): unknown {
    const tile = this.store.selected();

    return field.id === 'label' && tile?.fields['labelPosition'] === 'none' ? (this.unwritten() ?? tile.fields['label']) : tile && valueOf(tile, field.id);
  }

  protected number(field: TileField): string {
    const value = this.value(field);

    return typeof value === 'number' ? String(shown(value)) : '';
  }

  /** Sends a field that was left. An empty one takes the value away, where the tile can do without it. */
  protected async write(field: TileField, input: HTMLInputElement | HTMLTextAreaElement): Promise<void> {
    const before = field.input === 'number' ? this.number(field) : String(this.value(field) ?? '');

    if (input.value === before && !(input as HTMLInputElement).validity.badInput) {
      return;
    }

    const value = field.input !== 'number' ? input.value || (field.empty === undefined ? '' : null) : input.value === '' ? null : Number(input.value);
    const possible = !(input as HTMLInputElement).validity.badInput && (value !== null || field.empty !== undefined);

    if (!possible || !(await this.change({ [field.id]: value }))) {
      input.value = before;
    }
  }

  protected async choose(field: TileField, select: HTMLSelectElement): Promise<void> {
    const before = String(this.value(field) ?? field.empty ?? '');
    const chosen = field.choices!.find(({ value }) => String(value) === select.value)!.value;

    if (!(await this.change({ [field.id]: chosen === '' ? null : chosen }))) {
      select.value = before;
    }
  }

  /** What is so unless somebody says otherwise is taken away and not written. */
  protected turn(field: TileField, on: boolean): void {
    void this.change({ [field.id]: on === !field.off ? null : on });
  }

  protected async exchangeReadings(select: HTMLSelectElement): Promise<void> {
    if (!(await this.change({ groupKey: select.value }))) {
      select.value = this.foreign() ? '' : (this.store.selected()?.group?.readings.key ?? '');
    }
  }

  protected async arrange(select: HTMLSelectElement): Promise<void> {
    if (!(await this.change({ groupRows: Number(select.value) }))) {
      select.value = String(this.store.selected()?.group?.bars?.rows);
    }
  }

  protected contain(): void {
    void this.store.edit([{ op: 'placeIntoContainer', paths: this.store.paths() }]);
  }

  protected async moveTo(select: HTMLSelectElement): Promise<void> {
    if (!(await this.store.edit([{ op: 'moveTile', paths: this.store.paths(), parent: select.value }]))) {
      select.value = this.store.level();
    }
  }

  /** Enter applies a text of several lines, with Shift it begins another one, as in 1.x. */
  protected apply(event: Event): void {
    if (!(event as KeyboardEvent).shiftKey) {
      event.preventDefault();
      (event.target as HTMLTextAreaElement).blur();
    }
  }

  protected read(field: string, source: OverlaySourceDto | null): void {
    // A second reading comes with its unit; the first one's the service knows.
    void this.change(field === 'secondaryKey' && source ? { secondaryKey: source.key, secondaryUnit: source.unit || null } : { [field]: source?.key ?? null });
  }

  protected async exchange(field: HTMLInputElement): Promise<void> {
    const file = field.files?.[0];

    field.value = '';

    if (file) {
      try {
        await this.change({ dataUri: await readPicture(file) });
      } catch (failure) {
        if (!(failure instanceof PictureError)) {
          throw failure;
        }

        this.store.problem.set(failure.message);
      }
    }
  }

  protected async move(field: string, before: number, input: HTMLInputElement): Promise<void> {
    const value = input.valueAsNumber;

    // A field shows two decimals: one that was only looked at does not round its tile.
    if (value !== shown(before) && (!Number.isFinite(value) || !(await this.resize({ [field]: value })))) {
      input.value = String(shown(before));
    }
  }

  private resize(values: Readonly<Record<string, number>>): Promise<boolean> {
    const { path } = this.store.selected()!;

    return this.store.edit([{ op: 'updateTile', path, values, ...this.store.keeping(path) }]);
  }

  protected async cell(before: number, input: HTMLInputElement): Promise<void> {
    const value = input.valueAsNumber;

    if (value !== before && (!Number.isFinite(value) || !(await this.design({ gridSize: value })))) {
      input.value = String(before);
    }
  }

  protected async font(before: string, input: HTMLInputElement): Promise<void> {
    if (input.value.trim() !== before && !(await this.design({ fontFamily: input.value.trim() }))) {
      input.value = before;
    }
  }

  protected run(op: 'copyStyle' | 'resetColors' | 'trimContainer' | 'fitGroupToContent'): void {
    void this.store.edit([{ op, path: this.store.selected()!.path }]);
  }

  protected design(values: Readonly<Record<string, unknown>>): Promise<boolean> {
    return this.store.edit([{ op: 'setDocument', values }]);
  }

  protected change(values: Readonly<Record<string, unknown>>): Promise<boolean> {
    const label = 'kind' in values || 'labelPosition' in values ? this.unwritten() : null;

    // Either may begin to draw it.
    return this.store.edit([{ op: 'updateTile', path: this.store.selected()!.path, values: label === null ? values : { label, ...values } }]);
  }
}
