import { DOCUMENT, Injectable, inject } from '@angular/core';

/**
 * How the window should be laid out for an app mode (UI plan 4a).
 *
 * The size is the one the mode is designed for. A host that remembers what the user made of the
 * window for that mode ("Remember size and position", per display) restores that instead, if
 * `remember` says so; one that cannot resize - a browser tab - ignores the call.
 */
export interface HostWindowLayout {
  /** The mode, as the shell names it. */
  readonly mode: string;

  /** `compact` is the single-column window of the Capture and Overlay modes. */
  readonly layout: 'full' | 'compact';

  /** The size the mode asks for, in CSS pixels. */
  readonly width: number;
  readonly height: number;

  /** The user's setting. Left out as long as the service has not said it: the host goes by what it heard last. */
  readonly remember?: boolean;
}

/** What the desktop host exposes for the window itself. */
export interface CxHostWindow {
  minimize?(): void;
  toggleMaximize?(): void;
  close?(): void;

  /** Lays the window out for an app mode: called at start and on every switch. */
  setLayout?(layout: HostWindowLayout): void;
}

/**
 * What it exposes for folders and files. An answer is `shown`, `missing` or `failed`; a chosen folder is its path; what came of
 * the file the page saves next is `saved:` and its name, `cancelled` or `failed`.
 */
export interface CxHostFiles {
  chooseFolder?(purpose: string): Promise<string | null>;
  openFolder?(folder: string): Promise<string | null>;
  revealRecord?(id: string): Promise<string | null>;
  saved?(name: string): Promise<string | null>;

  /**
   * The name of the file the user has opened with this program, by a double click, or null. What is in it the host gives out once, at
   * `/host/opened`; where it is, it does not say. The argument has no meaning. When another one is opened, the host calls `window.cxOpened`.
   */
  opened?(about: string): Promise<string | null>;
}

/** And for the service it found or started. `ready` and `repair` are for the host's own page, before there is a service. */
export interface CxHostService {
  /** Looks for the service once more and starts it. The host shows how that goes and loads the page anew. */
  retry?(): void;
}

/** The host bridge, as far as the page uses it. */
export interface CxHostBridge {
  readonly window?: CxHostWindow;
  readonly files?: CxHostFiles;
  readonly service?: CxHostService;
}

declare global {
  interface Window {
    cxHost?: CxHostBridge;

    /** The page's, for the host to call: the user has opened a file with this program (`CxHostFiles.opened`). */
    cxOpened?: () => void;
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

  /** Whether there is a window of our own: a browser tab is none. */
  readonly present = this.host() !== undefined;

  minimize(): void {
    this.host()?.minimize?.();
  }

  toggleMaximize(): void {
    this.host()?.toggleMaximize?.();
  }

  close(): void {
    this.host()?.close?.();
  }

  /** Has the host look for the service once more, and start it. */
  startService(): void {
    this.document.defaultView?.cxHost?.service?.retry?.();
  }

  /** Asks the host to lay the window out for an app mode. */
  setLayout(layout: HostWindowLayout): void {
    this.host()?.setLayout?.(layout);
  }

  private host(): CxHostWindow | undefined {
    return this.document.defaultView?.cxHost?.window;
  }
}
