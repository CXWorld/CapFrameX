import { CdkMenu, CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject } from '@angular/core';

import { AppMode } from '../../core/shell/app-mode';
import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { Switch } from '../../ui/switch/switch';
import { Workspace } from '../../ui/workspace/workspace';
import { OverlayList } from './overlay-list';
import { OverlayPlacement } from './overlay-placement';
import { OverlayWay } from './overlay-way';
import { OverlayStage } from './overlay-stage';
import { OverlayStatus } from './overlay-status';
import { OverlayEntry, OverlayStore } from './overlay-store';

/**
 * The overlay view: the designs, a live preview of the one looked at, what became of the active one
 * in the game, and the options every overlay has.
 *
 * A design of the user's is edited on a page of its own (`editor/`); a shipped one is copied first. In the compact window of the Overlay mode the preview and
 * the options are left out, and the list lies in the workspace.
 */
@Component({
  selector: 'cx-overlay-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuItem, CdkMenuTrigger, DatePipe, Icon, OverlayList, OverlayPlacement, OverlayStage, OverlayStatus, OverlayWay, PageHeader, Switch, Workspace],
  host: { class: 'cx-overlay-view' },
  template: `
    @if (!mode.compact()) {
      <cx-overlay-list />
    }

    <cx-workspace>
      <cx-page-header [class.cx-visually-hidden]="mode.compact()" [heading]="store.selected()?.name ?? 'Overlay'">
        @if (store.selected(); as entry) {
          <p cxSubheading class="sub">
            @if (entry.shipped) {
              Shipped with CapFrameX
            } @else {
              Saved {{ entry.modifiedUtc | date: 'd MMM y, HH:mm' }}
            }
          </p>
        }
        @if (store.selected(); as entry) {
          @if (!mode.compact()) {
            <div class="actions">
              @if (entry.shipped) {
                <button #copy type="button" class="cx-button" (click)="store.copy(entry, copy)">
                  <cx-icon name="copy" [size]="15" />
                  Copy to my overlays
                </button>
              } @else {
                @if (store.unsaved().has(entry.id)) {
                  <span class="unsaved">Unsaved edits</span>
                }
                <button type="button" class="cx-button" [disabled]="!store.canEdit()" [attr.title]="store.whyNoEditor()" (click)="store.edit(entry.id)">
                  <cx-icon name="pencil" [size]="15" />
                  Edit
                </button>
                <button type="button" class="cx-button" (click)="store.export(entry)">
                  <cx-icon name="download" [size]="15" />
                  Export
                </button>
                <button #more type="button" class="cx-icon-button" aria-label="More for this overlay" [cdkMenuTriggerFor]="menu">
                  <cx-icon name="dots" [size]="16" />
                </button>
                <ng-template #menu>
                  <div class="cx-menu" cdkMenu>
                    <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.rename(entry, more)">Rename…</button>
                    <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.copy(entry, more)">Duplicate…</button>
                    <hr class="cx-menu-separator" />
                    <button type="button" class="cx-menu-item" cdkMenuItem (cdkMenuItemTriggered)="store.remove(entry, more)">Delete…</button>
                  </div>
                </ng-template>
              }
            </div>
          }
        }
      </cx-page-header>

      <div class="state">
        <cx-overlay-status />
        @if (store.selected(); as entry) {
          <div class="commands">
            @if (store.state()?.profileId) {
              <button type="button" class="cx-button ghost" [disabled]="store.busy()" (click)="store.end()">
                <cx-icon name="power" [size]="15" />
                Switch off
              </button>
            }
            @if (!store.selectedIsActive() && store.state()?.profileId && store.state()?.visible) {
              <button type="button" class="cx-button" [disabled]="store.busy() || !store.canShow()" (click)="store.setVisible(false)">
                <cx-icon name="eye-off" [size]="15" />
                Hide in game
              </button>
            }
            @if (store.selectedIsActive()) {
              <button
                type="button"
                class="cx-button"
                [class.primary]="!store.state()?.visible"
                [disabled]="store.busy() || !store.canShow()"
                (click)="store.setVisible(!store.state()?.visible)"
              >
                <cx-icon [name]="store.state()?.visible ? 'eye-off' : 'eye'" [size]="15" />
                {{ store.state()?.visible ? 'Hide in game' : 'Show in game' }}
              </button>
            } @else {
              <button type="button" class="cx-button primary" [disabled]="store.busy() || !store.canShow()" (click)="show(entry)">
                <cx-icon name="eye" [size]="15" />
                Show in game
              </button>
            }
          </div>
        }
      </div>

      @if (store.problem(); as problem) {
        <p class="problem" role="alert">{{ problem }}</p>
      }

      @if (mode.compact()) {
        <cx-overlay-list [inline]="true" />
      } @else if (store.selected(); as entry) {
        <div class="grid">
          <cx-overlay-stage [entry]="entry" [zoomPercent]="placement.zoomPercent()" [rows]="store.asRows()" />

          <div class="side">
            <cx-overlay-placement #placement [entry]="entry" />
            @if (store.ways()?.deliveries?.length) {
              <cx-overlay-way />
            }

            @if (store.hideWhileCapturing() !== null) {
              <section class="card">
                <span class="option">
                  <cx-switch
                    label="Hide while capturing"
                    [checked]="store.hideWhileCapturing()!"
                    (checkedChange)="hideWhileCapturing($event)"
                  />
                  <span>
                    Hide while capturing
                    <span class="hint">The overlay is gone while a capture records, and back after it.</span>
                  </span>
                </span>
              </section>
            }

            @if (missing().length > 0) {
              <section class="card" aria-labelledby="cx-overlay-missing">
                <h4 id="cx-overlay-missing">Without a reading</h4>
                <p class="about">Nothing on this PC reads these values of the design. They stay empty.</p>
                <ul class="keys">
                  @for (key of missing(); track key) {
                    <li>{{ key }}</li>
                  }
                </ul>
              </section>
            }
          </div>
        </div>
      } @else if (!store.loaded()) {
        <p class="note">Asking the service…</p>
      } @else {
        <p class="note">There is no overlay design. Import one, or reinstall CapFrameX to get the shipped ones back.</p>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .sub {
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .unsaved {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .actions,
    .commands {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .state {
      display: flex;
      flex: none;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--cx-space-3) var(--cx-space-5);
    }

    cx-overlay-status {
      flex: 1;
      min-width: 220px;
    }

    .problem {
      flex: none;
      padding: var(--cx-space-3) var(--cx-space-5);
      border-radius: var(--cx-radius);
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
      line-height: 1.45;
    }

    /* As high as the window leaves: the preview is in sight whole, and the options beside it scroll. */
    .grid {
      display: grid;
      flex: 1 0 380px;
      grid-template-columns: minmax(0, 1fr) 292px;
      grid-template-rows: minmax(0, 1fr);
      gap: var(--cx-space-5);
      height: 0;
    }

    .side {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
      min-width: 0;
      overflow-y: auto;
      scrollbar-width: thin;
    }

    .side > * {
      flex: none;
    }

    /* Too narrow for both beside each other: the options go below the preview, which keeps a height worth looking at. */
    @container cx-workspace (max-width: 680px) {
      .grid {
        flex: none;
        grid-template-columns: minmax(0, 1fr);
        grid-template-rows: 420px auto;
        height: auto;
      }

      .side {
        overflow: visible;
      }
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-3);
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    h4 {
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .option {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-4);
      font-size: var(--cx-text-12);
    }

    .hint,
    .about {
      display: block;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    .keys {
      display: flex;
      flex-direction: column;
      gap: 2px;
      max-height: 132px;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      list-style: none;
      overflow-wrap: anywhere;
      scrollbar-width: thin;
    }

    .note {
      margin: auto;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }
  `,
})
export class OverlayView {
  protected readonly store = inject(OverlayStore);
  protected readonly mode = inject(AppMode);

  /** Values of the active design nothing here reads, while it is the one looked at. */
  protected readonly missing = computed(() => (this.store.selectedIsActive() ? (this.store.state()?.unboundKeys ?? []) : []));

  constructor() {
    // Holding the store for the view's lifetime is holding it while the route is open.
    inject(DestroyRef).onDestroy(this.store.acquire());
  }

  protected show(entry: OverlayEntry): void {
    void this.store.show(entry.id);
  }

  protected async hideWhileCapturing(hide: boolean): Promise<void> {
    try {
      await this.store.setHideWhileCapturing(hide);
    } catch {
      // The error surface has said why.
    }
  }
}
