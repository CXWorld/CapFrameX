import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { describeError } from '../core/http/problem-details';
import { RecordDetailDto, RecordEdit, RecordSummaryDto } from '../data-access/contracts';
import { RecordChangesClient } from '../data-access/record-changes-client';
import { confirm } from '../ui/dialog/dialog';
import { deletePrompt } from './record-wording';

/** What the editor is opened with. */
export interface RecordEditData {
  readonly id: string;

  /** The record as the list has it, for the heading while the rest is read. */
  readonly summary?: RecordSummaryDto | null;
}

/** How the editor closed: saved with what the record now says, deleted, or nothing. */
export type RecordEditOutcome = { readonly kind: 'saved'; readonly detail: RecordDetailDto } | { readonly kind: 'deleted' } | null;

/** The fields the editor changes, as the user typed them. */
interface Fields {
  gameName: string;
  comment: string;
  processor: string;
  gpu: string;
  systemRam: string;
}

const EMPTY: Fields = { gameName: '', comment: '', processor: '', gpu: '', systemRam: '' };

/**
 * "Edit info": what a capture recorded about itself, corrected by hand.
 *
 * The game, the comment, and the processor, graphics card and memory as the user wants them named
 * - 1.x's custom CPU, GPU and RAM strings. The service writes them where the capture is: into its file, so they
 * travel with it and CapFrameX 1.x reads them too, or into the database. Only what changed is sent; an emptied field
 * clears the value.
 *
 * Delete is here as well, behind a confirmation: it is where 1.x had it, beside the record's info.
 * Opened through `RecordEditor`, which applies the outcome to the list.
 */
@Component({
  selector: 'cx-record-edit-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="cx-dialog" (submit)="save($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-record-edit-title" class="cx-dialog-title">Edit info</h2>
        <p class="cx-dialog-subtitle">{{ subtitle() }}</p>
      </header>

      <div class="cx-dialog-body">
        @if (loading()) {
          <p>Reading the capture…</p>
        } @else if (loaded()) {
          <label class="cx-field">
            <span>Game</span>
            <input #first name="gameName" [value]="fields().gameName" (input)="set('gameName', $event)" />
          </label>

          <label class="cx-field">
            <span>Comment</span>
            <textarea
              name="comment"
              rows="3"
              placeholder="Settings, scene, driver - what tells this capture apart"
              [value]="fields().comment"
              (input)="set('comment', $event)"
            ></textarea>
          </label>

          <label class="cx-field">
            <span>Processor</span>
            <input name="processor" [value]="fields().processor" (input)="set('processor', $event)" />
          </label>

          <label class="cx-field">
            <span>Graphics card</span>
            <input name="gpu" [value]="fields().gpu" (input)="set('gpu', $event)" />
          </label>

          <label class="cx-field">
            <span>Memory</span>
            <input name="systemRam" [value]="fields().systemRam" (input)="set('systemRam', $event)" />
          </label>

          <p class="note">
            {{
              !detail()?.source?.inDatabase
                ? 'Saved into the capture file, so it goes wherever the file goes.'
                : detail()?.source?.filePath
                  ? 'Saved in the database, with the capture. The file it came from stays as it is.'
                  : 'Saved in the database, with the capture.'
            }}
          </p>
        }

        @if (error(); as error) {
          <p class="error" role="alert">{{ error }}</p>
        }
      </div>

      <footer class="cx-dialog-actions">
        <button type="button" class="cx-button danger start" [disabled]="busy() || !loaded()" (click)="remove()">
          Delete…
        </button>
        <button type="button" class="cx-button" (click)="ref.close(null)">Cancel</button>
        <button type="submit" class="cx-button primary" [disabled]="busy() || !changed()">Save</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    .note {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
    }

    .error {
      color: var(--cx-alert-text);
    }
  `,
})
export class RecordEditDialog {
  protected readonly ref = inject<DialogRef<RecordEditOutcome>>(DialogRef);

  private readonly data = inject<RecordEditData>(DIALOG_DATA);
  private readonly client = inject(RecordChangesClient);
  private readonly dialog = inject(Dialog);
  private readonly injector = inject(Injector);
  private readonly first = viewChild<ElementRef<HTMLInputElement>>('first');

  protected readonly detail = signal<RecordDetailDto | null>(null);
  private readonly original = signal<Fields>(EMPTY);

  protected readonly fields = signal<Fields>(EMPTY);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly loaded = computed(() => this.detail() !== null);

  /** What the record is, under the heading: the file and when it was captured. */
  protected readonly subtitle = computed(() => {
    const summary = this.detail()?.summary ?? this.data.summary;

    const when = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });

    return summary ? `${summary.name} · ${when(summary.createdAt)}` : '';
  });

  /** The fields whose value differs from what the record says, as the patch sends them. */
  private readonly patch = computed<RecordEdit>(() => {
    const now = this.fields();
    const before = this.original();
    const patch: Record<string, string> = {};

    for (const key of Object.keys(now) as (keyof Fields)[]) {
      if (now[key].trim() !== before[key]) {
        patch[key] = now[key].trim();
      }
    }

    return patch;
  });

  protected readonly changed = computed(() => Object.keys(this.patch()).length > 0);

  constructor() {
    this.client.detail(this.data.id).subscribe({
      next: (detail) => {
        const fields: Fields = {
          gameName: detail.info.gameName ?? detail.summary.gameName ?? '',
          comment: detail.info.comment ?? '',
          processor: detail.info.processor ?? '',
          gpu: detail.info.gpu ?? '',
          systemRam: detail.info.systemRam ?? '',
        };

        this.detail.set(detail);
        this.original.set(fields);
        this.fields.set(fields);
        this.loading.set(false);

        // The dialog opened with only its buttons to focus; the first field is what it is for.
        afterNextRender(() => this.first()?.nativeElement.focus(), { injector: this.injector });
      },
      error: (failure: unknown) => {
        this.loading.set(false);
        this.error.set(explain(failure));
      },
    });
  }

  protected set(field: keyof Fields, event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLTextAreaElement).value;

    this.fields.update((fields) => ({ ...fields, [field]: value }));
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();

    if (this.busy() || !this.changed()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      const detail = await firstValueFrom(this.client.edit(this.data.id, this.patch()));

      this.ref.close({ kind: 'saved', detail });
    } catch (failure) {
      this.error.set(explain(failure));
    } finally {
      this.busy.set(false);
    }
  }

  /** Asks first, over this dialog: a "no" comes back to the editor as it was. */
  protected async remove(): Promise<void> {
    const summary = this.detail()?.summary ?? this.data.summary;

    if (!summary || !(await confirm(this.dialog, deletePrompt(summary)))) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      await firstValueFrom(this.client.remove(this.data.id));
      this.ref.close({ kind: 'deleted' });
    } catch (failure) {
      this.error.set(explain(failure));
    } finally {
      this.busy.set(false);
    }
  }
}

/** A failure in one sentence, the service's own words where it gave some. */
function explain(failure: unknown): string {
  if (!(failure instanceof HttpErrorResponse)) {
    return 'Something went wrong.';
  }

  const described = describeError(failure);

  return described.detail ? `${described.title} ${described.detail}` : described.title;
}
