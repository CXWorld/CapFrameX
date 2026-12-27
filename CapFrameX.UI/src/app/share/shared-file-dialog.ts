import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { describeError } from '../core/http/problem-details';
import { AppMode } from '../core/shell/app-mode';
import { ShareClient } from '../data-access/share-client';
import { SharedFileDto, SharedImportDto } from '../data-access/share-contracts';
import { captures } from '../library/import-wording';
import { RecordLibraryStore } from '../library/record-library-store';
import { detailOf, nameOf, originOf, resultOf } from './share-wording';

/** What the dialog is opened with. */
export interface SharedFileData {
  readonly file: Blob;
  readonly name: string;

  /** What the service found in it. */
  readonly found: SharedFileDto;
}

/**
 * What is in a file somebody has handed over, before anything of it is taken over, and what came of that.
 *
 * Every capture that is new is chosen at first. One the library has already cannot be chosen, and neither can one that is damaged; both are
 * listed, so the numbers add up. The comparison needs its captures: whichever of them are there afterwards are in it.
 *
 * All texts are a stranger's. They are shown as texts and nothing else.
 */
@Component({
  selector: 'cx-shared-file-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="cx-dialog" (submit)="take($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-shared-title" class="cx-dialog-title">{{ found.title || data.name }}</h2>
        <p class="cx-dialog-subtitle">{{ origin }}</p>
      </header>

      <div class="cx-dialog-body">
        @if (result(); as result) {
          <p class="result" role="status">{{ said() }}</p>
          @if (result.errors.length > 0) {
            <ul class="errors">
              @for (error of result.errors; track $index) {
                <li>{{ error }}</li>
              }
            </ul>
          }
        } @else {
          @if (found.note) {
            <p class="note">{{ found.note }}</p>
          }

          <ul class="captures" aria-label="Captures in the file">
            @for (capture of found.captures; track capture.index) {
              <li>
                <label [class.off]="!free(capture.index)">
                  <input
                    type="checkbox"
                    [checked]="chosen().has(capture.index)"
                    [disabled]="busy() || !free(capture.index)"
                    (change)="toggle(capture.index)"
                  />
                  <span class="what">
                    <span class="name">{{ name(capture) }}</span>
                    @if (capture.problem) {
                      <span class="detail bad">{{ capture.problem }}</span>
                    } @else {
                      <span class="detail">{{ detail(capture) }}</span>
                      @if (capture.processor || capture.gpu) {
                        <span class="detail">{{ capture.processor }}{{ capture.processor && capture.gpu ? ', ' : '' }}{{ capture.gpu }}</span>
                      }
                    }
                  </span>
                  @if (capture.recordId) {
                    <span class="state">In your library</span>
                  } @else if (capture.averageFps) {
                    <span class="state">{{ capture.averageFps.toFixed(0) }} <small>fps</small></span>
                  }
                </label>
              </li>
            }
          </ul>

          @if (found.comparison; as comparison) {
            <label class="comparison">
              <input type="checkbox" [checked]="withComparison()" [disabled]="busy()" (change)="withComparison.set(!withComparison())" />
              <span class="what">
                <span class="name">Save the comparison “{{ comparison.name }}”</span>
                <span class="detail">{{ comparison.description || 'It opens in Comparison as its maker saw it.' }}</span>
              </span>
            </label>
          }

          @if (error(); as error) {
            <p class="bad" role="alert">{{ error }}</p>
          }
        }
      </div>

      <footer class="cx-dialog-actions">
        @if (result(); as result) {
          @if (!mode.compact() && result.comparisonId) {
            <button type="button" class="cx-button" (click)="openComparison(result.comparisonId)">Open the comparison</button>
          } @else if (!mode.compact() && result.recordIds.length > 0) {
            <button type="button" class="cx-button" (click)="openRecord(result.recordIds[0])">Show in Analysis</button>
          }
          <button type="button" class="cx-button primary" cdkFocusInitial (click)="ref.close()">Done</button>
        } @else {
          <button type="button" class="cx-button" (click)="ref.close()">{{ useful() ? 'Cancel' : 'Close' }}</button>
          @if (useful()) {
            <button type="submit" class="cx-button primary" cdkFocusInitial [disabled]="busy() || nothing()">{{ action() }}</button>
          }
        }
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
      gap: var(--cx-space-5);
      max-height: min(460px, 58vh);
      overflow-y: auto;
      font-size: var(--cx-text-12);
      scrollbar-width: thin;
    }

    ul {
      display: flex;
      flex-direction: column;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .note {
      overflow-wrap: anywhere;
      white-space: pre-line;
    }

    label {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-4);
      padding: var(--cx-space-3) var(--cx-space-3);
      border-radius: var(--cx-item-radius);
    }

    .captures li + li {
      border-top: 1px solid var(--cx-line);
    }

    label:hover:not(.off) {
      background: var(--cx-hover);
    }

    label.off .what {
      opacity: 0.7;
    }

    input {
      flex: none;
      margin: 2px 0 0;
      accent-color: var(--cx-accent);
    }

    .what {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: 1px;
      min-width: 0;
    }

    .name {
      overflow: hidden;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
    }

    .detail {
      overflow: hidden;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
    }

    .state {
      flex: none;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    .comparison {
      border: 1px solid var(--cx-line);
    }

    .errors {
      gap: 3px;
      overflow-wrap: anywhere;
    }

    .errors,
    .bad {
      color: var(--cx-alert-text);
    }
  `,
})
export class SharedFileDialog {
  protected readonly ref = inject(DialogRef);
  protected readonly data = inject<SharedFileData>(DIALOG_DATA);
  protected readonly mode = inject(AppMode);
  private readonly client = inject(ShareClient);
  private readonly library = inject(RecordLibraryStore);
  private readonly router = inject(Router);

  protected readonly found = this.data.found;
  protected readonly origin = originOf(this.found);
  protected readonly name = nameOf;
  protected readonly detail = detailOf;

  private readonly fresh = this.found.captures.filter((capture) => !capture.problem && !capture.recordId).map((capture) => capture.index);

  protected readonly chosen = signal<ReadonlySet<number>>(new Set(this.fresh));
  protected readonly withComparison = signal(!!this.found.comparison);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly result = signal<SharedImportDto | null>(null);

  /** Whether there is anything to take over at all. */
  protected readonly useful = computed(() => this.fresh.length > 0 || !!this.found.comparison);

  protected readonly nothing = computed(() => this.chosen().size === 0 && !this.withComparison());

  protected readonly said = computed(() => {
    const result = this.result();

    return result ? resultOf(result) : '';
  });

  protected readonly action = computed(() => {
    if (this.busy()) {
      return 'Importing…';
    }

    return this.chosen().size === 0 && this.withComparison() ? 'Save the comparison' : `Import ${captures(this.chosen().size)}`;
  });

  protected free(index: number): boolean {
    return this.fresh.includes(index);
  }

  protected toggle(index: number): void {
    this.chosen.update((chosen) => {
      const next = new Set(chosen);

      return next.delete(index) ? next : next.add(index);
    });
  }

  protected async take(event: Event): Promise<void> {
    event.preventDefault();

    if (this.busy() || this.nothing()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    // Closed now, nobody would hear what came of it.
    this.ref.disableClose = true;

    // Those that are there already go along: the comparison may be about them.
    const known = this.withComparison() ? this.found.captures.filter((capture) => capture.recordId).map((capture) => capture.index) : [];

    try {
      const result = await firstValueFrom(
        this.client.take(this.data.file, [...this.chosen(), ...known].sort((a, b) => a - b), this.withComparison()),
      );

      this.result.set(result);
    } catch (failure) {
      const said = failure instanceof HttpErrorResponse ? describeError(failure) : null;

      this.error.set(said?.detail ?? said?.title ?? 'The import failed.');
    } finally {
      this.busy.set(false);
      this.ref.disableClose = false;
    }
  }

  protected openComparison(id: string): void {
    this.ref.close();
    void this.router.navigate(['/comparison'], { queryParams: { set: id } });
  }

  protected openRecord(id: string): void {
    this.ref.close();
    this.library.select(id);
    void this.router.navigate(['/analysis']);
  }
}
