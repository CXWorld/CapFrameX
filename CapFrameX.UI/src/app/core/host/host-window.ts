import { DOCUMENT, Injectable, inject } from '@angular/core';

/**
 * How the window should be laid out for an app mode (UI plan 4a).
 *
 * The size is the one the mode is designed for. A host that remembers what the user made of the
 * window for that mode ("Remember size and position", per display) restores that instead; one that
 * cannot resize - a browser tab - ignores the call.
 */
export interface HostWindowLayout {
  /** The mode, as the shell names it. */
  readonly mode: string;

  /** `compact` is the single-column window of the Capture and Overlay modes. */
  readonly layout: 'full' | 'compact';

  /** The size the mode asks for, in CSS pixels. */
  readonly width: number;
  readonly height: number;
}

/** What the desktop host exposes for the window itself. */
export interface CxHostWindow {
  minimize?(): void;
  toggleMaximize?(): void;
  close?(): void;

  /** Lays the window out for an app mode: called at start and on every switch. */
  setLayout?(layout: HostWindowLayout): void;
}

/** The host bridge, as far as the page uses it. */
export interface CxHostBridge {
  readonly window?: CxHostWindow;
}

declare global {
  interface Window {
    cxHost?: CxHostBridge;
  }
}

/**
 * The window this page is shown in.
 *
 * The window buttons need it where the page draws the frame, and the app modes to ask for the
 * window's size. In a browser tab there is no host, and every call here does nothing.
 */
@Injectable({ providedIn: 'root' })
export class HostWindow {
  private readonly document = inject(DOCUMENT);

  minimize(): void {
    this.host()?.minimize?.();
  }

  toggleMaximize(): void {
    this.host()?.toggleMaximize?.();
  }

  close(): void {
    this.host()?.close?.();
  }

  /** Asks the host to lay the window out for an app mode. */
  setLayout(layout: HostWindowLayout): void {
    this.host()?.setLayout?.(layout);
  }

  private host(): CxHostWindow | undefined {
    return this.document.defaultView?.cxHost?.window;
  }
}
