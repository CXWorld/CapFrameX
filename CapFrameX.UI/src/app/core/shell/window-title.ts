import { Injectable, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** What the application is called in a window title. */
export const APPLICATION_NAME = 'CapFrameX';

/**
 * The window's title: the open view, then the application.
 *
 * "Analysis — CapFrameX" is what a task bar, an Alt+Tab list and the title bar KWin draws show, so
 * the view comes first - it is the part that tells two windows apart. The shell's own header reads
 * the view's name from here as well, so the two cannot disagree.
 */
@Injectable({ providedIn: 'root' })
export class WindowTitle extends TitleStrategy {
  private readonly title = inject(Title);

  /** The name of the open view, or nothing before the first navigation. */
  readonly view = signal('');

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const view = this.buildTitle(snapshot) ?? '';

    this.view.set(view);
    this.title.setTitle(view ? `${view} — ${APPLICATION_NAME}` : APPLICATION_NAME);
  }
}
