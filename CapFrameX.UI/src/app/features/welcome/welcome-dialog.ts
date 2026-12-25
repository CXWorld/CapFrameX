import { Dialog, DialogRef } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';

import { describeError } from '../../core/http/problem-details';
import { AppSettings } from '../../core/settings/app-settings';
import { AppMode } from '../../core/shell/app-mode';
import { APP_MODES, findAppMode } from '../../core/shell/app-modes';
import { START_MODE } from '../../core/host/start-mode';
import { AppModeName } from '../../data-access/window-settings';
import { ImportProgress } from '../../library/import-progress';
import { ImportRun } from '../../library/import-run';
import { captures, fileSize } from '../../library/import-wording';
import { openDialog } from '../../ui/dialog/dialog';
import { Icon } from '../../ui/icon/icon';
import { Logo } from '../../ui/logo/logo';

/** Opens the page of the first start over whichever view there is. */
export function openWelcome(injector: Injector): DialogRef<unknown, WelcomeDialog> {
  return openDialog(injector.get(Dialog), WelcomeDialog, {
    width: '600px',
    ariaLabelledBy: 'cx-welcome-title',
    // Escape is "Skip", which the dialog has to hear of; a click beside it is no answer.
    disableClose: true,
    autoFocus: '[cdkFocusInitial]',
  });
}

/**
 * The first start of CapFrameX 2.0: how the window opens, and whether the captures of 1.x come into the database.
 *
 * Asked once. "Start" and "Skip" are both an answer, and the service remembers that there was one; closing the window is none, and
 * the next start asks again. The second question is there only where the service has found captures, which on Linux is seldom.
 *
 * No folder is named by this page. It asks for "everything you suggested", and what that is the service knows
 * (Windows service plan 4, rule 2).
 *
 * An import goes on here with how far it is, and in the background if the user wants to get on: the record list and the settings
 * show it then.
 */
@Component({
  selector: 'cx-welcome-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // The radio buttons that are not chosen are out of the tab order, as the browser has it: the dialog's focus trap looks for the
  // first control by itself, and would come back to one of them.
  imports: [Icon, ImportProgress, Logo],
  host: { '(keydown.escape)': 'leave($event)' },
  template: `
    <form class="cx-dialog" (submit)="take($event)">
      <header class="cx-dialog-header">
        <cx-logo [size]="28" />
        <div>
          <h2 id="cx-welcome-title" class="cx-dialog-title">{{ importing() ? 'Your captures' : 'Welcome to CapFrameX' }}</h2>
          <p class="cx-dialog-subtitle">{{ subtitle() }}</p>
        </div>
      </header>

      @if (importing()) {
        <div class="cx-dialog-body">
          <cx-import-progress />
          @if (import.running()) {
            <p>
              The import goes on when you leave this page or close the window. How far it is, you find in Settings, Paths and
              storage.
            </p>
          }
          @if (import.refusal(); as refusal) {
            <p class="error" role="alert">{{ refusal }}</p>
          }
        </div>

        <footer class="cx-dialog-actions">
          @if (import.running()) {
            <button type="button" class="cx-button start" (click)="import.stop()">Stop the import</button>
            <button #next type="button" class="cx-button primary" (click)="ref.close()">Continue in the background</button>
          } @else {
            <button #next type="button" class="cx-button primary" (click)="done()">Done</button>
          }
        </footer>
      } @else {
        <div class="cx-dialog-body">
          <fieldset>
            <legend>How should CapFrameX open?</legend>
            <div class="modes">
              @for (profile of modes; track profile.id) {
                <label class="choice" [class.chosen]="profile.id === mode()">
                  <input
                    type="radio"
                    name="mode"
                    [value]="profile.id"
                    [checked]="profile.id === mode()"
                    [attr.tabindex]="profile.id === mode() ? null : -1"
                    [attr.cdkFocusInitial]="profile.id === 'full' ? '' : null"
                    [attr.aria-describedby]="'cx-welcome-' + profile.id"
                    (change)="mode.set(profile.id)"
                  />
                  <cx-icon [name]="profile.icon" [size]="20" />
                  <span class="name">{{ profile.label }}</span>
                  <span [id]="'cx-welcome-' + profile.id" class="about">{{ profile.description }}</span>
                </label>
              }
            </div>
            <p class="hint">
              @if (started && started.id !== mode()) {
                This window was started in the {{ started.label }} mode and stays in it. Your choice counts from the next start.
              } @else {
                You can change this at any time in Settings, Appearance.
              }
            </p>
          </fieldset>

          @if (import.sources().length > 0) {
            <fieldset>
              <legend>{{ fromEarlier() ? 'Take over your captures from CapFrameX 1.x?' : 'Take over the captures that are there?' }}</legend>
              <ul class="sources">
                @for (source of import.sources(); track source.path) {
                  <li>
                    <span class="path">{{ source.path }}</span>
                    <span>{{ captures(source.captureCount) }} · {{ size(source.bytes) }}</span>
                  </li>
                }
              </ul>
              <div class="answers">
                <label class="choice row" [class.chosen]="taking()">
                  <input
                    type="radio"
                    name="import"
                    value="yes"
                    [checked]="taking()"
                    [attr.tabindex]="taking() ? null : -1"
                    [disabled]="import.tooLarge()"
                    aria-describedby="cx-welcome-yes"
                    (change)="wanted.set(true)"
                  />
                  <span class="name">Yes, into the database</span>
                  <span id="cx-welcome-yes" class="about">
                    @if (import.tooLarge()) {
                      They need about {{ size(import.databaseBytes()) }}, and only {{ size(import.freeBytes() ?? 0) }} are free on its drive.
                    } @else {
                      Takes about {{ size(import.databaseBytes()) }} there. Your files stay as they are, where they are.
                    }
                  </span>
                </label>
                <label class="choice row" [class.chosen]="!taking()">
                  <input
                    type="radio"
                    name="import"
                    value="no"
                    [checked]="!taking()"
                    [attr.tabindex]="taking() ? -1 : null"
                    aria-describedby="cx-welcome-no"
                    (change)="wanted.set(false)"
                  />
                  <span class="name">Not now</span>
                  <span id="cx-welcome-no" class="about">
                    Nothing is copied. You can do it later in Settings, Paths and storage.
                  </span>
                </label>
              </div>
            </fieldset>
          } @else if (!import.settled()) {
            <p role="status">Looking for captures from CapFrameX 1.x…</p>
          }

          @if (error(); as error) {
            <p class="error" role="alert">{{ error }}</p>
          }
        </div>

        <footer class="cx-dialog-actions">
          <button type="button" class="cx-button ghost start" [disabled]="busy()" (click)="skip()">Skip</button>
          <button type="submit" class="cx-button primary" [disabled]="busy() || !import.settled()">
            {{ taking() ? 'Import and start' : 'Start' }}
          </button>
        </footer>
      }
    </form>
  `,
  styles: `
    :host {
      display: block;
      container-type: inline-size;
    }

    .cx-dialog-header {
      flex-direction: row;
      align-items: center;
      gap: var(--cx-space-5);
    }

    .cx-dialog-header div {
      min-width: 0;
    }

    .cx-dialog-subtitle {
      white-space: normal;
    }

    .cx-dialog-body {
      gap: var(--cx-space-7);
      scrollbar-width: thin;
    }

    fieldset {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      min-width: 0;
      margin: 0;
      padding: 0;
      border: 0;
    }

    legend {
      margin-bottom: var(--cx-space-3);
      padding: 0;
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-semibold);
    }

    .modes {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: var(--cx-space-3);
    }

    .answers {
      display: grid;
      gap: var(--cx-space-2);
    }

    .choice {
      position: relative;
      display: flex;
      flex-direction: column;
      gap: 3px;
      padding: var(--cx-space-4);
      border: 1px solid var(--cx-line-strong);
      border-radius: var(--cx-radius);
      color: var(--cx-text-muted);
      cursor: pointer;
    }

    .choice:hover {
      background: var(--cx-hover);
    }

    .choice.chosen {
      border-color: var(--cx-accent);
      background: var(--cx-select-bg);
    }

    /* The control is the card; the circle in it is what says so at a glance. */
    .choice input {
      position: absolute;
      top: var(--cx-space-4);
      right: var(--cx-space-4);
      width: 15px;
      height: 15px;
      margin: 0;
      accent-color: var(--cx-accent);
    }

    .choice:has(input:focus-visible) {
      outline: 2px solid var(--cx-accent);
      outline-offset: 2px;
    }

    .choice input:focus-visible {
      outline: none;
    }

    .choice:has(input:disabled) {
      cursor: default;
    }

    .choice:has(input:disabled) .name {
      color: var(--cx-text-muted);
    }

    .name {
      padding-right: var(--cx-space-7);
      color: var(--cx-text);
      font-weight: var(--cx-weight-medium);
    }

    .about,
    .hint {
      font-size: var(--cx-text-11);
      line-height: 1.45;
    }

    .sources {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-2);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .sources li {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 0 var(--cx-space-4);
    }

    .path {
      min-width: 0;
      color: var(--cx-text);
      overflow-wrap: anywhere;
    }

    .error {
      color: var(--cx-alert-text);
    }

    /*
     * The compact windows: one under the other, each a line and its explanation. Closer together, so that both answers to the
     * second question are in sight: a "yes" that is chosen beforehand must not have its "no" below the edge.
     */
    @container (max-width: 480px) {
      .cx-dialog {
        max-height: calc(100vh - 20px);
      }

      .cx-dialog-header {
        padding-block: var(--cx-space-5) var(--cx-space-3);
      }

      .cx-dialog-actions {
        padding-block: var(--cx-space-4);
      }

      .choice {
        padding-block: 6px;
      }

      .choice input {
        top: 8px;
      }

      fieldset {
        gap: var(--cx-space-2);
      }

      legend {
        margin-bottom: var(--cx-space-2);
      }

      .sources {
        gap: 0;
      }

      .modes {
        grid-template-columns: minmax(0, 1fr);
        gap: var(--cx-space-2);
      }

      .modes .choice {
        display: grid;
        grid-template-columns: auto minmax(0, 1fr);
        gap: 0 var(--cx-space-4);
        align-items: center;
      }

      .modes .about {
        grid-column: 2;
      }

      .cx-dialog-body {
        gap: var(--cx-space-5);
        padding-bottom: var(--cx-space-4);
      }
    }
  `,
})
export class WelcomeDialog {
  protected readonly ref = inject(DialogRef);
  protected readonly import = inject(ImportRun);

  private readonly settings = inject(AppSettings);
  private readonly appMode = inject(AppMode);
  private readonly injector = inject(Injector);
  private readonly next = viewChild<ElementRef<HTMLButtonElement>>('next');

  protected readonly modes = APP_MODES;

  /** The mode a start parameter named for this window, which it keeps. */
  protected readonly started = findAppMode(inject(START_MODE));

  /** The answers. */
  protected readonly mode = signal<AppModeName>('full');
  protected readonly wanted = signal(true);

  protected readonly taking = computed(() => this.wanted() && this.import.sources().length > 0 && !this.import.tooLarge());

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** Whether the questions are answered and the import is what the page is about. */
  protected readonly importing = signal(false);

  protected readonly fromEarlier = computed(() => this.import.sources().some((source) => source.origin.startsWith('CapFrameX 1')));

  protected readonly subtitle = computed(() => {
    if (this.importing()) {
      return this.import.running() ? 'They are copied into the database.' : 'You can start now.';
    }

    return this.import.sources().length > 0 ? 'Two questions before you start.' : 'One question before you start.';
  });

  protected readonly captures = captures;
  protected readonly size = fileSize;

  constructor() {
    this.import.watch();

    // Answered in another window: there is nothing left to ask in this one.
    effect(() => {
      if (this.settings.settings()?.welcome?.answered && !this.importing() && !this.busy()) {
        this.ref.close();
      }
    });
  }

  /** "Start": remembers the answers, and begins the import if there is to be one. */
  protected async take(event: Event): Promise<void> {
    event.preventDefault();

    if (this.busy() || this.importing() || !this.import.settled()) {
      return;
    }

    const wanted = this.taking();

    if (!(await this.answer({ mode: this.mode(), wanted }))) {
      return;
    }

    if (!wanted) {
      this.ref.close();

      return;
    }

    this.importing.set(true);
    this.busy.set(false);
    await this.import.start();
    this.focusNext();
  }

  /** "Skip", and Escape: the full window, nothing imported, and not asked again. */
  protected async skip(): Promise<void> {
    if (!this.busy() && (await this.answer({ wanted: false }))) {
      this.ref.close();
    }
  }

  protected leave(event: Event): void {
    event.preventDefault();

    if (!this.importing()) {
      void this.skip();
    } else if (this.import.running()) {
      this.ref.close();
    } else {
      this.done();
    }
  }

  protected done(): void {
    this.import.dismiss();
    this.ref.close();
  }

  /**
   * Tells the service in one go, so that it has both or neither. The mode of this window follows what the service says
   * (`AppMode`), unless a start parameter named one.
   *
   * With an import, the mark that the user was asked about it is the import's own, at its end: one that breaks off is offered again.
   */
  private async answer(answers: { readonly mode?: AppModeName; readonly wanted: boolean }): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);

    try {
      await this.settings.save({
        welcome: { answered: true },
        ...(answers.mode === undefined ? {} : { window: { mode: answers.mode } }),
        ...(answers.wanted ? {} : { import: { offered: true } }),
      });

      return true;
    } catch (failure) {
      const described = failure instanceof HttpErrorResponse ? describeError(failure) : null;

      this.error.set(described ? [described.title, described.detail].filter(Boolean).join(' ') : 'The service did not answer. Try again.');
      this.busy.set(false);

      return false;
    }
  }

  /** The button that had the focus is gone; the one in its place gets it. */
  private focusNext(): void {
    afterNextRender(() => this.next()?.nativeElement.focus(), { injector: this.injector });
  }
}
