import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { ErrorSurface } from '../core/http/error-surface';
import { describeError } from '../core/http/problem-details';
import { RecordDetailDto } from '../data-access/contracts';
import { RecordChangesClient } from '../data-access/record-changes-client';
import { DIALOG_OPTIONS, confirm } from '../ui/dialog/dialog';
import { RecordEditData, RecordEditDialog, RecordEditOutcome } from './record-edit-dialog';
import { RecordLibraryStore } from './record-library-store';
import { deletePrompt } from './record-wording';

/** A change to one record this window made. */
export interface RecordChange {
  readonly id: string;
  readonly kind: 'saved' | 'deleted';

  /** What the record says after a save. */
  readonly detail?: RecordDetailDto;
}

/** Where the focus goes once a dialog closes, if not where it was. */
export interface RecordEditorOptions {
  readonly returnFocusTo?: HTMLElement;
}

/**
 * Edits and deletes records, from wherever a record is shown.
 *
 * The list opens it from its context menu, F2 and Delete; a view opens it for the record it shows -
 * the analysis view's "Edit info":
 *
 *     const editor = inject(RecordEditor);
 *     const outcome = await editor.edit(library.selectedId()!);  // 'saved', 'deleted' or null
 *
 * Either way the list shows the change at once (`RecordLibraryStore.replace` and `forget`), before
 * the service's `records.changed` reloads it. `lastChange` says what changed, for a view that holds
 * more of a record than the list does - the analysis view's detail and numbers - and reads it again.
 */
@Injectable({ providedIn: 'root' })
export class RecordEditor {
  private readonly dialog = inject(Dialog);
  private readonly store = inject(RecordLibraryStore);
  private readonly client = inject(RecordChangesClient);
  private readonly errors = inject(ErrorSurface);

  /** The last change made here, or nothing yet. */
  readonly lastChange = signal<RecordChange | null>(null);

  /** Opens "Edit info" for a record, and answers how it closed. */
  async edit(id: string, options: RecordEditorOptions = {}): Promise<'saved' | 'deleted' | null> {
    const ref = this.dialog.open<RecordEditOutcome, RecordEditData>(RecordEditDialog, {
      ...DIALOG_OPTIONS,
      width: '440px',
      ariaLabelledBy: 'cx-record-edit-title',
      restoreFocus: options.returnFocusTo ?? true,
      data: { id, summary: this.store.records().find((record) => record.id === id) ?? null },
    });

    const outcome = (await firstValueFrom(ref.closed)) ?? null;

    if (outcome?.kind === 'saved') {
      this.store.replace(outcome.detail.summary);
      this.lastChange.set({ id, kind: 'saved', detail: outcome.detail });
    } else if (outcome?.kind === 'deleted') {
      this.deleted(id);
    }

    return outcome?.kind ?? null;
  }

  /** Asks, then deletes a record; answers whether it was deleted. */
  async remove(id: string, options: RecordEditorOptions = {}): Promise<boolean> {
    const summary =
      this.store.records().find((record) => record.id === id) ??
      (this.store.selected()?.id === id ? this.store.selected() : null) ??
      (await firstValueFrom(this.client.detail(id)).catch(() => null))?.summary;

    if (!summary || !(await confirm(this.dialog, deletePrompt(summary, options.returnFocusTo)))) {
      return false;
    }

    try {
      await firstValueFrom(this.client.remove(id));
    } catch (failure) {
      // No dialog is open any more to say it in place.
      if (failure instanceof HttpErrorResponse) {
        this.errors.report(describeError(failure));
      }

      return false;
    }

    this.deleted(id);

    return true;
  }

  private deleted(id: string): void {
    this.store.forget(id);
    this.lastChange.set({ id, kind: 'deleted' });
  }
}
