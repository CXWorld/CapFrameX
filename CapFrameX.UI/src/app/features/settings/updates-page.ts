import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';

import { Updates } from '../../core/updates/updates';
import { UpdateReleaseDto } from '../../data-access/updates';
import { Card } from '../../ui/card/card';
import { Chip } from '../../ui/chip/chip';
import { Icon } from '../../ui/icon/icon';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { Switch } from '../../ui/switch/switch';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * Where CapFrameX is offered beside the update server, for whoever cannot reach that.
 *
 * Its host filters whole networks abroad, so neither may move there. The desktop program opens no address that is not on its own list
 * (`host/app/rules.cpp`): a new one needs a line there.
 */
const DOWNLOAD_PAGES = [
  { name: 'GitHub', address: 'https://github.com/CXWorld/CapFrameX/releases/latest' },
  { name: 'capframex.com/download', address: 'https://www.capframex.com/download' },
] as const;

/**
 * Updates: whether there is a newer CapFrameX, what is new in it, and the two steps to it.
 *
 * Downloading and installing are two buttons on purpose: the second one closes the window and ends capture and overlay, and who has a game open
 * decides that later. Where CapFrameX does not update itself the page says who does, and nothing else.
 *
 * Whether the update server can be reached stands beside the status, and while it cannot, where else there is a CapFrameX.
 */
@Component({
  selector: 'cx-updates-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Chip, Icon, SettingRow, SettingsPageHeader, Switch],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="updates" [resettable]="works()" [canReset]="!!store.defaults()?.updates" (resetPage)="reset()" />

    @if (updates.current(); as now) {
      <div class="cards">
        <cx-card [heading]="'CapFrameX ' + now.installed">
          <div class="body">
            <div class="status" role="status">
              <p>{{ status() }}</p>
              @if (server() !== null) {
                <p class="server" [class.reachable]="server()">
                  <span class="dot" aria-hidden="true"></span>
                  {{ server() ? 'Update server reachable' : 'Update server not reachable' }}
                </p>
              }
            </div>
            @if (now.serverReachable === false) {
              <div>
                <p>Not every network can reach the update server. You can also download the latest version here:</p>
                <p class="pages">
                  @for (page of downloadPages; track page.address) {
                    <a class="cx-link" target="_blank" rel="noopener noreferrer" [href]="page.address" [title]="page.address">{{ page.name }}</a>
                  }
                </p>
              </div>
            }
            @if (works()) {
              <button type="button" class="cx-button" [disabled]="busy()" (click)="updates.check()">
                <cx-icon name="refresh" [size]="15" />
                Check for updates
              </button>
            }
          </div>
        </cx-card>

        @if (now.release; as release) {
          <cx-card class="release" [heading]="'CapFrameX ' + release.version">
            <div class="body">
              <p class="facts">
                @if (release.beta) {
                  <cx-chip>Beta</cx-chip>
                }
                @if (release.older) {
                  <cx-chip>Older than yours</cx-chip>
                }
                <span>{{ facts(release) }}</span>
              </p>
              @if (release.summary) {
                <p>{{ release.summary }}</p>
              }
              @if (release.highlights.length > 0) {
                <ul>
                  @for (line of release.highlights; track $index) {
                    <li>{{ line }}</li>
                  }
                </ul>
              }
              @if (now.detail; as detail) {
                <p class="problem" role="alert">{{ detail }}</p>
              }

              @switch (now.state) {
                @case ('downloading') {
                  <div class="step">
                    <div
                      class="bar"
                      role="progressbar"
                      aria-label="Download"
                      aria-valuemin="0"
                      aria-valuemax="100"
                      [attr.aria-valuenow]="now.percent ?? 0"
                    >
                      <span [style.width.%]="now.percent ?? 0"></span>
                    </div>
                    <span class="percent">{{ now.percent ?? 0 }} %</span>
                    <button type="button" class="cx-button" (click)="updates.cancel()">Cancel</button>
                  </div>
                }
                @case ('ready') {
                  <p class="note">
                    CapFrameX closes, its setup runs, and it opens again. Captures and settings stay.
                    @if (release.older) {
                      Windows asks you before. An older version may not be able to open the database this one has changed; what to do then is said at its start.
                    }
                  </p>
                  <div class="step">
                    <button type="button" class="cx-button primary" (click)="updates.install(release.version)">Install and restart</button>
                  </div>
                }
                @case ('installing') {
                  <p class="note">
                    {{ release.older ? 'Windows asks whether the setup may run.' : 'The setup runs.' }} CapFrameX closes and opens again by itself.
                  </p>
                }
                @case ('checking') {}
                @default {
                  <div class="step">
                    <button type="button" class="cx-button primary" (click)="updates.download(release.version)">
                      <cx-icon name="download" [size]="15" />
                      Download
                    </button>
                  </div>
                }
              }
            </div>
          </cx-card>
        }

        @if (works() && store.settings()?.updates; as settings) {
          <cx-card heading="Looking for updates">
            <cx-setting-row name="Look by itself" hint="After its start and once a day. Nothing is downloaded or installed without you.">
              <cx-switch label="Look by itself" [checked]="settings.automatic" (checkedChange)="store.save({ updates: { automatic: $event } })" />
            </cx-setting-row>
            <cx-setting-row name="Offer betas" hint="Versions to try before their release. Whoever has a beta is offered later ones in any case.">
              <cx-switch label="Offer betas" [checked]="settings.betas" (checkedChange)="offerBetas($event)" />
            </cx-setting-row>
          </cx-card>
        }

        @if (others().length > 0) {
          <cx-card heading="Other versions">
            <div class="body">
              <p class="note">Every version of CapFrameX 2 that can be installed from here, older ones included.</p>
              <div class="step">
                <select aria-label="Version" [disabled]="busy()" (change)="choose($event)">
                  @for (release of others(); track release.version) {
                    <option [value]="release.version" [selected]="release.version === chosen()">
                      {{ release.version }}{{ release.beta ? ', beta' : '' }}{{ release.older ? ', older' : '' }}
                    </option>
                  }
                </select>
                <button type="button" class="cx-button" [disabled]="busy() || !chosen()" (click)="updates.download(chosen()!)">Download</button>
              </div>
            </div>
          </cx-card>
        }
      </div>
    } @else if (updates.settled()) {
      <p class="note">The service has not said anything about updates.</p>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    `
    .body {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: var(--cx-space-4);
      min-width: 0;
    }

    p,
    ul {
      margin: 0;
      font-size: var(--cx-text-12);
      line-height: 1.5;
      overflow-wrap: anywhere;
    }

    ul {
      padding-left: var(--cx-space-5);
    }

    li + li {
      margin-top: var(--cx-space-2);
    }

    .release {
      grid-column: 1 / -1;
    }

    .status,
    .note,
    .facts {
      color: var(--cx-text-muted);
    }

    .status {
      align-self: stretch;
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: var(--cx-space-5);
      text-wrap: balance;
    }

    .server {
      flex: none;
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .dot {
      flex: none;
      width: 7px;
      height: 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-alert);
    }

    .server.reachable .dot {
      background: var(--cx-good);
    }

    .pages {
      display: flex;
      flex-wrap: wrap;
      gap: var(--cx-space-2) var(--cx-space-5);
      margin-top: var(--cx-space-2);
    }

    .facts {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .problem {
      color: var(--cx-alert-text);
    }

    .step {
      align-self: stretch;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--cx-space-4);
    }

    .bar {
      flex: 1;
      min-width: 120px;
      height: 6px;
      overflow: hidden;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
    }

    .bar span {
      display: block;
      height: 100%;
      background: var(--cx-accent);
    }

    .percent {
      min-width: 4ch;
      font-size: var(--cx-text-12);
      font-variant-numeric: tabular-nums;
      text-align: right;
    }
  `,
  ],
})
export class UpdatesPage {
  protected readonly updates = inject(Updates);
  protected readonly store = inject(SettingsStore);
  protected readonly downloadPages = DOWNLOAD_PAGES;

  /** Whether CapFrameX updates itself here. */
  protected readonly works = computed(() => (this.updates.current()?.state ?? 'unavailable') !== 'unavailable');

  /** Whether something is going on that nothing else may come in between. */
  protected readonly busy = computed(() => ['checking', 'downloading', 'installing'].includes(this.updates.current()?.state ?? ''));

  /** Whether the update server answered the last look; nothing before the first one, and while it is asked again. */
  protected readonly server = computed(() => {
    const now = this.updates.current();

    return now?.state === 'checking' ? null : (now?.serverReachable ?? null);
  });

  /** Every version that can be had but the one the page is about. */
  protected readonly others = computed(() => (this.updates.current()?.releases ?? []).filter(({ version }) => version !== this.updates.current()?.release?.version));

  private readonly picked = signal<string | null>(null);

  /** The chosen one of the others; the first while none is. */
  protected readonly chosen = computed(() => (this.others().find(({ version }) => version === this.picked()) ?? this.others()[0])?.version ?? null);

  protected readonly status = computed(() => {
    const now = this.updates.current();

    switch (now?.state) {
      case 'unavailable':
        return now.detail ?? 'CapFrameX does not update itself here.';
      case 'checking':
        return 'Looking for updates…';
      case 'current':
        return `This is the newest version. ${checked(now.checkedAt)}`;
      case 'failed':
        return now.release ? checked(now.checkedAt) : (now.detail ?? 'The update server could not be reached.');
      case 'unknown':
        return 'Nobody has looked for updates yet.';
      default:
        return now?.release?.older ? checked(now.checkedAt) : `There is a newer version. ${checked(now?.checkedAt ?? null)}`;
    }
  });

  constructor() {
    // Once each time the page is opened, as soon as the service has said how it is: whoever opens it wants to know whether the server is there now.
    const opened = effect(() => {
      const now = this.updates.current();

      if (now) {
        opened.destroy();

        if (now.serverReachable !== true) {
          untracked(() => this.lookAgain());
        }
      }
    });
  }

  protected facts({ releasedAt, size }: UpdateReleaseDto): string {
    return [releasedAt ? `Released ${dateOf(releasedAt)}` : null, `${Math.max(1, Math.round(size / 1e6))} MB`].filter((part) => part !== null).join(' · ');
  }

  protected choose(event: Event): void {
    this.picked.set((event.target as HTMLSelectElement).value);
  }

  /** What is offered depends on it, so it is looked again. */
  protected async offerBetas(betas: boolean): Promise<void> {
    await this.store.save({ updates: { betas } });
    await this.lookAgain();
  }

  protected async reset(): Promise<void> {
    const updates = this.store.defaults()?.updates;

    if (updates) {
      await this.store.save({ updates });
    }
  }

  private async lookAgain(): Promise<void> {
    if (this.works() && !this.busy()) {
      await this.updates.check();
    }
  }
}

function dateOf(iso: string): string {
  return new Date(iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

function checked(iso: string | null): string {
  return iso ? `Checked ${dateOf(iso)}, ${new Date(iso).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}.` : '';
}
