import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { CaptureStore } from './capture-store';

/** What the capture did lately: targets, starts, saved runs, refusals. */
@Component({
  selector: 'cx-capture-log',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { class: 'cx-capture-log' },
  template: `
    <div class="card-h">
      <cx-icon name="list-details" [size]="15" />
      <h4>Capture log</h4>
    </div>
    <div class="log" role="log" aria-label="Capture log">
      @for (entry of newestFirst(); track $index) {
        <div [class]="entry.level"><time>{{ time(entry.at) }}</time>{{ entry.text }}</div>
      } @empty {
        <div class="faint">Nothing yet.</div>
      }
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
      min-width: 0;
      min-height: 0;
      padding: var(--cx-space-5) var(--cx-space-6);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-card-bg);
      box-shadow: var(--cx-card-shadow);
    }

    .card-h {
      display: flex;
      align-items: center;
      gap: var(--cx-space-3);
      color: var(--cx-heading-color);
    }

    h4 {
      font-size: var(--cx-heading-size);
      font-weight: var(--cx-heading-weight);
      letter-spacing: var(--cx-heading-spacing);
      text-transform: var(--cx-heading-transform);
    }

    /* Newest first in the DOM and reversed on screen: the lines read in order and the scroll
       position rests on the newest. */
    .log {
      display: flex;
      flex-direction: column-reverse;
      gap: 3px;
      min-height: 0;
      overflow-y: auto;
      color: var(--cx-text-muted);
      font-family: var(--cx-font-mono);
      font-size: var(--cx-text-11);
      line-height: 1.5;
    }

    time {
      margin-right: var(--cx-space-3);
      color: var(--cx-text-faint);
    }

    .warning {
      color: var(--cx-warn);
    }

    .error {
      color: var(--cx-alert-text);
    }

    .faint {
      color: var(--cx-text-faint);
    }
  `,
})
export class CaptureLog {
  private readonly store = inject(CaptureStore);

  protected readonly newestFirst = computed(() => [...this.store.log()].reverse());

  protected time(at: string): string {
    return new Date(at).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' });
  }
}
