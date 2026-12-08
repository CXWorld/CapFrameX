import { DIALOG_DATA, Dialog, DialogConfig, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/**
 * The options every dialog of the application opens with.
 *
 * The behaviour is the CDK's; this is where it meets the look in `controls.css`: the pane and the
 * backdrop get their classes, the width stays inside a small window, and the focus goes to the
 * first field or button and back to where it was when the dialog closes. Spread it under a
 * dialog's own options:
 *
 *     dialog.open(SomeDialog, { ...DIALOG_OPTIONS, width: '420px', data })
 */
export const DIALOG_OPTIONS = {
  panelClass: 'cx-dialog-pane',
  backdropClass: 'cx-dialog-backdrop',
  maxWidth: 'calc(100vw - 32px)',
  autoFocus: 'first-tabbable',
  restoreFocus: true,
} satisfies DialogConfig;

/** What a confirmation asks. */
export interface ConfirmOptions {
  /** The question, short: "Delete this capture?" */
  readonly title: string;

  /** What will happen, in a sentence or two. */
  readonly message: string;

  /** The button that does it, named for what it does: "Delete", not "OK". */
  readonly confirm: string;

  /** Whether doing it destroys something, which turns the button red. */
  readonly danger?: boolean;

  /** Where the focus goes when the dialog closes; where it was, if not given. */
  readonly returnFocusTo?: HTMLElement;
}

/**
 * A question with two answers.
 *
 * The answer that does nothing has the focus, so Enter pressed out of habit does not delete
 * anything; the other is named for what it does. Open it through `confirm`.
 */
@Component({
  selector: 'cx-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-dialog' },
  template: `
    <header class="cx-dialog-header">
      <h2 id="cx-confirm-title" class="cx-dialog-title">{{ options.title }}</h2>
    </header>
    <div id="cx-confirm-message" class="cx-dialog-body">{{ options.message }}</div>
    <footer class="cx-dialog-actions">
      <button type="button" class="cx-button" cdkFocusInitial (click)="ref.close(false)">Cancel</button>
      <button
        type="button"
        class="cx-button"
        [class.danger]="options.danger"
        [class.primary]="!options.danger"
        (click)="ref.close(true)"
      >
        {{ options.confirm }}
      </button>
    </footer>
  `,
})
export class ConfirmDialog {
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  protected readonly options = inject<ConfirmOptions>(DIALOG_DATA);
}

/** Asks, and answers whether the user confirmed. Closing the dialog any other way is a no. */
export async function confirm(dialog: Dialog, options: ConfirmOptions): Promise<boolean> {
  const ref = dialog.open<boolean, ConfirmOptions>(ConfirmDialog, {
    ...DIALOG_OPTIONS,
    width: '400px',
    // The CDK's container is the dialog to a screen reader: its role and labels are set here.
    role: 'alertdialog',
    ariaLabelledBy: 'cx-confirm-title',
    ariaDescribedBy: 'cx-confirm-message',
    autoFocus: '[cdkFocusInitial]',
    restoreFocus: options.returnFocusTo ?? true,
    data: options,
  });

  return (await firstValueFrom(ref.closed)) === true;
}
