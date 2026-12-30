import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';

import { HostWindow } from '../host/host-window';
import { Skin } from '../host/skin';
import { ErrorSurface } from '../http/error-surface';
import { Icon } from '../../ui/icon/icon';
import { ServiceStatus } from '../service/service-status';
import { SystemSwitches } from '../service/system-switches';
import { Updates } from '../updates/updates';
import { AppMode } from './app-mode';

/**
 * The status bar along the bottom.
 *
 * It answers one question at a glance - is the service there - and carries the failure surface,
 * because a refused request is the other thing a user needs to see without going looking for it.
 *
 * It also names the app mode (UI plan 4a), at its end, where the mockups put the version: a
 * window that leaves views out should say that it does. A compact window keeps these two and
 * nothing else.
 *
 * And it says when there is a newer version, which is the way to its page in the settings, and what of this PC changes a
 * measurement (`SystemSwitches`), where there is room for it.
 *
 * GNOME applications have no status bar. There the state of the service is a pill in the header
 * bar, and this component only floats the failures over the bottom of the window, the way a
 * libadwaita toast does.
 */
@Component({
  selector: 'cx-status-bar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, RouterLink],
  host: {
    class: 'cx-status-bar',
    '[class.floating]': "skin.name() === 'gnome'",
  },
  template: `
    <span class="service" [class.online]="status.online()">
      <span class="dot" aria-hidden="true"></span>
      {{ status.description() }}
    </span>
    @if (status.gone() && window.present) {
      <button type="button" class="cx-link start" title="Look for the service and start it" (click)="window.startService()">Start</button>
    }

    <span class="spacer"></span>

    @for (error of errors.errors(); track error.id) {
      <span class="error" role="status">
        <span class="title">{{ error.title }}</span>
        @if (error.detail) {
          <span class="detail">{{ error.detail }}</span>
        }
        <button type="button" (click)="errors.dismiss(error.id)" aria-label="Dismiss">
          <cx-icon name="x" [size]="14" />
        </button>
      </span>
    }

    @if (updates.news(); as version) {
      <a class="cx-link update" routerLink="/settings/updates">
        <cx-icon name="download" [size]="13" />
        Update {{ version }}
      </a>
    }

    @if (system.switches(); as switches) {
      @if (switches.length > 0) {
        <span class="switches">
          @for (item of switches; track item.name) {
            <span [attr.title]="item.title">{{ item.name }}: <b>{{ item.state }}</b></span>
          }
        </span>
      }
    }

    <span class="mode">
      <cx-icon [name]="mode.profile().icon" [size]="13" />
      Mode: <b>{{ mode.profile().label }}</b>
    </span>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      flex: none;
      gap: var(--cx-space-3);
      height: var(--cx-status-height);
      padding: 0 var(--cx-space-5);
      border-top: 1px solid var(--cx-line);
      background: var(--cx-status-bg);
      color: var(--cx-text-muted);
      font-size: var(--cx-text-11);
    }

    :host(.floating) {
      position: absolute;
      z-index: 2;
      bottom: var(--cx-space-5);
      left: 50%;
      height: auto;
      padding: 0;
      border: 0;
      background: transparent;
      transform: translateX(-50%);
    }

    :host(.floating) .service,
    :host(.floating) .start,
    :host(.floating) .update,
    :host(.floating) .spacer,
    :host(.floating) .switches,
    :host(.floating) .mode {
      display: none;
    }

    :host(.floating) .error {
      padding: var(--cx-space-3) var(--cx-space-5);
      border-radius: var(--cx-radius-lg);
      background: var(--cx-bg-raised);
      box-shadow: 0 6px 24px rgb(0 0 0 / 0.35);
      color: var(--cx-text);
      font-size: var(--cx-text-12);
    }

    .service {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-2);
    }

    .dot {
      width: 7px;
      height: 7px;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-text-faint);
    }

    .service.online .dot {
      background: var(--cx-good);
    }

    button.start {
      color: var(--cx-text-accent);
    }

    .spacer {
      flex: 1;
    }

    .update {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      color: var(--cx-text-accent);
      white-space: nowrap;
    }

    .switches {
      display: inline-flex;
      gap: var(--cx-space-5);
      padding-right: var(--cx-space-3);
      white-space: nowrap;
    }

    .switches b {
      color: var(--cx-text);
      font-weight: var(--cx-weight-medium);
    }

    /* A compact window, and one in which a failure needs the room. */
    @media (max-width: 860px) {
      .switches {
        display: none;
      }
    }

    .error ~ .switches {
      display: none;
    }

    .mode {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      white-space: nowrap;
    }

    .mode cx-icon {
      color: var(--cx-text-faint);
    }

    .mode b {
      color: var(--cx-text);
      font-weight: var(--cx-weight-medium);
    }

    .error {
      display: inline-flex;
      align-items: center;
      gap: var(--cx-space-2);
      padding: 1px var(--cx-space-2);
      border-radius: var(--cx-radius);
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
      max-width: 60ch;
    }

    .title {
      flex: none;
      font-weight: var(--cx-weight-medium);
      white-space: nowrap;
    }

    .detail {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    button {
      display: inline-flex;
      align-items: center;
      padding: 0;
      border: 0;
      background: transparent;
      color: inherit;
      cursor: pointer;
    }
  `,
})
export class StatusBar {
  protected readonly skin = inject(Skin);
  protected readonly status = inject(ServiceStatus);
  protected readonly system = inject(SystemSwitches);
  protected readonly window = inject(HostWindow);
  protected readonly errors = inject(ErrorSurface);
  protected readonly mode = inject(AppMode);
  protected readonly updates = inject(Updates);
}
