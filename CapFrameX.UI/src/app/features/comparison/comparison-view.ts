import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { RecordLibrary } from '../../library/record-library';
import { Workspace } from '../../ui/workspace/workspace';
import { ComparisonData } from './comparison-data';
import { ComparisonHeader } from './comparison-header';
import { ComparisonRecords } from './comparison-records';
import { LabelMenu } from './label-menu';

/**
 * The comparison: several captures side by side, each in the colour it keeps in every chart.
 *
 * Which captures is the record library's selection of several, in the order they were chosen - a
 * click chooses one, Ctrl+click and the card's box add and remove, as the list's comment says. The
 * n-th chosen capture takes the n-th series colour, in the list and here alike.
 */
@Component({
  selector: 'cx-comparison-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ComparisonHeader, ComparisonRecords, LabelMenu, RecordLibrary, Workspace],
  providers: [ComparisonData],
  host: { class: 'cx-comparison-view' },
  template: `
    <cx-record-library selection="multiple" [seriesColors]="true" />

    <cx-workspace>
      <cx-comparison-header />

      @if (data.entries().length > 0) {
        <div class="row">
          <span class="grow"></span>
          <cx-label-menu />
        </div>

        <cx-comparison-records />
      } @else {
        <div class="empty">
          <p class="lead">Nothing to compare yet.</p>
          <p>
            Choose captures in the list: a click chooses one, Ctrl+click or the box in front of a card adds
            another, Shift+click a range. Each takes the colour it keeps in every chart.
          </p>
        </div>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .row {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-2);
      min-width: 0;
    }

    .grow {
      flex: 1;
    }

    .empty {
      max-width: 46ch;
      margin: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
      line-height: 1.5;
      text-align: center;
    }

    .lead {
      margin-bottom: var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-medium);
    }
  `,
})
export class ComparisonView {
  protected readonly data = inject(ComparisonData);
}
