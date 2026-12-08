import { Dialog } from '@angular/cdk/dialog';
import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';

import { Card } from '../ui/card/card';
import { confirm } from '../ui/dialog/dialog';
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

      <cx-card heading="Dialog">
        <div class="cx-dialog">
          <header class="cx-dialog-header">
            <h2 class="cx-dialog-title">Edit info</h2>
            <p class="cx-dialog-subtitle">cyberpunk-ultra · 8 Dec 2026, 16:10</p>
          </header>
          <div class="cx-dialog-body">
            <label class="cx-field"><span>Game</span><input value="Cyberpunk 2077" /></label>
            <label class="cx-field"><span>Comment</span><textarea rows="2">RT Overdrive, DLSS Quality</textarea></label>
          </div>
          <footer class="cx-dialog-actions">
            <button type="button" class="cx-button danger start" (click)="ask()">Delete…</button>
            <button type="button" class="cx-button">Cancel</button>
            <button type="button" class="cx-button primary">Save</button>
          </footer>
        </div>
        <p class="answer">Delete… opens a confirmation. Answered: {{ answer() }}</p>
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

    .cx-dialog {
      max-width: 440px;
    }

    .answer {
      margin-top: var(--cx-space-4);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }
  `,
})
export class KitView {
  protected readonly sorts = ['Newest', 'Game', 'Average'] as const;
  protected readonly sort = signal<(typeof this.sorts)[number]>('Newest');

  private readonly dialog = inject(Dialog);

  /** What the confirmation was answered, as the dialog's caller receives it. */
  protected readonly answer = signal('nothing yet');

  protected async ask(): Promise<void> {
    const yes = await confirm(this.dialog, {
      title: 'Delete this capture?',
      message: 'Cyberpunk 2077, captured 8 Dec 2026, 16:10, is moved to the trash, where it can be restored from.',
      confirm: 'Delete',
      danger: true,
    });

    this.answer.set(yes ? 'Delete' : 'Cancel');
  }

  protected readonly runs = [
    { name: 'Run 1', average: 143.2, low: 97.4, frames: 8590 },
    { name: 'Run 2', average: 141.8, low: 95.1, frames: 8507 },
    { name: 'Run 3', average: 144.6, low: 98.9, frames: 8672 },
  ];
}
