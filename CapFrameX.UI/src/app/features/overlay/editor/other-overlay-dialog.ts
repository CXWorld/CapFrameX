import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom, forkJoin } from 'rxjs';

import { OverlayClient } from '../../../data-access/overlay-client';
import { OverlayPreviewBoundsDto } from '../../../data-access/overlay-contracts';
import { OverlayContentsDto, OverlayEditorClient } from '../../../data-access/overlay-editor-client';
import { DIALOG_OPTIONS } from '../../../ui/dialog/dialog';
import { SearchField } from '../../../ui/search-field/search-field';
import { OverlayEntry, OverlayStore, reasonOf } from '../overlay-store';
import { OverlayThumb } from '../overlay-thumb';
import { kindName, tileName } from './tiles';

export interface OtherOverlayOptions {
  /** The design that gets the tiles, which is not among the others. */
  readonly profileId: string;

  /** Adds them, all without `parts`; a sentence that comes back is shown and keeps the dialog open. */
  readonly submit: (overlayId: string, parts?: readonly number[]) => Promise<string | null>;
  readonly returnFocusTo?: HTMLElement;
}

/** The picture of a design, and where its tiles are in it. */
interface Picture {
  readonly url: string;
  readonly width: number;
  readonly height: number;
  readonly tiles: readonly OverlayPreviewBoundsDto[];
}

/**
 * Takes tiles out of another overlay: all of them, or some that are ticked, in the list or in the picture.
 *
 * They are copies of what was saved there last, and keep the look they have.
 */
@Component({
  selector: 'cx-other-overlay-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [OverlayThumb, SearchField],
  template: `
    <form class="cx-dialog" (submit)="take($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-other-overlay-title" class="cx-dialog-title">Tiles of another overlay</h2>
        <p class="cx-dialog-subtitle">They come below the tiles of this one, with the colours and sizes they have there.</p>
      </header>

      <div class="cx-dialog-body">
        <div class="overlays">
          <cx-search-field [(value)]="search" placeholder="Search overlays" />
          <div #cards class="entries" role="radiogroup" aria-label="Overlay">
            @for (entry of shown(); track entry.id) {
              <button
                type="button"
                class="entry"
                role="radio"
                [attr.data-id]="entry.id"
                [attr.aria-checked]="entry.id === chosen()"
                [tabIndex]="entry.id === focusable() ? 0 : -1"
                (click)="chosen.set(entry.id)"
                (keydown)="key($event, cards)"
              >
                <cx-overlay-thumb [entry]="entry" />
                <span class="text">
                  <span class="name">{{ entry.name }}</span>
                  <span class="sort">{{ entry.shipped ? 'Comes with CapFrameX' : 'Yours' }}</span>
                </span>
              </button>
            } @empty {
              <p class="note">Nothing is called that.</p>
            }
          </div>
        </div>

        <div class="contents">
          @if (contents(); as contents) {
            @if (picture(); as picture) {
              <div class="picture">
                <img alt="" [src]="picture.url" />
                <svg aria-hidden="true" preserveAspectRatio="none" [attr.viewBox]="'0 0 ' + picture.width + ' ' + picture.height">
                  <!-- What stays is dimmed, what comes is outlined, also where the one lies over the other; a click is for the upper one. -->
                  @for (layer of ['left', 'taken', 'click']; track layer) {
                    @for (tile of picture.tiles; track $index; let index = $index) {
                      @if (layer === 'click' || ticked().has(index) === (layer === 'taken')) {
                        <rect [attr.class]="layer" [attr.x]="tile.x" [attr.y]="tile.y" [attr.width]="tile.width" [attr.height]="tile.height" (click)="tick(index)" />
                      }
                    }
                  }
                </svg>
              </div>
            }
            <fieldset>
              <legend>What to add</legend>
              <label>
                <input type="checkbox" [checked]="all()" [indeterminate]="!all() && ticked().size > 0" (change)="tickAll()" />
                Everything
              </label>
              @for (tile of contents.tiles; track $index; let index = $index) {
                <label class="part">
                  <input type="checkbox" [checked]="ticked().has(index)" (change)="tick(index)" />
                  <span class="name">{{ nameOf(tile) }}</span>
                  <span class="sort">{{ kind(tile.kind) }}{{ tile.children.length > 0 ? ', ' + tile.children.length + ' tiles' : '' }}</span>
                </label>
              }
            </fieldset>
          } @else if (!error()) {
            <p class="note">Asking the service…</p>
          }
          @if (error(); as error) {
            <p class="error" role="alert">{{ error }}</p>
          }
        </div>
      </div>

      <footer class="cx-dialog-actions">
        <button type="button" class="cx-button" (click)="ref.close()">Cancel</button>
        <button type="submit" class="cx-button primary" [disabled]="busy() || ticked().size === 0">{{ ticked().size === 1 ? 'Add one tile' : 'Add ' + ticked().size + ' tiles' }}</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    .cx-dialog-body {
      display: grid;
      grid-template-columns: 252px minmax(0, 1fr);
      gap: var(--cx-space-6);
      height: min(460px, 54vh);
    }

    .overlays,
    .contents {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-height: 0;
    }

    .entries,
    .contents {
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .entries {
      flex: 1;
      min-height: 0;
      padding: 2px;
    }

    .entry {
      display: flex;
      align-items: center;
      gap: var(--cx-space-4);
      width: 100%;
      padding: 5px;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      font-size: var(--cx-text-12);
      text-align: left;
      cursor: pointer;
    }

    .entry:hover {
      background: var(--cx-hover);
    }

    .entry[aria-checked='true'] {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .text {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-width: 0;
    }

    .name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .sort {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .picture {
      position: relative;
      flex: none;
      align-self: center;
      max-width: 100%;
      border-radius: var(--cx-radius-sm);
      /* What the overlay lies on in a game, in either theme. */
      background: #1d232d;
      overflow: hidden;
    }

    .picture img {
      display: block;
      max-width: 100%;
      max-height: min(300px, 34vh);
    }

    .picture svg {
      position: absolute;
      inset: 0;
      width: 100%;
      height: 100%;
    }

    .left {
      fill: rgb(10 13 18 / 0.62);
    }

    .taken {
      fill: none;
      stroke: #8ee53f;
      stroke-width: 3;
      vector-effect: non-scaling-stroke;
    }

    .click {
      fill: transparent;
      cursor: pointer;
    }

    fieldset {
      display: flex;
      flex-direction: column;
      gap: 5px;
      min-width: 0;
      margin: 0;
      padding: 0;
      border: 0;
      font-size: var(--cx-text-12);
    }

    legend {
      margin-bottom: 5px;
      padding: 0;
      color: var(--cx-text-muted);
    }

    label {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      min-width: 0;
      cursor: pointer;
    }

    .part {
      padding-left: var(--cx-space-5);
    }

    input {
      flex: none;
      margin: 0;
      accent-color: var(--cx-text-accent);
    }

    .note {
      padding: var(--cx-space-6);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      text-align: center;
    }

    .error {
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
    }
  `,
})
export class OtherOverlayDialog {
  protected readonly ref = inject(DialogRef);
  private readonly options = inject<OtherOverlayOptions>(DIALOG_DATA);
  private readonly overlays = inject(OverlayStore);
  private readonly client = inject(OverlayClient);
  private readonly editor = inject(OverlayEditorClient);

  protected readonly kind = kindName;
  protected readonly nameOf = tileName;

  protected readonly search = signal('');
  private readonly others = computed(() => [...this.overlays.own().filter(({ id }) => id !== this.options.profileId), ...this.overlays.shipped()]);
  protected readonly shown = computed<readonly OverlayEntry[]>(() => {
    const words = this.search().toLowerCase().split(/\s+/).filter(Boolean);

    return this.others().filter(({ name }) => words.every((word) => name.toLowerCase().includes(word)));
  });

  protected readonly chosen = signal(this.others()[0]?.id ?? null);
  protected readonly focusable = computed(() => (this.shown().find(({ id }) => id === this.chosen()) ?? this.shown()[0])?.id);

  protected readonly contents = signal<OverlayContentsDto | null>(null);
  protected readonly picture = signal<Picture | null>(null);

  /** The tiles to add, by their place. */
  protected readonly ticked = signal<ReadonlySet<number>>(new Set());
  protected readonly all = computed(() => this.ticked().size === this.contents()?.tiles.length);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect((done) => {
      const id = this.chosen();

      untracked(() => {
        this.contents.set(null);
        this.ticked.set(new Set());
        this.error.set(null);
      });

      if (id === null) {
        return;
      }

      const asked = this.editor.contents(id).subscribe({
        next: (contents) => {
          this.contents.set(contents);
          this.ticked.set(new Set(contents.tiles.keys()));
        },
        error: (failure) => this.error.set(failure instanceof HttpErrorResponse ? reasonOf(failure) : 'The service does not answer.'),
      });

      // Without a picture the list is still there.
      asked.add(
        forkJoin([this.client.preview({ profileId: id }), this.client.layout({ profileId: id })]).subscribe({
          next: ([picture, { width, height, tiles }]) => this.show({ url: URL.createObjectURL(picture), width, height, tiles }),
          error: () => undefined,
        }),
      );
      done(() => {
        asked.unsubscribe();
        this.show(null);
      });
    });
    inject(DestroyRef).onDestroy(() => this.show(null));
  }

  protected tick(index: number): void {
    this.ticked.update((ticked) => {
      const next = new Set(ticked);

      if (!next.delete(index)) {
        next.add(index);
      }

      return next;
    });
  }

  /** Everything, or nothing where it was everything. */
  protected tickAll(): void {
    this.ticked.set(new Set(this.all() ? [] : this.contents()!.tiles.keys()));
  }

  /** The arrow keys go from one to the next, as in any group of which one is chosen. */
  protected key(event: KeyboardEvent, cards: HTMLElement): void {
    const by = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
    const shown = this.shown();

    if (by && shown.length > 0) {
      const at = shown.findIndex(({ id }) => id === this.focusable());
      const { id } = shown[(at + by + shown.length) % shown.length];

      event.preventDefault();
      this.chosen.set(id);
      cards.querySelector<HTMLElement>(`[data-id="${id}"]`)?.focus();
    }
  }

  protected async take(event: Event): Promise<void> {
    event.preventDefault();

    const id = this.chosen();

    if (this.busy() || id === null || this.ticked().size === 0) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      const refused = await this.options.submit(id, this.all() ? undefined : [...this.ticked()].sort((a, b) => a - b));

      if (refused) {
        this.error.set(refused);
      } else {
        this.ref.close();
      }
    } finally {
      this.busy.set(false);
    }
  }

  private show(picture: Picture | null): void {
    const before = this.picture();

    this.picture.set(picture);

    if (before) {
      URL.revokeObjectURL(before.url);
    }
  }
}

/** Asks which tiles of which other overlay are added, and has it done. */
export async function askOther(dialog: Dialog, options: OtherOverlayOptions): Promise<void> {
  const ref = dialog.open(OtherOverlayDialog, {
    ...DIALOG_OPTIONS,
    width: '720px',
    ariaLabelledBy: 'cx-other-overlay-title',
    restoreFocus: options.returnFocusTo ?? true,
    data: options,
  });

  await firstValueFrom(ref.closed, { defaultValue: undefined });
}
