import { Dialog } from '@angular/cdk/dialog';
import { CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { niceCeiling } from '../../visualization/bar-list';
import { ComparisonData } from './comparison-data';
import { difference, formatValue } from './comparison-format';
import { ComparisonState } from './comparison-state';
import { askName } from '../../ui/dialog/name-dialog';

/** How strongly the second and third metric's bar carries the capture's colour, as the mockup tints them. */
const METRIC_OPACITY = [1, 0.62, 0.36];

/** What one bar says: how long, and what it reads. */
interface Bar {
  readonly key: string;
  readonly name: string;
  readonly text: string;
  readonly share: number;
  readonly opacity: number;
}

/**
 * The chosen captures, one row each: the colour a capture has in every chart, its label, a bar for
 * each of the comparison's metrics, and how far its first metric lies from the baseline's.
 *
 * Every bar of every capture is on one scale, which ends at a round number above the highest
 * value, so the longest bar does not fill its row and a third metric's bar is read against the
 * first's. The rows are in the comparison's order (`ComparisonData.sorted`).
 *
 * A row's menu - the button at its end, or a right click on the row - makes the capture the
 * baseline, renames it for this comparison or takes it out. Clearing all of them is the record
 * list's: the cross in its heading.
 */
@Component({
  selector: 'cx-comparison-records',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkContextMenuTrigger, CdkMenu, CdkMenuItem, CdkMenuTrigger, Icon],
  host: { class: 'cx-comparison-records' },
  template: `
    <ul class="rows" aria-label="Captures in this comparison">
      @for (row of rows(); track row.entry.id) {
        <li class="row" [cdkContextMenuTriggerFor]="menu" [cdkContextMenuTriggerData]="{ $implicit: row.entry.id }">
          <div class="who">
            <i class="swatch" [style.background]="row.entry.color" aria-hidden="true"></i>
            <b [attr.title]="row.entry.label">{{ row.entry.label }}</b>
            @if (row.entry.problem; as problem) {
              <span class="meta problem" [attr.title]="problem">{{ problem }}</span>
            } @else {
              <span class="meta" [attr.title]="row.entry.summary.name">{{ row.entry.meta }}</span>
            }
          </div>

          <div class="bars" [class.loading]="row.entry.loading" [style.--bar]="row.entry.color">
            @for (bar of row.bars; track bar.key) {
              <div class="bar">
                <i [style.width]="'calc((100% - 46px) * ' + bar.share + ')'" [style.opacity]="bar.opacity"></i>
                <span><span class="cx-visually-hidden">{{ bar.name }} </span>{{ bar.text }}</span>
              </div>
            }
          </div>

          @if (row.baseline) {
            <span class="badge">baseline</span>
          } @else if (row.delta; as delta) {
            <span
              class="badge"
              [class.good]="delta.tone === 'good'"
              [class.bad]="delta.tone === 'bad'"
              [attr.title]="'First metric against ' + baselineLabel()"
              >{{ delta.text }}</span
            >
          } @else {
            <span></span>
          }

          <button
            #more
            type="button"
            class="cx-icon-button more"
            [attr.aria-label]="'More for ' + row.entry.label"
            [cdkMenuTriggerFor]="menu"
            [cdkMenuTriggerData]="{ $implicit: row.entry.id, button: more }"
          >
            <cx-icon name="dots" [size]="15" />
          </button>
        </li>
      }
    </ul>

    <!-- By id: the CDK keeps a menu's context from its first opening, and a label may change since. -->
    <ng-template #menu let-id let-button="button">
      <div class="cx-menu" cdkMenu>
        <button
          type="button"
          class="cx-menu-item"
          cdkMenuItem
          [cdkMenuItemDisabled]="id === data.baseline()?.id"
          (cdkMenuItemTriggered)="state.baseline.set(id)"
        >
          Use as baseline
        </button>
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="rename(id, button)">
          Rename in this comparison…
        </button>
        <hr class="cx-menu-separator" />
        <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="data.remove(id)">
          Remove from the comparison
        </button>
      </div>
    </ng-template>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
      padding: var(--cx-space-6) var(--cx-space-7);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .rows {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-6);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .row {
      display: grid;
      grid-template-columns: minmax(120px, 210px) minmax(0, 1fr) 62px 26px;
      gap: var(--cx-space-6);
      align-items: center;
    }

    .who {
      display: grid;
      grid-template-columns: 10px minmax(0, 1fr);
      gap: 0 8px;
      align-items: center;
      min-width: 0;
    }

    .swatch {
      width: 9px;
      height: 9px;
      border-radius: 3px;
    }

    .who b {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .meta {
      grid-column: 2;
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .meta.problem {
      color: var(--cx-alert-text);
    }

    .bars {
      display: grid;
      gap: 3px;
      min-width: 0;
      transition: opacity 120ms;
    }

    .bars.loading {
      opacity: 0.55;
    }

    .bar {
      display: flex;
      align-items: center;
      gap: 8px;
      min-width: 0;
      font-size: 11.5px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-semibold);
      white-space: nowrap;
    }

    .bar i {
      flex: none;
      height: 14px;
      min-width: 2px;
      border-radius: 4px;
      background: var(--bar);
    }

    .badge {
      justify-self: end;
      padding: 2px 6px;
      border-radius: 5px;
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
      font-size: 10.5px;
      font-variant-numeric: tabular-nums;
      font-weight: var(--cx-weight-semibold);
      white-space: nowrap;
    }

    .badge.good {
      background: var(--cx-good-bg);
      color: var(--cx-good);
    }

    .badge.bad {
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
    }

    .more {
      width: 26px;
      height: 26px;
      color: var(--cx-text-faint);
    }

    .more:hover,
    .more:focus-visible {
      color: var(--cx-text);
    }
  `,
})
export class ComparisonRecords {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);

  private readonly dialog = inject(Dialog);

  protected readonly baselineLabel = computed(() => this.data.baseline()?.label ?? '');

  /** Each capture with its bars and its difference to the baseline, in the comparison's order. */
  protected readonly rows = computed(() => {
    const sorted = this.data.sorted();
    const metrics = this.data.metrics();
    const baseline = this.data.baseline();
    const top = niceCeiling(Math.max(0, ...sorted.flatMap((entry) => entry.values.map((value) => value ?? 0))));

    return sorted.map((entry) => ({
      entry,
      baseline: entry.id === baseline?.id,
      delta: baseline ? difference(entry.values[0], baseline.values[0], metrics[0]?.key ?? '') : null,
      bars: metrics.map<Bar>((metric, at) => {
        const value = entry.values[at];

        return {
          key: metric.key,
          name: metric.description,
          text: formatValue(value),
          share: value === null || top === 0 ? 0 : Math.min(1, Math.max(0, value) / top),
          opacity: METRIC_OPACITY[at] ?? 0.3,
        };
      }),
    }));
  });

  /** Names one capture for this comparison; an empty name gives it its label back. */
  protected async rename(id: string, button?: HTMLElement): Promise<void> {
    const entry = this.data.entries().find((candidate) => candidate.id === id);

    if (!entry) {
      return;
    }

    const name = await askName(this.dialog, {
      title: 'Name this capture',
      subtitle: entry.summary.name,
      field: 'Name in this comparison',
      value: this.state.customLabels().get(entry.id) ?? entry.label,
      placeholder: 'Leave empty for the label of the others',
      confirm: 'Rename',
      allowEmpty: true,
      maxLength: 200,
      returnFocusTo: button,
    });

    // Taking the label it already had is not naming it: the capture keeps following the label
    // choice.
    if (name !== null && !(name === entry.label && !this.state.customLabels().has(entry.id))) {
      this.state.rename(entry.id, name);
    }
  }
}
