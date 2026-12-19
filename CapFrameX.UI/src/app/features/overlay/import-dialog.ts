import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { OverlayImportDto } from '../../data-access/overlay-contracts';
import { openDialog } from '../../ui/dialog/dialog';
import { Icon } from '../../ui/icon/icon';

export interface ImportOptions {
  readonly found: OverlayImportDto;

  /** Imports it, fitted to this PC or as it is; a sentence that comes back is shown and keeps the dialog open. */
  readonly submit: (fit: boolean) => Promise<string | null>;
  readonly returnFocusTo?: HTMLElement;
}

/**
 * What importing a design comes to that was made on another PC, before it is imported: which devices stand for which, and
 * what stays empty.
 *
 * A design that fits as it is never gets here: there is nothing to say about it.
 */
@Component({
  selector: 'cx-import-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <form class="cx-dialog" (submit)="take($event, true)">
      <header class="cx-dialog-header">
        <h2 id="cx-import-title" class="cx-dialog-title">Import {{ found.name }}</h2>
        <p class="cx-dialog-subtitle">{{ subtitle }}</p>
      </header>

      <div class="cx-dialog-body">
        @if (found.devices.length > 0) {
          <section aria-labelledby="cx-import-devices">
            <h3 id="cx-import-devices">What it reads here</h3>
            <ul>
              @for (device of found.devices; track device.name) {
                <li class="device">
                  <span class="from">{{ device.name }}</span>
                  @if (device.target; as target) {
                    <cx-icon name="arrow-right" [size]="14" />
                    <span class="cx-visually-hidden">becomes</span>
                    <span class="to">{{ target }}</span>
                  } @else {
                    <span class="reason">{{ device.reason }}</span>
                  }
                </li>
              }
            </ul>
          </section>
        }

        @if (found.groups.length > 0) {
          <section aria-labelledby="cx-import-groups">
            <h3 id="cx-import-groups">Groups of cores</h3>
            <ul>
              @for (group of found.groups; track $index) {
                <li>
                  {{ group.tile || group.reading }}: <strong>{{ group.after }}</strong> readings instead of {{ group.before }}
                </li>
              }
            </ul>
          </section>
        }

        @if (missing.length > 0) {
          <section aria-labelledby="cx-import-missing">
            <h3 id="cx-import-missing">What stays empty</h3>
            <!-- By the reason: a card this PC does not have takes many readings with it. -->
            @for (entry of missing; track entry.reason) {
              <p class="reason">{{ entry.reason }}</p>
              <ul>
                @for (reading of entry.readings; track $index) {
                  <li>{{ reading }}</li>
                }
              </ul>
            }
          </section>
        }

        @if (error(); as error) {
          <p class="error" role="alert">{{ error }}</p>
        }
      </div>

      <footer class="cx-dialog-actions">
        <button type="button" class="cx-button" (click)="ref.close()">Cancel</button>
        @if (found.changed) {
          <button type="button" class="cx-button" title="It goes on reading the PC it was made on" [disabled]="busy()" (click)="take($event, false)">Import as it is</button>
        }
        <button type="submit" class="cx-button primary" cdkFocusInitial [disabled]="busy()">{{ found.changed ? 'Import for this PC' : 'Import' }}</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    .cx-dialog-body {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-6);
      max-height: min(420px, 54vh);
      overflow-y: auto;
      font-size: var(--cx-text-12);
      scrollbar-width: thin;
    }

    section {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-2);
    }

    h3 {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    ul {
      display: flex;
      flex-direction: column;
      gap: 3px;
      margin: 0;
      padding: 0;
      list-style: none;
      overflow-wrap: anywhere;
    }

    .device {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 2px var(--cx-space-3);
    }

    .from,
    .reason {
      color: var(--cx-text-muted);
    }

    .to {
      font-weight: var(--cx-weight-medium);
    }

    ul + .reason {
      margin-top: var(--cx-space-3);
    }

    .error {
      color: var(--cx-alert-text);
    }
  `,
})
export class ImportDialog {
  protected readonly ref = inject(DialogRef);
  private readonly options = inject<ImportOptions>(DIALOG_DATA);

  protected readonly found = this.options.found;
  protected readonly missing = byReason(this.options.found);
  protected readonly subtitle =
    this.found.devices.length > 0 ? 'This design was made on another PC.' : 'This PC does not have everything this design shows.';

  protected readonly error = signal<string | null>(null);

  /** Whether it is being imported. */
  protected readonly busy = computed(() => this.importing());
  private readonly importing = signal(false);

  protected async take(event: Event, fit: boolean): Promise<void> {
    event.preventDefault();

    if (this.importing()) {
      return;
    }

    this.importing.set(true);
    this.error.set(null);

    try {
      const refused = await this.options.submit(fit);

      if (refused) {
        this.error.set(refused);
      } else {
        this.ref.close();
      }
    } finally {
      this.importing.set(false);
    }
  }
}

/** What stays empty, once for each reason: "Load: GPU load", or the reading alone where the tile is called the same. */
export function byReason(found: OverlayImportDto): readonly { readonly reason: string; readonly readings: readonly string[] }[] {
  const reasons = new Map<string, Set<string>>();

  for (const { tile, reading, reason } of found.missing) {
    const name = tile && tile.toLowerCase() !== reading.toLowerCase() ? `${tile}: ${reading}` : reading;

    reasons.set(reason, (reasons.get(reason) ?? new Set()).add(name));
  }

  return [...reasons].map(([reason, readings]) => ({ reason, readings: [...readings] }));
}

/** Shows what an import comes to, and has it done. */
export async function askImport(dialog: Dialog, options: ImportOptions): Promise<void> {
  const ref = openDialog(dialog, ImportDialog, {
    width: '520px',
    ariaLabelledBy: 'cx-import-title',
    autoFocus: '[cdkFocusInitial]',
    restoreFocus: options.returnFocusTo ?? true,
    data: options,
  });

  await firstValueFrom(ref.closed, { defaultValue: undefined });
}
