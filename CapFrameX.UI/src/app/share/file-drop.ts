import { ChangeDetectionStrategy, Component, DOCUMENT, Injector, inject, signal } from '@angular/core';

import { ErrorSurface } from '../core/http/error-surface';

/**
 * A file that is dragged into the window, wherever it is let go: captures somebody has handed over.
 *
 * A view that takes files itself, as the overlay editor takes pictures, prevents the default, and this keeps out of it. Any other file is caught
 * here in any case: the browser would leave the page for it.
 *
 * The same for a file the user has opened with this program, by a double click on it: the desktop host has it then.
 *
 * What opens a file is read only when there is one: this is part of the window from its first moment, and that is not.
 */
@Component({
  selector: 'cx-file-drop',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:dragover)': 'over($event)',
    '(window:dragleave)': 'left($event)',
    '(window:drop)': 'dropped($event)',
  },
  template: `
    @if (shown()) {
      <div class="veil"><p>Let go to see what is in it</p></div>
    }
  `,
  styles: `
    .veil {
      position: fixed;
      z-index: 900;
      display: grid;
      place-items: center;
      background: color-mix(in srgb, var(--cx-accent) 14%, transparent);
      box-shadow: inset 0 0 0 2px var(--cx-accent);
      inset: 0;
      pointer-events: none;
    }

    p {
      padding: var(--cx-space-5) var(--cx-space-7);
      border: 1px solid var(--cx-card-border);
      border-radius: var(--cx-card-radius);
      background: var(--cx-bg-raised);
      color: var(--cx-text);
      font-size: var(--cx-text-13);
      font-weight: var(--cx-weight-medium);
    }
  `,
})
export class FileDrop {
  private readonly injector = inject(Injector);
  private readonly errors = inject(ErrorSurface);

  protected readonly shown = signal(false);

  constructor() {
    const window = inject(DOCUMENT).defaultView;

    if (window?.cxHost?.files?.opened) {
      window.cxOpened = () => void this.openedByTheHost();
      // The one this window was started with.
      void this.openedByTheHost();
    }
  }

  protected over(event: DragEvent): void {
    if (event.defaultPrevented || !event.dataTransfer?.types.includes('Files')) {
      this.shown.set(false);

      return;
    }

    event.preventDefault();
    event.dataTransfer.dropEffect = 'copy';
    this.shown.set(true);
  }

  protected left(event: DragEvent): void {
    // Out of the window, and not from one thing in it to the next.
    if (event.relatedTarget === null) {
      this.shown.set(false);
    }
  }

  protected dropped(event: DragEvent): void {
    this.shown.set(false);

    const dropped = event.dataTransfer?.files;

    if (event.defaultPrevented || !dropped?.length) {
      return;
    }

    event.preventDefault();

    if (dropped.length > 1) {
      this.errors.report({
        status: 0,
        title: 'One file at a time.',
        detail: 'A whole folder of captures is imported in the settings, under Paths and storage.',
      });

      return;
    }

    void this.open(dropped[0]);
  }

  private async openedByTheHost(): Promise<void> {
    const name = await window.cxHost?.files?.opened?.('');

    if (name) {
      const { SharedFiles } = await import('./shared-files');

      await this.injector.get(SharedFiles).openFromHost(name);
    }
  }

  private async open(file: File): Promise<void> {
    const { SharedFiles } = await import('./shared-files');

    await this.injector.get(SharedFiles).open(file, file.name);
  }
}
