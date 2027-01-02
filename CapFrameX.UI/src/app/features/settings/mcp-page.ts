import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';

import { RUNTIME_CONFIG } from '../../core/config/runtime-config';
import { Card } from '../../ui/card/card';
import { Icon } from '../../ui/icon/icon';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { Switch } from '../../ui/switch/switch';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/** What of the page can be copied. */
type Copied = 'address' | 'token' | 'command';

/**
 * AI access: the MCP server, its address and the token a client has to send.
 *
 * The token is hidden until somebody asks for it: whoever has it can use CapFrameX on this PC, and pictures of settings are shared. The command for
 * Claude Code is shown with dots in its place and copied with the token in it. Resetting the page would only lock clients out, so there is no reset.
 */
@Component({
  selector: 'cx-mcp-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Icon, SettingRow, SettingsPageHeader, Switch],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="mcp" [resettable]="false" />

    @if (mcp(); as mcp) {
      <div class="cards">
        <cx-card heading="Access">
          <cx-setting-row name="Let AI assistants use CapFrameX" hint="Programs on this PC that have the access token. Takes effect at once.">
            <cx-switch label="Let AI assistants use CapFrameX" [checked]="mcp.enabled" (checkedChange)="save({ enabled: $event })" />
          </cx-setting-row>
          @if (mcp.enabled) {
            <cx-setting-row name="Access token" hint="With a new one, every assistant that has the old one is refused and has to be connected again.">
              <button type="button" class="cx-button" [disabled]="store.saving()" (click)="renew()">
                <cx-icon name="refresh" [size]="15" />
                New token
              </button>
            </cx-setting-row>
          }
          <p class="note">
            An assistant can read captures, sensors and settings, start and stop captures, comment on captures, change settings and overlay designs,
            and delete designs. It cannot delete captures, and it cannot change the capture folder or this page. What it reads goes to the service
            behind it, such as Anthropic's or OpenAI's.
          </p>
        </cx-card>

        @if (mcp.enabled) {
          <cx-card heading="Connecting an assistant">
            <div class="fields">
              <div class="field">
                <p class="label" id="mcp-address">Address (MCP over HTTP)</p>
                <div class="row">
                  <code aria-labelledby="mcp-address">{{ address }}</code>
                  <button type="button" class="cx-button" aria-label="Copy the address" (click)="copy('address', address)">
                    <cx-icon [name]="copied() === 'address' ? 'check' : 'copy'" [size]="15" />
                  </button>
                </div>
              </div>

              <div class="field">
                <p class="label" id="mcp-token">Access token, sent as <span class="code">Authorization: Bearer …</span></p>
                <div class="row">
                  <code aria-labelledby="mcp-token">{{ shown() ? mcp.accessToken : hidden }}</code>
                  <button type="button" class="cx-button" [attr.aria-label]="shown() ? 'Hide the access token' : 'Show the access token'" (click)="shown.set(!shown())">
                    <cx-icon [name]="shown() ? 'eye-off' : 'eye'" [size]="15" />
                  </button>
                  <button type="button" class="cx-button" aria-label="Copy the access token" (click)="copy('token', mcp.accessToken!)">
                    <cx-icon [name]="copied() === 'token' ? 'check' : 'copy'" [size]="15" />
                  </button>
                </div>
              </div>

              <div class="field">
                <p class="label" id="mcp-command">Claude Code: run this once in a terminal</p>
                <div class="row">
                  <code aria-labelledby="mcp-command">{{ command(hidden) }}</code>
                  <button type="button" class="cx-button" aria-label="Copy the command" (click)="copy('command', command(mcp.accessToken!))">
                    <cx-icon [name]="copied() === 'command' ? 'check' : 'copy'" [size]="15" />
                  </button>
                </div>
              </div>
            </div>
            <p class="note" role="status">{{ message() }}</p>
          </cx-card>
        }
      </div>
    } @else if (store.settings()) {
      <p class="note">This service has no MCP server.</p>
    }
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    `
    .note,
    .label {
      margin: 0;
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }

    cx-setting-row + .note {
      margin-top: var(--cx-space-4);
    }

    .fields {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-5);
    }

    .fields + .note:not(:empty) {
      margin-top: var(--cx-space-4);
    }

    .label {
      margin-bottom: var(--cx-space-2);
    }

    .row {
      display: flex;
      align-items: flex-start;
      gap: var(--cx-space-3);
    }

    .row .cx-button {
      flex: none;
    }

    code,
    .code {
      font-family: ui-monospace, 'Cascadia Mono', Consolas, 'Noto Sans Mono', monospace;
      font-size: 11.5px;
    }

    code {
      flex: 1;
      min-width: 0;
      padding: var(--cx-space-2) var(--cx-space-3);
      border: 1px solid var(--cx-line);
      border-radius: var(--cx-radius);
      background: var(--cx-bg);
      line-height: 1.6;
      overflow-wrap: anywhere;
      user-select: text;
    }
  `,
  ],
})
export class McpPage {
  protected readonly store = inject(SettingsStore);

  /** Where the server answers: at the service this window talks to. */
  protected readonly address = `${inject(RUNTIME_CONFIG).apiBaseUrl}/mcp`;

  protected readonly hidden = '••••••••••••';
  protected readonly mcp = computed(() => this.store.settings()?.mcp ?? null);
  protected readonly shown = signal(false);
  protected readonly copied = signal<Copied | null>(null);
  protected readonly message = signal('');

  protected command(token: string): string {
    return `claude mcp add -s user capframex --transport http ${this.address} --header "Authorization: Bearer ${token}"`;
  }

  /** A refusal is named by the error surface, as that of every setting. */
  protected save(mcp: { enabled?: boolean; renewToken?: boolean }): Promise<void> {
    return this.store.save({ mcp }).catch(() => undefined);
  }

  protected async renew(): Promise<void> {
    this.copied.set(null);
    await this.save({ renewToken: true });
    this.message.set('There is a new access token.');
  }

  protected async copy(what: Copied, text: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(what);
      this.message.set({ address: 'Address copied.', token: 'Access token copied.', command: 'Command copied, with the access token in it.' }[what]);
    } catch {
      this.copied.set(null);
      this.message.set('The clipboard refused it.');
    }
  }
}
