import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, signal } from '@angular/core';

import { Card } from '../ui/card/card';
import { PageHeader } from '../ui/page-header/page-header';
import { Workspace } from '../ui/workspace/workspace';

/**
 * The kit's showcase: the shared controls, as every view uses them.
 *
 * It exists for whoever builds a view - to see what is there before drawing it again - and for the
 * looks: one page to open per skin and theme. Only a development build has the route.
 */
@Component({
  selector: 'cx-kit-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger, PageHeader, Workspace],
  host: { class: 'cx-kit-view' },
  template: `
    <cx-workspace>
      <cx-page-header heading="Kit" subheading="The shared controls, as every view uses them" />

      <cx-card heading="Menu">
        <div class="row">
          <button type="button" class="cx-button" [cdkMenuTriggerFor]="actions">Export</button>
          <button type="button" class="cx-button" [cdkMenuTriggerFor]="order">Sort: {{ sort() }}</button>
        </div>

        <ng-template #actions>
          <div class="cx-menu" cdkMenu>
            <button type="button" class="cx-menu-item" cdkMenuItem>Chart as PNG</button>
            <button type="button" class="cx-menu-item" cdkMenuItem>Run as CSV</button>
            <button type="button" class="cx-menu-item" cdkMenuItem>Record as JSON</button>
            <hr class="cx-menu-separator" />
            <button type="button" class="cx-menu-item" cdkMenuItem [cdkMenuItemDisabled]="true">
              Copy statistics
            </button>
          </div>
        </ng-template>

        <ng-template #order>
          <div class="cx-menu" cdkMenu>
            <div class="cx-menu-label">Sort by</div>
            <div class="group" cdkMenuGroup>
              @for (option of sorts; track option) {
                <button
                  type="button"
                  class="cx-menu-item"
                  cdkMenuItemRadio
                  [cdkMenuItemChecked]="sort() === option"
                  (cdkMenuItemTriggered)="sort.set(option)"
                >
                  {{ option }}
                </button>
              }
            </div>
          </div>
        </ng-template>
      </cx-card>

      <cx-card heading="Table">
        <table class="cx-table">
          <thead>
            <tr>
              <th scope="col">Run</th>
              <th scope="col" class="num">Average</th>
              <th scope="col" class="num">1% low</th>
              <th scope="col" class="num">Frames</th>
            </tr>
          </thead>
          <tbody>
            @for (run of runs; track run.name) {
              <tr [class.selected]="run.name === 'Run 2'">
                <td>{{ run.name }}</td>
                <td class="num">{{ run.average.toFixed(1) }}</td>
                <td class="num">{{ run.low.toFixed(1) }}</td>
                <td class="num">{{ run.frames }}</td>
              </tr>
            }
          </tbody>
        </table>
      </cx-card>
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
      gap: var(--cx-space-3);
    }
  `,
})
export class KitView {
  protected readonly sorts = ['Newest', 'Game', 'Average'] as const;
  protected readonly sort = signal<(typeof this.sorts)[number]>('Newest');

  protected readonly runs = [
    { name: 'Run 1', average: 143.2, low: 97.4, frames: 8590 },
    { name: 'Run 2', average: 141.8, low: 95.1, frames: 8507 },
    { name: 'Run 3', average: 144.6, low: 98.9, frames: 8672 },
  ];
}
