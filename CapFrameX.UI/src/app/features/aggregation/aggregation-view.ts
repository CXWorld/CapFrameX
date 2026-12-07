import { ChangeDetectionStrategy, Component } from '@angular/core';

import { PageHeader } from '../../ui/page-header/page-header';
import { Workspace } from '../../ui/workspace/workspace';

/** The aggregation view. Placeholder until its work package lands. */
@Component({
  selector: 'cx-aggregation-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PageHeader, Workspace],
  template: `
    <cx-workspace>
      <cx-page-header heading="Aggregation" subheading="This view is not built yet." />
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }
  `,
})
export class AggregationView {}
