import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { HostFiles, HostFolder } from '../../core/host/host-files';
import { Card } from '../../ui/card/card';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';

/**
 * About: the service's version and where it keeps its files.
 *
 * The folders are text to read and copy, and where there is a desktop host it opens them in the
 * file manager.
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
            @for (folder of folders(); track folder.name) {
              <dt>{{ folder.label }}</dt>
              <dd>
                <span>{{ folder.path }}</span>
                @if (files.available) {
                  <button type="button" class="cx-link" [attr.aria-label]="'Open the folder: ' + folder.label" (click)="files.open(folder.name)">
                    Open
                  </button>
                }
              </dd>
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
      display: flex;
      gap: var(--cx-space-4);
      align-items: baseline;
      justify-content: space-between;
      margin: 0;
    }

    dd span {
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
  protected readonly files = inject(HostFiles);

  protected readonly folders = computed<readonly { name: HostFolder; label: string; path: string }[]>(() => {
    const paths = this.store.paths();
    const captures = this.store.settings()?.paths.captureDirectory;

    return [
      ...(paths
        ? ([
            { name: 'configuration', label: 'Configuration', path: paths.configurationDirectory },
            { name: 'data', label: 'Data', path: paths.dataDirectory },
            { name: 'logs', label: 'Logs', path: paths.logDirectory },
          ] as const)
        : []),
      ...(captures === undefined ? [] : [{ name: 'captures', label: 'Captures', path: captures } as const]),
    ];
  });
}
