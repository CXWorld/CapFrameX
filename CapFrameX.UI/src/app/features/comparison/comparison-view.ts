import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { RecordLibrary } from '../../library/record-library';
import { TabItem, Tabs } from '../../ui/tabs/tabs';
import { Workspace } from '../../ui/workspace/workspace';
import { ComparisonData } from './comparison-data';
import { ComparisonHeader } from './comparison-header';
import { ComparisonRecords } from './comparison-records';
import { LabelMenu } from './label-menu';
import { MetricChips } from './metric-chips';
import { OrderTools } from './order-tools';

const TABS: readonly TabItem[] = [{ id: 'bars', label: 'Bars' }];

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
  imports: [ComparisonHeader, ComparisonRecords, LabelMenu, MetricChips, OrderTools, RecordLibrary, Tabs, Workspace],
  providers: [ComparisonData],
  host: { class: 'cx-comparison-view' },
  template: `
    <cx-record-library selection="multiple" [seriesColors]="true" />

    <cx-workspace>
      <cx-comparison-header />

      @if (data.entries().length > 0) {
        <div class="tab-row">
          <cx-tabs [tabs]="tabs" selected="bars" label="Comparison views" />
          <cx-order-tools />
        </div>

        <div class="row">
          <cx-metric-chips />
          <span class="grow"></span>
          <cx-label-menu />
          <span class="source" title="1.x computes a comparison's numbers over the frames as presented">FPS · source: presents</span>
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

    /* The tools sit at the end of the tab row, over the line under the tabs, as in the mockup. */
    .tab-row {
      position: relative;
      flex: none;
    }

    cx-order-tools {
      position: absolute;
      right: 0;
      bottom: 5px;
    }

    :host-context([data-cx-skin='gnome']) cx-order-tools {
      bottom: 2px;
    }

    .row {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-2) var(--cx-space-4);
      min-width: 0;
    }

    .grow {
      flex: 1;
    }

    .source {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      white-space: nowrap;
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
  protected readonly tabs = TABS;
}
