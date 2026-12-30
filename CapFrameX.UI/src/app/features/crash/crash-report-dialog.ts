import { DIALOG_DATA, Dialog, DialogRef } from '@angular/cdk/dialog';
import { DatePipe } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, Injector, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { describeError } from '../../core/http/problem-details';
import { silently } from '../../core/http/silent';
import { CrashReportDto } from '../../data-access/crash-report';
import { openDialog } from '../../ui/dialog/dialog';

/** Asks what becomes of a report. */
export function openCrashReport(injector: Injector, report: CrashReportDto): DialogRef<unknown, CrashReportDialog> {
  return openDialog(injector.get(Dialog), CrashReportDialog, {
    width: '560px',
    ariaLabelledBy: 'cx-crash-title',
    autoFocus: '[cdkFocusInitial]',
    data: report,
  });
}

/**
 * CapFrameX ended with an error, and the user says whether its report is sent.
 *
 * All of it can be read here before, word for word as it would leave the PC. The focus is in the field for a comment, so that Enter
 * pressed out of habit sends nothing. "Do not send" throws the report away; closing the dialog any other way is no answer, and
 * the next start asks again.
 */
@Component({
  selector: 'cx-crash-report-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe],
  template: `
    <form class="cx-dialog" (submit)="send($event)">
      <header class="cx-dialog-header">
        <h2 id="cx-crash-title" class="cx-dialog-title">{{ sent() ? 'The report was sent' : ofTheWindow ? 'The window of CapFrameX had an error' : 'CapFrameX ended with an error' }}</h2>
        <p class="cx-dialog-subtitle">{{ report.createdUtc | date: "d MMM y 'at' HH:mm" }} · Version {{ report.appVersion }}</p>
      </header>

      @if (sent()) {
        <div class="cx-dialog-body">
          <p>Thank you. If you ask for help with this error, name the number of the report:</p>
          <p class="number">{{ report.reportId }}</p>
        </div>
        <footer class="cx-dialog-actions">
          <button #close type="button" class="cx-button primary" (click)="ref.close()">Close</button>
        </footer>
      } @else {
        <div class="cx-dialog-body">
          <p>
            A report helps to find out why. It goes to CapFrameX' server only if you send it, and is deleted there after 90 days. Your captures
            and settings are not in it. The log names games and files.
          </p>

          <details>
            <summary>What would be sent</summary>
            <!-- A region of its own that can be scrolled needs a stop for the keyboard. -->
            <pre tabindex="0" role="region" aria-label="The report">{{ text }}</pre>
          </details>

          <label class="cx-field">
            <span>What did you do before it happened? (optional)</span>
            <textarea cdkFocusInitial rows="3" maxlength="4000" [value]="comment()" (input)="comment.set($any($event.target).value)"></textarea>
          </label>

          @if (error(); as error) {
            <p class="error" role="alert">{{ error }}</p>
          }
        </div>
        <footer class="cx-dialog-actions">
          <button type="button" class="cx-button" [disabled]="busy()" (click)="discard()">Do not send</button>
          <button type="submit" class="cx-button primary" [disabled]="busy()">{{ busy() ? 'Sending…' : 'Send the report' }}</button>
        </footer>
      }
    </form>
  `,
  styles: `
    :host {
      display: block;
    }

    summary {
      width: fit-content;
      color: var(--cx-text);
      cursor: pointer;
    }

    pre {
      max-height: 240px;
      margin: var(--cx-space-3) 0 0;
      padding: var(--cx-space-4);
      overflow: auto;
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius-sm);
      background: var(--cx-bg-subtle);
      color: var(--cx-text);
      font-size: var(--cx-text-11);
      user-select: text;
    }

    .number {
      color: var(--cx-text);
      font-variant-numeric: tabular-nums;
      user-select: all;
    }

    .error {
      color: var(--cx-alert-text);
    }
  `,
})
export class CrashReportDialog {
  protected readonly ref = inject<DialogRef<unknown>>(DialogRef);
  protected readonly report = inject<CrashReportDto>(DIALOG_DATA);

  /** The service went on without it. */
  protected readonly ofTheWindow = this.report.component === 'desktop';

  private readonly http = inject(HttpClient);
  private readonly injector = inject(Injector);
  private readonly close = viewChild<ElementRef<HTMLButtonElement>>('close');

  protected readonly text = [
    `Number: ${this.report.reportId}`,
    `Time: ${this.report.createdUtc}`,
    `Version: ${this.report.appVersion}`,
    `Part: ${this.report.component}`,
    `System: ${this.report.os}`,
    '',
    this.report.error,
    ...(this.report.log ? ['', 'Log:', this.report.log] : []),
  ].join('\n');

  protected readonly comment = signal('');
  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly error = signal<string | null>(null);

  protected async send(event: Event): Promise<void> {
    event.preventDefault();

    if (this.busy() || this.sent()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      await firstValueFrom(
        this.http.post(`/api/crash-report/${this.report.reportId}/send`, { comment: this.comment().trim() || null }, { context: silently() }),
      );
      this.sent.set(true);

      // The button that had the focus is gone.
      afterNextRender(() => this.close()?.nativeElement.focus(), { injector: this.injector });
    } catch (failure) {
      const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;
      this.error.set(described ? [described.title, described.detail].filter(Boolean).join(' ') : String(failure));
    } finally {
      this.busy.set(false);
    }
  }

  protected discard(): void {
    // Not waited for: if the service does not hear it, the next start asks again.
    this.http.delete(`/api/crash-report/${this.report.reportId}`, { context: silently() }).subscribe({ error: () => undefined });
    this.ref.close();
  }
}
