import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { OVERLAY_NAME_LENGTH } from '../../data-access/overlay-contracts';
import { OverlayEditorClient, OverlayTemplateDto } from '../../data-access/overlay-editor-client';
import { DIALOG_OPTIONS } from '../../ui/dialog/dialog';
import { SearchField } from '../../ui/search-field/search-field';
import { OverlayEntry } from './overlay-store';
import { OverlayThumb } from './overlay-thumb';

export interface NewOverlayOptions {
  /** Makes the design; a sentence that comes back is shown and keeps the dialog open. */
  readonly submit: (template: string, name: string) => Promise<string | null>;
  readonly returnFocusTo?: HTMLElement;
}

const ALL = 'All';

/**
 * What a new overlay begins with: nothing but the frame rate, or a template, shown as the overlay would draw it.
 *
 * The name follows the template until somebody writes one.
 */
@Component({
  selector: 'cx-new-overlay-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [OverlayThumb, SearchField],
  template: `
    <form class="cx-dialog" (submit)="take($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-new-overlay-title" class="cx-dialog-title">New overlay</h2>
        <p class="cx-dialog-subtitle">Begin with a template, or with nothing. Every tile can be changed later.</p>
      </header>

      <div class="cx-dialog-body">
        <div class="filters">
          <cx-search-field [(value)]="search" placeholder="Search templates" />
          <select aria-label="Sort of templates" (change)="category.set($any($event.target).value)">
            @for (category of categories(); track category) {
              <option [value]="category">{{ category }}</option>
            }
          </select>
        </div>

        <div #cards class="cards" role="radiogroup" aria-label="Template">
          @for (template of shown(); track template.entry.id) {
            <button
              type="button"
              class="card"
              role="radio"
              [attr.data-id]="template.entry.id"
              [attr.aria-checked]="template.entry.id === chosen()"
              [tabIndex]="template.entry.id === focusable() ? 0 : -1"
              [title]="template.description"
              (click)="chosen.set(template.entry.id)"
              (dblclick)="take($event)"
              (keydown)="key($event, cards)"
            >
              <cx-overlay-thumb [entry]="template.entry" />
              <span class="name">{{ template.entry.name }}</span>
            </button>
          } @empty {
            <p class="note">{{ templates() === null ? 'Asking the service…' : 'Nothing is called that.' }}</p>
          }
        </div>

        <label class="cx-field">
          <span>Name of the overlay</span>
          <input name="name" autocomplete="off" [maxLength]="longest" [value]="name()" (input)="written.set($any($event.target).value)" />
        </label>

        @if (error(); as error) {
          <p class="error" role="alert">{{ error }}</p>
        }
      </div>

      <footer class="cx-dialog-actions">
        <button type="button" class="cx-button" (click)="ref.close()">Cancel</button>
        <button type="submit" class="cx-button primary" [disabled]="busy() || name().trim() === '' || current() === null">Create and edit</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    .filters {
      display: flex;
      gap: var(--cx-space-4);
    }

    cx-search-field {
      flex: 1;
    }

    .cards {
      --cx-thumb-width: 100%;
      --cx-thumb-height: 112px;

      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(158px, 1fr));
      align-content: start;
      gap: var(--cx-space-4);
      height: min(400px, 48vh);
      margin: var(--cx-space-5) 0;
      padding: 2px;
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: 5px;
      min-width: 0;
      padding: 6px;
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: var(--cx-text);
      font: inherit;
      font-size: var(--cx-text-12);
      text-align: left;
      cursor: pointer;
    }

    .card:hover {
      background: var(--cx-hover);
    }

    .card[aria-checked='true'] {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    .name {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .note {
      grid-column: 1 / -1;
      padding: var(--cx-space-6);
      color: var(--cx-text-muted);
      text-align: center;
    }

    .error {
      margin-top: var(--cx-space-4);
      color: var(--cx-alert-text);
    }
  `,
})
export class NewOverlayDialog {
  protected readonly ref = inject(DialogRef);
  protected readonly options = inject<NewOverlayOptions>(DIALOG_DATA);
  protected readonly longest = OVERLAY_NAME_LENGTH;

  protected readonly templates = signal<readonly OverlayTemplateDto[] | null>(null);
  protected readonly search = signal('');
  protected readonly category = signal(ALL);
  protected readonly chosen = signal('empty');
  protected readonly written = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly cards = computed(() =>
    (this.templates() ?? []).map((template) => ({
      category: template.category,
      description: template.description,
      entry: { id: template.id, name: template.name, shipped: true, revision: '', modifiedUtc: null, template: true } satisfies OverlayEntry,
    })),
  );

  protected readonly categories = computed(() => [ALL, ...new Set(this.cards().map(({ category }) => category))]);

  protected readonly shown = computed(() => {
    const words = this.search().toLowerCase().split(/\s+/).filter(Boolean);
    const category = this.category();

    return this.cards().filter(
      (card) =>
        (category === ALL || card.category === category) &&
        words.every((word) => `${card.entry.name} ${card.category} ${card.description}`.toLowerCase().includes(word)),
    );
  });

  /** The template that is chosen and to be seen: a search may have taken it away. */
  protected readonly current = computed(() => this.shown().find(({ entry }) => entry.id === this.chosen()) ?? null);
  protected readonly focusable = computed(() => (this.current() ?? this.shown()[0])?.entry.id);

  protected readonly name = computed(() => {
    const entry = this.current()?.entry;

    return this.written() ?? (entry && entry.id !== 'empty' ? entry.name : 'New overlay');
  });

  constructor() {
    inject(OverlayEditorClient)
      .templates()
      .subscribe({ next: ({ templates }) => this.templates.set(templates), error: () => this.error.set('The service does not say what there is.') });
  }

  /** The arrow keys go from card to card, as in any group of which one is chosen. */
  protected key(event: KeyboardEvent, cards: HTMLElement): void {
    const by = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
    const shown = this.shown();

    if (by && shown.length > 0) {
      const at = shown.findIndex(({ entry }) => entry.id === this.focusable());
      const next = shown[(at + by + shown.length) % shown.length].entry.id;

      event.preventDefault();
      this.chosen.set(next);
      cards.querySelector<HTMLElement>(`[data-id="${next}"]`)?.focus();
    }
  }

  protected async take(event: Event): Promise<void> {
    event.preventDefault();

    const template = this.current()?.entry.id;
    const name = this.name().trim();

    if (this.busy() || !template || name === '') {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      const refused = await this.options.submit(template, name);

      if (refused) {
        this.error.set(refused);
      } else {
        this.ref.close();
      }
    } finally {
      this.busy.set(false);
    }
  }
}

/** Asks for the beginning of a new overlay and has it made. */
export async function askTemplate(dialog: Dialog, options: NewOverlayOptions): Promise<void> {
  const ref = dialog.open(NewOverlayDialog, {
    ...DIALOG_OPTIONS,
    width: '760px',
    ariaLabelledBy: 'cx-new-overlay-title',
    restoreFocus: options.returnFocusTo ?? true,
    data: options,
  });

  await firstValueFrom(ref.closed, { defaultValue: undefined });
}
