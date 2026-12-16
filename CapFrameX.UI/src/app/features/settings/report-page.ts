import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';

import { silently } from '../../core/http/silent';
import { ReportResponse, ReportSettingsPatch } from '../../data-access/report-contracts';
import { Card } from '../../ui/card/card';
import { Icon } from '../../ui/icon/icon';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { Switch } from '../../ui/switch/switch';
import { SETTINGS_FIELD_STYLES } from './settings-fields';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Report: the row of averages, where power comes from, and which columns the table shows.
 *
 * The columns are listed in their order, by name. Choosing and moving them stays in the report
 * view, at the table that shows what a choice does; this page leads there and puts the columns
 * back to those of a fresh installation.
 */
@Component({
  selector: 'cx-report-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Icon, RouterLink, SettingRow, SettingsPageHeader, Switch],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="report" [canReset]="!!store.defaults()?.report" [resettable]="!!report()" (resetPage)="reset()" />

    @if (report(); as report) {
      <div class="cards">
        <cx-card heading="Table">
          <cx-setting-row name="Row of averages" hint="A last row with the average of every column, over the captures that could be read.">
            <cx-switch label="Row of averages" [checked]="report.showAverageRow" (checkedChange)="save({ showAverageRow: $event })" />
          </cx-setting-row>
          <cx-setting-row
            name="Power from PMD"
            hint="The power columns read a power measurement device where a capture has its data, the sensors where it has not."
          >
            <cx-switch label="Power from PMD" [checked]="report.usePmdValues" (checkedChange)="save({ usePmdValues: $event })" />
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Columns">
          <p class="lead">{{ lead() }}</p>
          <ul class="columns" aria-label="Columns of the report, in their order">
            <li class="fixed" title="The game is always the first column">Game</li>
            @for (column of columns(); track column.key) {
              <li [attr.title]="column.description">{{ column.name }}</li>
            }
          </ul>
          <div class="actions">
            <a class="cx-button" routerLink="/report">
              <cx-icon name="columns-3" [size]="15" />
              Choose columns in the report
            </a>
            <button type="button" class="cx-button" [disabled]="store.saving()" (click)="save({ resetColumns: true })">
              Back to the default columns
            </button>
          </div>
        </cx-card>
      </div>
    } @else if (store.settings()) {
      <p class="missing">This service has no report settings.</p>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    SETTINGS_FIELD_STYLES,
    `
    .lead {
      margin-bottom: var(--cx-space-4);
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    .columns {
      display: flex;
      flex-wrap: wrap;
      gap: var(--cx-space-2);
      margin: 0 0 var(--cx-space-5);
      padding: 0;
      list-style: none;
    }

    .columns li {
      padding: 2px var(--cx-space-3);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius-sm);
      background: var(--cx-bg);
      font-size: var(--cx-text-11);
      white-space: nowrap;
    }

    .columns .fixed {
      color: var(--cx-text-muted);
    }

    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--cx-space-3);
    }

    a.cx-button {
      text-decoration: none;
    }
  `,
  ],
})
export class ReportPage {
  protected readonly store = inject(SettingsStore);

  /** The report section, or nothing from a service that has none. */
  protected readonly report = computed(() => this.store.settings()?.report ?? null);

  /**
   * Every column a report has, for their names: a report of no records is the catalogue alone.
   * Silent: without it the columns are listed by their keys.
   */
  private readonly catalog = httpResource<ReportResponse>(() => ({
    url: '/api/report',
    method: 'POST',
    body: { ids: [] },
    context: silently(),
  }));

  /** The columns shown after the game, in their order, named as the table's headings name them. */
  protected readonly columns = computed(() => {
    const known = new Map((this.catalog.hasValue() ? this.catalog.value().columns : []).map((column) => [column.key, column]));

    return (this.report()?.columns ?? []).map((key) => ({
      key,
      name: known.get(key)?.name ?? key,
      description: known.get(key)?.description ?? null,
    }));
  });

  /** Counted as the report view's header counts them: without the game, which is always there. */
  protected readonly lead = computed(() => {
    const shown = this.columns().length;
    const all = (this.catalog.hasValue() ? this.catalog.value().columns.length : 0) - 1;

    return all > 0
      ? `${shown} of ${all} columns are shown after the game, in this order.`
      : `${shown} columns are shown after the game, in this order.`;
  });

  protected save(patch: ReportSettingsPatch): void {
    void this.store.save({ report: patch }).catch(() => undefined);
  }

  /** The switches and the columns as a fresh installation has them. */
  protected reset(): void {
    const defaults = this.store.defaults()?.report;

    if (defaults) {
      this.save({ showAverageRow: defaults.showAverageRow, usePmdValues: defaults.usePmdValues, resetColumns: true });
    }
  }
}
