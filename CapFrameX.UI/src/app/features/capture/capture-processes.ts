import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';

import { CaptureProcessDto } from '../../data-access/capture-contracts';
import { Icon } from '../../ui/icon/icon';
import { SearchField } from '../../ui/search-field/search-field';
import { CaptureProcessCard } from './capture-process-card';
import { CaptureStore } from './capture-store';

/**
 * The context list of the capture view: the presenting processes, the target on top, then the
 * others, then the ignored ones.
 *
 * Clicking a process pins it as the target; the service otherwise picks the game by its rules
 * (GPU load, the previous target, known games). Pinning never touches the ignore list, and the
 * ignore list is edited here too: the eye on a card, or the list of names behind "Manage".
 */
@Component({
  selector: 'cx-capture-processes',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CaptureProcessCard, Icon, SearchField],
  host: { class: 'cx-capture-processes' },
  template: `
    <header>
      <h2>
        Processes
        @if (store.presentingCount() > 0) {
          <span class="count">{{ store.presentingCount() }}</span>
        }
      </h2>
      <button
        type="button"
        class="cx-icon-button"
        aria-label="Let the service choose the target"
        title="Let the service choose the target"
        [disabled]="!store.target()?.pinned"
        (click)="store.unpin()"
      >
        <cx-icon name="refresh" [size]="16" />
      </button>
      <button
        type="button"
        class="cx-icon-button"
        [class.on]="managing()"
        aria-label="Ignore list"
        title="Ignore list"
        [attr.aria-pressed]="managing()"
        (click)="managing.set(!managing())"
      >
        <cx-icon name="eye-off" [size]="16" />
      </button>
    </header>

    <cx-search-field [(value)]="store.filter" placeholder="Filter processes" />

    <div class="sections">
      @if (!store.available()) {
        <p class="note">{{ store.unavailableReason() ?? 'This service cannot capture.' }}</p>
      } @else if (store.processes() === null) {
        <p class="note">Asking the service…</p>
      } @else {
        <h3 class="section" id="cx-capture-target">
          Target
          @if (store.target(); as target) {
            <span class="badge">{{ target.pinned ? 'pinned' : 'auto-selected' }}</span>
          }
        </h3>
        @if (store.listedTarget(); as target) {
          <div role="list" aria-labelledby="cx-capture-target">
            <cx-capture-process-card [process]="target" (ignoreToggled)="toggleIgnore($event)" />
          </div>
        } @else {
          <p class="note">{{ noTarget() }}</p>
        }

        @if (store.alsoPresenting().length > 0) {
          <h3 class="section" id="cx-capture-others">Also presenting</h3>
          <div role="list" class="cards" aria-labelledby="cx-capture-others">
            @for (process of store.alsoPresenting(); track process.processId) {
              <cx-capture-process-card
                [process]="process"
                (picked)="store.pin($event.processId)"
                (ignoreToggled)="toggleIgnore($event)"
              />
            }
          </div>
        }

        <h3 class="section" id="cx-capture-ignored">
          Ignored
          <button type="button" class="link" [attr.aria-expanded]="managing()" aria-controls="cx-capture-ignore-list" (click)="managing.set(!managing())">
            {{ managing() ? 'Done' : 'Manage' }}
          </button>
        </h3>
        @if (store.ignoredPresenting().length > 0) {
          <div role="list" class="cards" aria-labelledby="cx-capture-ignored">
            @for (process of store.ignoredPresenting(); track process.processId) {
              <cx-capture-process-card [process]="process" (ignoreToggled)="toggleIgnore($event)" />
            }
          </div>
        }
        @if (managing()) {
          <ul class="names" id="cx-capture-ignore-list" aria-label="Ignored processes">
            @for (name of ignoredNames(); track name) {
              <li>
                <span>{{ name }}</span>
                <button type="button" class="cx-icon-button small" [attr.aria-label]="'Watch ' + name + ' again'" (click)="store.unignore(name)">
                  <cx-icon name="x" [size]="12" />
                </button>
              </li>
            } @empty {
              <li class="faint">Nothing matches.</li>
            }
          </ul>
        } @else {
          <div class="ignored-summary">
            <p class="title">{{ ignoredCount() }} processes</p>
            <p class="meta">{{ ignoredPreview() }}</p>
          </div>
        }
      }
    </div>

    <p class="footer">With several processes the game is picked by GPU load and what was captured before. Click one to pin it.</p>
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      flex-direction: column;
      gap: var(--cx-space-3);
      width: var(--cx-list-width);
      padding: var(--cx-list-top) var(--cx-space-4) 0;
      border-right: 1px solid var(--cx-line);
      background: var(--cx-bg-panel);
      overflow: hidden;
    }

    header {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-1);
      height: var(--cx-list-header);
      padding-left: var(--cx-space-2);
    }

    h2 {
      display: flex;
      flex: 1;
      align-items: center;
      gap: 7px;
      font-size: var(--cx-text-13);
      font-weight: var(--cx-heading-weight);
    }

    .count {
      padding: 1px 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-hover-strong);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
    }

    .cx-icon-button:disabled {
      opacity: 0.4;
      cursor: default;
    }

    .cx-icon-button.on {
      background: var(--cx-bg-accent);
      color: var(--cx-text-accent);
    }

    .sections {
      display: flex;
      flex: 1;
      flex-direction: column;
      gap: var(--cx-space-1);
      min-height: 0;
      padding-bottom: var(--cx-space-4);
      overflow-y: auto;
    }

    .cards {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-1);
    }

    .section {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin: var(--cx-space-4) 0 var(--cx-space-2);
      padding: 0 var(--cx-space-2);
      color: var(--cx-heading-color);
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    .section:first-child {
      margin-top: var(--cx-space-2);
    }

    .badge {
      padding: 1px 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-bg-accent);
      color: var(--cx-text-accent);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      letter-spacing: 0;
      text-transform: none;
    }

    .link {
      padding: 0;
      border: 0;
      background: none;
      color: var(--cx-text-accent);
      font-size: var(--cx-text-11);
      font-weight: var(--cx-weight-medium);
      letter-spacing: 0;
      text-transform: none;
      cursor: pointer;
    }

    .note {
      padding: var(--cx-space-2);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.5;
    }

    .ignored-summary {
      padding: 7px var(--cx-space-4);
      color: var(--cx-text-faint);
    }

    .ignored-summary .title {
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
    }

    .ignored-summary .meta {
      overflow: hidden;
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .names {
      display: flex;
      flex-direction: column;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .names li {
      display: flex;
      align-items: center;
      justify-content: space-between;
      min-height: 24px;
      padding: 0 var(--cx-space-2) 0 var(--cx-space-4);
      border-radius: var(--cx-radius-sm);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .names li:hover {
      background: var(--cx-hover);
    }

    .cx-icon-button.small {
      width: 20px;
      height: 20px;
    }

    .faint {
      color: var(--cx-text-faint);
    }

    .footer {
      flex: none;
      margin: 0 calc(-1 * var(--cx-space-4));
      padding: var(--cx-space-4) var(--cx-space-6);
      border-top: 1px solid var(--cx-line);
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      line-height: 1.45;
    }
  `,
})
export class CaptureProcesses {
  protected readonly store = inject(CaptureStore);

  /** Whether the ignore list is open for editing. */
  protected readonly managing = signal(false);

  protected readonly ignoredCount = computed(() => this.store.processes()?.ignoredNames.length ?? 0);

  protected readonly ignoredPreview = computed(() => {
    const names = this.store.processes()?.ignoredNames ?? [];

    return names.length > 3 ? `${names.slice(0, 3).join(', ')}, …` : names.join(', ');
  });

  /** The ignore list, narrowed by the filter. */
  protected readonly ignoredNames = computed(() => {
    const text = this.store.filter().trim().toLowerCase();
    const names = this.store.processes()?.ignoredNames ?? [];

    return text ? names.filter((name) => name.toLowerCase().includes(text)) : names;
  });

  protected readonly noTarget = computed(() => {
    const processes = this.store.processes();

    if (!processes?.watching) {
      return 'The service is starting its frame source…';
    }

    const candidates = processes.processes.filter((process) => !process.ignored).length;

    return candidates > 1
      ? 'Several processes present and none is clearly the game. Click one to capture it.'
      : 'No process is presenting. Start a game, and it appears here.';
  });

  protected toggleIgnore(process: CaptureProcessDto): void {
    void (process.ignored ? this.store.unignore(process.name) : this.store.ignore(process.name));
  }
}
