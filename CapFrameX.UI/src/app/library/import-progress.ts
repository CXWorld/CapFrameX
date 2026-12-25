import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';

import { ImportRun } from './import-run';
import { ending, fileName, outcome } from './import-wording';

/**
 * The import that runs, or what came of it: how many came, how many were there already, and which failed and why.
 *
 * Shows nothing where there is neither. `brief` is for the record list, which has no room for the files that failed: it names the
 * first of them, and the settings all.
 */
@Component({
  selector: 'cx-import-progress',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (import.running()) {
      <p class="line">
        <span>{{ run().total === 0 ? 'Looking for captures…' : 'Importing captures' }}</span>
        @if (run().total > 0) {
          <span class="number">{{ position() }}</span>
        }
      </p>
      <div
        class="bar"
        role="progressbar"
        aria-label="Import"
        aria-valuemin="0"
        [attr.aria-valuemax]="run().total || null"
        [attr.aria-valuenow]="run().total ? run().done : null"
        [attr.aria-valuetext]="run().total ? position() : 'Looking for captures'"
      >
        <span [style.width.%]="percent()"></span>
      </div>
      @if (run().waiting) {
        <p>Waiting until the capture is done, so that it is not disturbed.</p>
      } @else if (run().failed > 0) {
        <p>{{ run().failed }} failed so far.</p>
      }
    } @else if (import.ended()) {
      <div role="status">
        <p class="line title">{{ ending() }}</p>
        @if (run().error; as error) {
          <p class="error">{{ error }}</p>
        }
        @if (run().total > 0) {
          <p>{{ outcome() }}</p>
        }
        @if (run().state !== 'finished' && run().imported > 0) {
          <p>What was imported stays. The rest is where it was, in its files.</p>
        }
      </div>

      @if (run().failures.length > 0) {
        @if (brief()) {
          <p class="error" [title]="run().failures[0].file">{{ name(run().failures[0].file) }}: {{ run().failures[0].reason }}</p>
        } @else {
          <!-- A list that scrolls has to be reached with the keyboard. -->
          <ul class="failures" tabindex="0" aria-label="Files that could not be imported">
            @for (failure of run().failures; track failure.file) {
              <li [title]="failure.file">
                <span class="file">{{ name(failure.file) }}</span>
                <span>{{ failure.reason }}</span>
              </li>
            }
            @if (run().failed > run().failures.length) {
              <li>and {{ run().failed - run().failures.length }} more, which are in the log.</li>
            }
          </ul>
        }
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      line-height: 1.45;
    }

    :host:empty {
      display: none;
    }

    .line {
      display: flex;
      justify-content: space-between;
      gap: var(--cx-space-4);
      color: var(--cx-text);
      font-weight: var(--cx-weight-medium);
    }

    .number {
      color: var(--cx-text-muted);
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-normal);
      white-space: nowrap;
    }

    .bar {
      height: 6px;
      overflow: hidden;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
    }

    .bar span {
      display: block;
      height: 100%;
      border-radius: inherit;
      background: var(--cx-accent);
      transition: width 200ms linear;
    }

    .error {
      color: var(--cx-alert-text);
      overflow-wrap: anywhere;
    }

    .failures {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-2);
      max-height: 168px;
      margin: 0;
      padding: var(--cx-space-3) var(--cx-space-4);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius);
      overflow-y: auto;
      list-style: none;
      scrollbar-width: thin;
    }

    .failures li {
      display: flex;
      flex-direction: column;
      overflow-wrap: anywhere;
    }

    .file {
      color: var(--cx-text);
    }

    @media (prefers-reduced-motion: reduce) {
      .bar span {
        transition: none;
      }
    }
  `,
})
export class ImportProgress {
  protected readonly import = inject(ImportRun);
  protected readonly run = this.import.run;

  /** For the record list: names the first file that failed, not all. */
  readonly brief = input(false);

  protected readonly position = computed(
    () => `${this.run().done.toLocaleString('en-US')} of ${this.run().total.toLocaleString('en-US')}`,
  );

  /** By size rather than by number: one long capture takes as long as fifty short ones. */
  protected readonly percent = computed(() => {
    const { doneBytes, totalBytes } = this.run();

    return totalBytes > 0 ? Math.min(100, (100 * doneBytes) / totalBytes) : 0;
  });

  protected readonly ending = computed(() => ending(this.run()));
  protected readonly outcome = computed(() => outcome(this.run()));
  protected readonly name = fileName;
}
