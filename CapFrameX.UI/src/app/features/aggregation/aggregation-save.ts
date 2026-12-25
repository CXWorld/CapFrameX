import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { formatDuration, formatFrames } from './aggregation-model';
import { AggregationStore } from './aggregation-store';

/** A pair of the card's list. */
interface Fact {
  readonly label: string;
  readonly value: string;
}

/**
 * What "Save as new record" writes, and what the last save did.
 *
 * The record goes into the database, and the library lists it before the service answers. The card then offers to open it in
 * Analysis. Where the database does not take it, the service writes a file, and the card says which and why.
 */
@Component({
  selector: 'cx-aggregation-save',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { class: 'cx-aggregation-save' },
  template: `
    <div class="card-h">
      <cx-icon name="file-description" [size]="15" />
      <h2>New record</h2>
    </div>

    <p class="about">
      Saved in the database, as every capture is: the runs that count, one after the other, and the system of the
      first capture.
    </p>

    @if (facts().length > 0) {
      <dl>
        @for (fact of facts(); track fact.label) {
          <dt>{{ fact.label }}</dt>
          <dd>{{ fact.value }}</dd>
        }
      </dl>
    }

    @if (store.saveError(); as error) {
      <p class="failure" role="alert">{{ error }}</p>
    }

    <div class="saved" role="status">
      @if (store.saved(); as saved) {
        <p class="what"><i class="dot"></i>Saved at {{ time(saved.at) }} · {{ saved.message }}</p>
        @if (saved.fileName) {
          <p class="file">{{ saved.problem }} So it is a file in the capture folder:</p>
          <p class="file" [attr.title]="saved.fileName">{{ saved.fileName }}</p>
        }
        @if (saved.recordId; as id) {
          <a class="open" href="/analysis" (click)="open($event, id)">
            Open in Analysis
            <cx-icon name="arrow-up-right" [size]="13" />
          </a>
        } @else {
          <p class="file">The library lists it as soon as the service has read it.</p>
        }
      }
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      min-height: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .card-h {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h2 {
      flex: 1;
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .about {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    dl {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr);
      gap: 5px var(--cx-space-4);
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    dd {
      color: var(--cx-text);
      font-weight: var(--cx-weight-medium);
      text-align: right;
    }

    .failure {
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
      line-height: 1.45;
    }

    .saved {
      display: flex;
      flex-direction: column;
      gap: 3px;
      min-width: 0;
      margin-top: auto;
    }

    .saved:not(:empty) {
      padding-top: var(--cx-space-4);
      border-top: 1px solid var(--cx-line);
    }

    .what {
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-medium);
    }

    .dot {
      display: inline-block;
      width: 7px;
      height: 7px;
      margin-right: 6px;
      border-radius: 50%;
      background: var(--cx-good);
      vertical-align: 1px;
    }

    .file {
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .open {
      display: inline-flex;
      align-items: center;
      gap: 2px;
      align-self: flex-start;
      margin-top: 3px;
      color: var(--cx-text-accent);
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-medium);
      text-decoration: none;
    }

    .open:hover {
      text-decoration: underline;
    }
  `,
})
export class AggregationSave {
  protected readonly store = inject(AggregationStore);

  /** What the record would hold: the runs, their length, the system it names. */
  protected readonly facts = computed<Fact[]>(() => {
    const preview = this.store.preview();
    const result = this.store.result();

    if (!preview?.canAggregate || !result) {
      return [];
    }

    const left = preview.counted - result.runs;
    const first = preview.runs.find((run) => !run.leftOut)?.record;
    const facts: Fact[] = [
      {
        label: 'Runs',
        value: `${result.runs} captures${left > 0 ? `, without ${left === 1 ? 'the outlier' : `${left} outliers`}` : ''}`,
      },
      { label: 'Length', value: `${formatDuration(result.durationSeconds)} · ${formatFrames(result.frames)}` },
    ];
    const system = [first?.processor, first?.gpu].filter((part): part is string => !!part).join(' · ');

    if (system) {
      facts.push({ label: 'System', value: system });
    }

    return facts;
  });

  protected time(at: Date): string {
    return TIME.format(at);
  }

  protected open(event: MouseEvent, id: string): void {
    event.preventDefault();
    void this.store.openInAnalysis(id);
  }
}

const TIME = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });
