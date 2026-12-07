import { DOCUMENT, Injectable, inject } from '@angular/core';

/** What the desktop host exposes for the window itself. */
export interface CxHostWindow {
  minimize?(): void;
  toggleMaximize?(): void;
  close?(): void;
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
 * Only a frameless window needs it: there the page draws the buttons and the host has to carry
 * them out. In a browser tab, and wherever the system draws the frame, nothing here is called.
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

  private host(): CxHostWindow | undefined {
    return this.document.defaultView?.cxHost?.window;
  }
}
