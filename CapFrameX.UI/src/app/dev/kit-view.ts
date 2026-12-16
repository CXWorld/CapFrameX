import { Dialog } from '@angular/cdk/dialog';
import { CdkMenu, CdkMenuGroup, CdkMenuItem, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';

import { RecordSummaryDto } from '../data-access/contracts';
import { Card } from '../ui/card/card';
import { Chip } from '../ui/chip/chip';
import { confirm } from '../ui/dialog/dialog';
import { Icon } from '../ui/icon/icon';
import { Logo } from '../ui/logo/logo';
import { PageHeader } from '../ui/page-header/page-header';
import { RecordCard } from '../ui/record-card/record-card';
import { Ring } from '../ui/ring/ring';
import { SearchField } from '../ui/search-field/search-field';
import { Segmented } from '../ui/segmented/segmented';
import { SettingRow } from '../ui/setting-row/setting-row';
import { Sparkline } from '../ui/sparkline/sparkline';
import { StatTile } from '../ui/stat-tile/stat-tile';
import { Switch } from '../ui/switch/switch';
import { TabRow } from '../ui/tab-row/tab-row';
import { Tabs } from '../ui/tabs/tabs';
import { Workspace } from '../ui/workspace/workspace';

/** The icons in the sprite (`tools/build-icon-sprite.mjs`). */
const ICONS = [
  'activity',
  'adjustments-horizontal',
  'alert-triangle',
  'arrow-back-up',
  'arrow-down',
  'arrow-up',
  'arrow-up-right',
  'arrows-left-right',
  'arrows-sort',
  'battery-2',
  'bolt',
  'bookmark',
  'box',
  'camera',
  'chart-line',
  'check',
  'chevron-down',
  'chevron-right',
  'circuit-cell',
  'cloud',
  'columns-3',
  'copy',
  'cpu',
  'cpu-2',
  'database',
  'device-floppy',
  'device-gamepad-2',
  'dots',
  'download',
  'eye',
  'eye-off',
  'file-description',
  'file-import',
  'filter',
  'folder',
  'gauge',
  'history',
  'info-circle',
  'keyboard',
  'layout-sidebar',
  'list-details',
  'menu-2',
  'network',
  'palette',
  'pencil',
  'player-record',
  'player-stop',
  'plug',
  'plus',
  'refresh',
  'search',
  'server-2',
  'settings',
  'sort-ascending',
  'sort-descending',
  'stack-2',
  'tag',
  'temperature',
  'trash',
  'x',
];

/** A capture's frame times, as the record list's sparkline gets them: with one long frame. */
const SHAPE = [7.1, 6.9, 7.3, 7.0, 6.8, 7.4, 7.1, 7.0, 26.6, 7.2, 6.9, 7.1, 7.3, 7.0, 6.9, 7.2];

function record(id: string, gameName: string | null, averageFps: number | null, sparkline: number[]): RecordSummaryDto {
  return {
    id,
    name: `CapFrameX-${id}.json`,
    gameName,
    processName: null,
    createdAt: new Date(Date.UTC(2026, 10, 20, 16, 10)).toISOString(),
    durationSeconds: 60,
    runCount: 1,
    frameCount: 8538,
    sparkline,
    processor: 'Core Ultra 9 285K',
    gpu: 'GeForce RTX 5090',
    hasPcLatency: true,
    hasDisplayChange: true,
    averageFps,
    p1Fps: null,
    p99Fps: null,
  } as RecordSummaryDto;
}

/**
 * The kit's showcase: every component of `ui/` and the shared controls, in their states.
 *
 * It exists for whoever builds a view - to see what is there before drawing it again - and for the
 * looks: one page to open per skin and theme. Only a development build has the route, and the
 * browser tests check it in one (`e2e/kit.spec.ts`, the `kit` project): every section is there and
 * axe finds nothing in any look.
 *
 * Every section is one `cx-card`, so the page itself shows the card, and the page is a
 * `cx-workspace` under a `cx-page-header`.
 */
@Component({
  selector: 'cx-kit-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    Card,
    CdkMenu,
    CdkMenuGroup,
    CdkMenuItem,
    CdkMenuItemRadio,
    CdkMenuTrigger,
    Chip,
    Icon,
    Logo,
    PageHeader,
    RecordCard,
    Ring,
    SearchField,
    Segmented,
    SettingRow,
    Sparkline,
    StatTile,
    Switch,
    TabRow,
    Tabs,
    Workspace,
  ],
  host: { class: 'cx-kit-view' },
  template: `
    <cx-workspace>
      <cx-page-header heading="Kit" subheading="Every component of ui/ and the shared controls, in their states">
        <button type="button" class="cx-button ghost">
          <cx-icon name="arrow-back-up" [size]="15" />
          A view action
        </button>
      </cx-page-header>

      <div class="grid">
        <cx-card heading="Buttons" data-kit="buttons">
          <div class="row">
            <button type="button" class="cx-button">Default</button>
            <button type="button" class="cx-button primary">Primary</button>
            <button type="button" class="cx-button danger">Danger</button>
            <button type="button" class="cx-button ghost">Ghost</button>
            <button type="button" class="cx-button" disabled>Disabled</button>
            <button type="button" class="cx-icon-button" aria-label="Icon button" title="Icon button">
              <cx-icon name="settings" [size]="16" />
            </button>
          </div>
        </cx-card>

        <cx-card heading="Fields" data-kit="fields">
          <div class="column">
            <cx-search-field [(value)]="query" placeholder="Search captures" />
            <div class="row">
              <input aria-label="A number" type="number" value="2.5" />
              <input aria-label="A disabled field" value="Disabled" disabled />
              <select aria-label="A choice">
                <option>Appearance</option>
                <option>Analysis</option>
              </select>
              <kbd>Ctrl K</kbd>
            </div>
          </div>
        </cx-card>

        <cx-card heading="Switch and segmented" data-kit="choices">
          <cx-setting-row name="Switch, on" hint="cx-switch, checked">
            <cx-switch label="On" [(checked)]="on" />
          </cx-setting-row>
          <cx-setting-row name="Switch, off">
            <cx-switch label="Off" [checked]="false" />
          </cx-setting-row>
          <cx-setting-row name="Switch, disabled">
            <cx-switch label="Disabled" [checked]="true" [disabled]="true" />
          </cx-setting-row>
          <cx-setting-row name="Segmented" hint="cx-segmented: a radio group">
            <cx-segmented [options]="themes" [selected]="theme()" label="Theme" (selectedChange)="theme.set($event)" />
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Tabs and chips" data-kit="tabs">
          <!-- cx-tab-row: the tools at the end of the tabs, under them where the row is too narrow. -->
          <cx-tab-row>
            <cx-tabs [tabs]="tabs" [selected]="tab()" label="Charts" (selectedChange)="tab.set($event)" />
            <span cxTools class="tools">
              <cx-switch label="A tool of the open tab" [checked]="true" />
              <span aria-hidden="true">A tool</span>
            </span>
          </cx-tab-row>
          <div class="row chips">
            <cx-chip>Core Ultra 9 285K</cx-chip>
            <cx-chip>GeForce RTX 5090</cx-chip>
            <cx-chip>3840 x 2160</cx-chip>
            <cx-chip>D3D12</cx-chip>
          </div>
        </cx-card>

        <cx-card heading="Stat tiles" data-kit="tiles">
          <div class="tiles">
            <cx-stat-tile label="Average" [value]="142.3" />
            <cx-stat-tile label="1% low" [value]="98.44" [digits]="1" />
            <cx-stat-tile label="PC latency" [value]="32.6" [digits]="1" unit="ms" />
            <cx-stat-tile label="Not measured" [value]="null" />
          </div>
        </cx-card>

        <cx-card heading="Ring and sparkline" data-kit="charts">
          <div class="row">
            <cx-ring [segments]="pacing" [size]="72" />
            <cx-ring [segments]="[]" [size]="48" [width]="5" />
            <cx-sparkline class="spark" [points]="shape" [width]="160" [height]="28" />
          </div>
        </cx-card>

        <cx-card heading="Record cards" data-kit="records">
          <div class="records" role="listbox" aria-label="Captures">
            <cx-record-card [record]="records[0]" [selected]="true" />
            <cx-record-card [record]="records[1]" />
            <cx-record-card [record]="records[2]" />
          </div>
        </cx-card>

        <cx-card heading="Setting rows" data-kit="settings">
          <cx-setting-row name="Stuttering factor" hint="cx-setting-row: a name, a hint and a control">
            <input aria-label="Stuttering factor" type="number" value="2.5" class="narrow" />
          </cx-setting-row>
          <cx-setting-row name="Without a hint">
            <button type="button" class="cx-button">Action</button>
          </cx-setting-row>
        </cx-card>

        <cx-card heading="Logo and icons" data-kit="icons">
          <div class="row">
            <cx-logo [size]="18" />
            <cx-logo [size]="24" />
            <cx-logo [size]="32" />
          </div>
          <ul class="icons">
            @for (icon of icons; track icon) {
              <li [attr.title]="icon">
                <cx-icon [name]="icon" [size]="18" />
                <span>{{ icon }}</span>
              </li>
            }
          </ul>
        </cx-card>

        <cx-card heading="Menu" data-kit="menu">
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

        <cx-card heading="Table" data-kit="table">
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

        <cx-card heading="Dialog" data-kit="dialog">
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
      </div>
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(380px, 100%), 1fr));
      align-items: start;
      gap: var(--cx-space-5);
    }

    .row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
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

    .column {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
    }

    .chips {
      margin-top: var(--cx-space-4);
    }

    .tools {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      color: var(--cx-text-muted);
      font-size: 11.5px;
    }

    .tiles {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--cx-space-3);
    }

    .spark {
      width: 160px;
      height: 28px;
    }

    .records {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-1);
    }

    .narrow {
      width: 92px;
    }

    .icons {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(120px, 1fr));
      gap: var(--cx-space-2);
      margin: var(--cx-space-4) 0 0;
      padding: 0;
      list-style: none;
    }

    .icons li {
      display: flex;
      align-items: center;
      gap: var(--cx-space-2);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }
  `,
})
export class KitView {
  protected readonly icons = ICONS;
  protected readonly shape = SHAPE;
  protected readonly query = signal('');
  protected readonly on = signal(true);

  protected readonly themes = [
    { id: 'system', label: 'System' },
    { id: 'light', label: 'Light' },
    { id: 'dark', label: 'Dark' },
  ];

  protected readonly theme = signal('dark');

  protected readonly tabs = [
    { id: 'frametimes', label: 'Frame times' },
    { id: 'fps', label: 'FPS' },
    { id: 'lshape', label: 'L-shape' },
    { id: 'distribution', label: 'Distribution' },
  ];

  protected readonly tab = signal('frametimes');

  protected readonly pacing = [
    { percent: 98.6, color: 'var(--cx-good)' },
    { percent: 1.0, color: 'var(--cx-alert)' },
    { percent: 0.4, color: 'var(--cx-warn)' },
  ];

  protected readonly records = [
    record('selected', 'Cyberpunk 2077', 142.3, SHAPE),
    record('plain', 'Doom: The Dark Ages', 211.4, SHAPE.map((value) => value * 0.66)),
    record('bare', null, null, []),
  ];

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
