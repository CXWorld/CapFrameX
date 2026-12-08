import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { DIALOG_OPTIONS } from '../../ui/dialog/dialog';

/** What the dialog asks for. */
export interface NameDialogOptions {
  /** "Save as a set", "Name this capture". */
  readonly title: string;

  /** What it is about, under the title. */
  readonly subtitle?: string;

  /** The field's label. */
  readonly field: string;

  /** What is in the field when it opens. */
  readonly value?: string;

  /** What the field shows while it is empty. */
  readonly placeholder?: string;

  /** The button that takes the name, named for what it does. */
  readonly confirm: string;

  /** Whether an empty name is an answer: for a name that falls back to something when cleared. */
  readonly allowEmpty?: boolean;

  /** The longest name the service keeps. */
  readonly maxLength?: number;

  /**
   * Called with the name before the dialog closes; a sentence that comes back is shown under the
   * field and keeps the dialog open, so a refused save is said where it was asked for.
   */
  readonly submit?: (name: string) => Promise<string | null>;

  /** Where the focus goes when the dialog closes; where it was, if not given. */
  readonly returnFocusTo?: HTMLElement;
}

/**
 * A name, asked for in a dialog: the name of a saved set, or of a capture in this comparison.
 *
 * The dialog pattern of the kit (`ui/dialog`, `.cx-dialog*` in `controls.css`): the CDK traps the
 * focus and gives it back, Escape cancels, Enter takes the name.
 */
@Component({
  selector: 'cx-name-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form class="cx-dialog" (submit)="take($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-name-dialog-title" class="cx-dialog-title">{{ options.title }}</h2>
        @if (options.subtitle) {
          <p class="cx-dialog-subtitle">{{ options.subtitle }}</p>
        }
      </header>

      <div class="cx-dialog-body">
        <label class="cx-field">
          <span>{{ options.field }}</span>
          <input
            name="name"
            autocomplete="off"
            [value]="value()"
            [attr.placeholder]="options.placeholder ?? null"
            [attr.maxlength]="options.maxLength ?? null"
            (input)="value.set($any($event.target).value)"
          />
        </label>

        @if (error(); as error) {
          <p class="error" role="alert">{{ error }}</p>
        }
      </div>

      <footer class="cx-dialog-actions">
        <button type="button" class="cx-button" (click)="ref.close(null)">Cancel</button>
        <button type="submit" class="cx-button primary" [disabled]="busy() || !acceptable()">{{ options.confirm }}</button>
      </footer>
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    .error {
      color: var(--cx-alert-text);
    }
  `,
})
export class NameDialog {
  protected readonly ref = inject<DialogRef<string | null>>(DialogRef);
  protected readonly options = inject<NameDialogOptions>(DIALOG_DATA);

  protected readonly value = signal(this.options.value ?? '');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly acceptable = computed(() => this.options.allowEmpty === true || this.value().trim() !== '');

  protected async take(event: Event): Promise<void> {
    event.preventDefault();

    if (this.busy() || !this.acceptable()) {
      return;
    }

    const name = this.value().trim();

    if (!this.options.submit) {
      this.ref.close(name);

      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      const refused = await this.options.submit(name);

      if (refused) {
        this.error.set(refused);
      } else {
        this.ref.close(name);
      }
    } finally {
      this.busy.set(false);
    }
  }
}

/** Asks for a name; answers it, or nothing where the dialog was cancelled. */
export async function askName(dialog: Dialog, options: NameDialogOptions): Promise<string | null> {
  const ref = dialog.open<string | null, NameDialogOptions>(NameDialog, {
    ...DIALOG_OPTIONS,
    width: '400px',
    ariaLabelledBy: 'cx-name-dialog-title',
    restoreFocus: options.returnFocusTo ?? true,
    data: options,
  });

  return (await firstValueFrom(ref.closed)) ?? null;
}
