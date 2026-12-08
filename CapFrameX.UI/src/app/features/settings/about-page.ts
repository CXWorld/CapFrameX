import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { Card } from '../../ui/card/card';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * About: the service's version and where it keeps its files.
 *
 * The folders are text to read and copy. Opening one in the file manager is a call to the desktop
 * host (UI plan 6.2), which does not exist yet.
 */
@Component({
  selector: 'cx-about-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, SettingRow, SettingsPageHeader],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="about" [resettable]="false" />

    <div class="cards">
      <cx-card heading="CapFrameX service">
        @if (store.version(); as version) {
          <cx-setting-row name="Version"><span class="value">{{ version.informationalVersion }}</span></cx-setting-row>
          <cx-setting-row name="Platform">
            <span class="value">{{ version.platform }} · {{ version.processArchitecture }}</span>
          </cx-setting-row>
          <cx-setting-row name="Runtime"><span class="value">{{ version.targetFramework }}</span></cx-setting-row>
        } @else {
          <p class="missing">The service has not said which version it is.</p>
        }
      </cx-card>

      <cx-card heading="Folders">
        @if (store.paths(); as paths) {
          <dl>
            <dt>Configuration</dt>
            <dd>{{ paths.configurationDirectory }}</dd>
            <dt>Data</dt>
            <dd>{{ paths.dataDirectory }}</dd>
            <dt>Logs</dt>
            <dd>{{ paths.logDirectory }}</dd>
            @if (store.settings(); as settings) {
              <dt>Captures</dt>
              <dd>{{ settings.paths.captureDirectory }}</dd>
            }
          </dl>
          @if (paths.isPortable) {
            <p class="note">Portable: everything is kept next to the application.</p>
          }
        } @else {
          <p class="missing">The service has not said where it keeps its files.</p>
        }
      </cx-card>
    </div>
  `,
  styles: [
    SETTINGS_PAGE_STYLES,
    `
    .value {
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      user-select: text;
    }

    dl {
      display: grid;
      grid-template-columns: auto minmax(0, 1fr);
      gap: var(--cx-space-3) var(--cx-space-6);
      margin: 0;
      font-size: var(--cx-text-12);
    }

    dt {
      color: var(--cx-text-muted);
    }

    dd {
      margin: 0;
      word-break: break-all;
      user-select: text;
    }

    .missing,
    .note {
      color: var(--cx-text-faint);
      font-size: var(--cx-text-12);
    }

    .note {
      margin-top: var(--cx-space-4);
    }
  `,
  ],
})
export class AboutPage {
  protected readonly store = inject(SettingsStore);
}
