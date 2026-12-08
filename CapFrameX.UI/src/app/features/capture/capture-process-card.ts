import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { CaptureProcessDto } from '../../data-access/capture-contracts';
import { Icon } from '../../ui/icon/icon';
import { Sparkline } from '../../ui/sparkline/sparkline';

/**
 * One presenting process in the capture's list: its name, its frame rate, how it presents, and the
 * shape of its last frames.
 *
 * Built like the library's record card, so the two context lists read alike - but as a list item
 * holding two buttons rather than as an option: the card captures the process, the eye beside it
 * puts the process on the ignore list or takes it off, and an option may not hold a control of its
 * own. The eye shows on hover and on focus. An ignored process is not offered for capture.
 */
@Component({
  selector: 'cx-capture-process-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Sparkline],
  host: {
    class: 'cx-capture-process-card',
    role: 'listitem',
    '[class.target]': 'process().isTarget',
    '[class.ignored]': 'process().ignored',
    '[attr.data-pid]': 'process().processId',
  },
  template: `
    <button
      type="button"
      class="pick"
      [attr.title]="tooltip()"
      [attr.aria-current]="process().isTarget ? 'true' : null"
      [disabled]="process().ignored"
      (click)="picked.emit(process())"
    >
      <!-- The name is the card's own text, so what is read is what is shown; the hidden words say
           what pressing it does. -->
      <span class="title">
        @if (!process().isTarget && !process().ignored) {
          <span class="cx-visually-hidden">Capture </span>
        }
        {{ title() }}
        @if (process().isTarget) {
          <span class="cx-visually-hidden">, the capture target,</span>
        }
      </span>
      <span class="value">
        @if (!process().ignored) {
          {{ fps() }}<span class="unit">fps</span>
        }
      </span>
      <span class="meta">{{ meta() }}</span>
      @if (process().recentFrameTimes.length > 1 && !process().ignored) {
        <cx-sparkline class="spark" [points]="process().recentFrameTimes" [width]="56" [height]="15" />
      }
    </button>
    <button
      type="button"
      class="action"
      [attr.aria-label]="process().ignored ? 'Watch ' + process().name + ' again' : 'Ignore ' + process().name"
      [attr.title]="process().ignored ? 'Take off the ignore list' : 'Put on the ignore list'"
      (click)="toggleIgnore($event)"
    >
      <cx-icon [name]="process().ignored ? 'eye' : 'eye-off'" [size]="14" />
    </button>
  `,
  styles: `
    :host {
      position: relative;
      display: block;
      flex: none;

      --cx-sparkline: var(--cx-text-faint);
    }

    .pick {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      align-items: center;
      gap: 1px var(--cx-space-4);
      width: 100%;
      padding: 7px var(--cx-space-4);
      border: 1px solid transparent;
      border-radius: var(--cx-item-radius);
      background: transparent;
      color: inherit;
      font: inherit;
      text-align: left;
      cursor: pointer;
    }

    .pick:disabled {
      cursor: default;
    }

    :host(:hover) .pick,
    .pick:focus-visible {
      background: var(--cx-hover);
    }

    :host(.target) .pick {
      border-color: var(--cx-select-border);
      background: var(--cx-select-bg);
    }

    :host(.target) {
      --cx-sparkline: var(--cx-text-accent);
    }

    :host(.ignored) {
      color: var(--cx-text-faint);
    }

    .title,
    .meta {
      display: block;
      min-width: 0;
    }

    .title {
      overflow: hidden;
      font-size: 12.5px;
      font-weight: var(--cx-weight-medium);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .value {
      font-size: var(--cx-text-12);
      font-weight: var(--cx-weight-semibold);
      font-variant-numeric: tabular-nums;
      text-align: right;
      white-space: nowrap;
    }

    .unit {
      margin-left: 2px;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-10);
      font-weight: var(--cx-weight-normal);
    }

    .meta {
      overflow: hidden;
      color: var(--cx-text-faint);
      font-size: var(--cx-text-11);
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    :host(.target) .meta {
      color: var(--cx-text-muted);
    }

    .spark {
      display: block;
      justify-self: end;
      width: 56px;
      height: 15px;
    }

    .action {
      position: absolute;
      top: 5px;
      right: 5px;
      display: none;
      place-items: center;
      width: 22px;
      height: 22px;
      padding: 0;
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius-sm);
      background: var(--cx-bg-raised);
      color: var(--cx-text-muted);
      cursor: pointer;
    }

    :host(:hover) .action,
    :host(:focus-within) .action {
      display: grid;
    }

    .action:hover {
      color: var(--cx-text);
    }
  `,
})
export class CaptureProcessCard {
  readonly process = input.required<CaptureProcessDto>();

  /** Asks to put the process on the ignore list, or to take it off. */
  readonly ignoreToggled = output<CaptureProcessDto>();

  /** Asks to capture this process. */
  readonly picked = output<CaptureProcessDto>();

  /** The executable, as the frame source names it; the game's name is in the tooltip. */
  protected readonly title = computed(() => this.process().name);

  protected readonly fps = computed(() => Math.round(this.process().framesPerSecond));

  protected readonly meta = computed(() => {
    const process = this.process();

    if (process.ignored) {
      return 'Ignored';
    }

    const parts = [process.graphicsApi, process.presentMode].filter((part): part is string => !!part);

    if (process.hasGeneratedFrames) {
      parts.push('frame generation');
    }

    if (process.idleSeconds > 2) {
      parts.push(`idle ${process.idleSeconds} s`);
    }

    return parts.join(' · ') || 'Presenting';
  });

  protected readonly tooltip = computed(() => {
    const process = this.process();
    const lines = [process.gameName ? `${process.gameName} (${process.name}, PID ${process.processId})` : `${process.name}, PID ${process.processId}`];

    if (process.gpuBusyShare !== null) {
      lines.push(`GPU busy ${Math.round(process.gpuBusyShare * 100)} %`);
    }

    if (!process.isTarget && !process.ignored) {
      lines.push('Click to capture this process');
    }

    return lines.join('\n');
  });

  protected toggleIgnore(event: Event): void {
    event.stopPropagation();
    this.ignoreToggled.emit(this.process());
  }
}
