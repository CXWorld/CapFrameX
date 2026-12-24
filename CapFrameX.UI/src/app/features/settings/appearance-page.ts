import { ChangeDetectionStrategy, Component, inject } from '@angular/core';

import { DesktopKind } from '../../core/host/desktop';
import { HostWindow } from '../../core/host/host-window';
import { Skin } from '../../core/host/skin';
import { AppMode } from '../../core/shell/app-mode';
import { APP_MODES } from '../../core/shell/app-modes';
import { AppModeName } from '../../data-access/window-settings';
import { Card } from '../../ui/card/card';
import { Segmented, SegmentedOption } from '../../ui/segmented/segmented';
import { SettingRow } from '../../ui/setting-row/setting-row';
import { Switch } from '../../ui/switch/switch';
import { SETTINGS_PAGE_STYLES } from './settings-pages';
import { SettingsPageHeader } from './settings-page-header';
import { SettingsStore } from './settings-store';
import { ThemePicker } from './theme-picker';

/** What adapting to each desktop means, in the words of that desktop. */
const ADAPTING: Record<DesktopKind, string> = {
  windows: 'Controls and font follow Windows 11.',
  gnome: 'Header bars, Adwaita surfaces and controls, the font of the desktop.',
  kde: 'Breeze surfaces and controls, the font of the desktop, a toolbar under the title bar KWin draws.',
  unknown: 'CapFrameX has no look of its own for this desktop yet, so it wears the uniform one either way.',
};

/**
 * Appearance: the theme, whether the interface adapts to the desktop, the app mode, the window, and what the
 * system does for CapFrameX - so far, whether it starts it.
 *
 * The accent colour and the interface scale of the mockup are not here: neither is a setting yet,
 * and an accent the Windows and uniform looks cannot take - their tints are fixed values - would
 * be a control that works in two looks of four.
 */
@Component({
  selector: 'cx-appearance-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Card, Segmented, SettingRow, SettingsPageHeader, Switch, ThemePicker],
  host: { class: 'cx-settings-page' },
  template: `
    <cx-settings-page-header pageId="appearance" [canReset]="store.defaults() !== null" (resetPage)="reset()" />

    @if (store.settings(); as settings) {
      <div class="cards">
        <cx-card heading="Theme">
          <cx-theme-picker [selected]="settings.appearance.theme" (selectedChange)="saveTheme($event)" />
        </cx-card>

        <cx-card heading="Interface">
          <cx-setting-row
            name="Adapt to the desktop"
            [hint]="adapting + ' Off: the CapFrameX look, the same on every platform.'"
          >
            <cx-switch
              label="Adapt to the desktop"
              [checked]="settings.appearance.adaptToDesktop"
              (checkedChange)="saveAdapt($event)"
            />
          </cx-setting-row>

          <cx-setting-row name="App mode" hint="Capture and Overlay are compact windows over the same application.">
            <cx-segmented [options]="modes" [selected]="mode.current()" label="App mode" (selectedChange)="chooseMode($event)" />
          </cx-setting-row>
        </cx-card>

        @if (window.present) {
          <cx-card heading="Window">
            <cx-setting-row name="Remember size and position" hint="Per display, also in the compact modes.">
              <cx-switch
                label="Remember size and position"
                [checked]="settings.window?.rememberPlacement ?? true"
                (checkedChange)="saveRemember($event)"
              />
            </cx-setting-row>
          </cx-card>
        }

        @if (store.autostart(); as autostart) {
          <cx-card heading="System integration">
            <cx-setting-row name="Start with the system" [hint]="autostart.available ? starting : (autostart.reason ?? starting)">
              <cx-switch
                label="Start with the system"
                [checked]="autostart.enabled"
                [disabled]="!autostart.available && !autostart.enabled"
                (checkedChange)="store.setAutostart($event)"
              />
            </cx-setting-row>
          </cx-card>
        }
      </div>
    }
  `,
  styles: SETTINGS_PAGE_STYLES,
})
export class AppearancePage {
  protected readonly store = inject(SettingsStore);
  protected readonly mode = inject(AppMode);
  protected readonly modes: readonly SegmentedOption[] = APP_MODES.map((mode) => ({ id: mode.id, label: mode.label }));

  /** The window this page is in, where it has one of its own. */
  protected readonly window = inject(HostWindow);

  /** What starting with the system does, where it can be chosen. */
  protected readonly starting =
    'The CapFrameX service starts with your login, in the background and without a window. Hotkeys, capture and overlay work at once.';

  /** What adapting means on the desktop this window runs on. */
  protected readonly adapting = ADAPTING[inject(Skin).desktop.desktop];

  protected saveTheme(theme: string): void {
    void this.store.save({ appearance: { theme } });
  }

  protected saveAdapt(adaptToDesktop: boolean): void {
    void this.store.save({ appearance: { adaptToDesktop } });
  }

  protected saveRemember(rememberPlacement: boolean): void {
    void this.store.save({ window: { rememberPlacement } });
  }

  protected chooseMode(mode: string): void {
    void this.mode.choose(mode as AppModeName);
  }

  /**
   * The theme, adapting and the mode as a fresh installation has them. Not the start with the system: that is
   * something the system was told, and nobody expects it to end with a look.
   */
  protected async reset(): Promise<void> {
    const defaults = this.store.defaults();

    if (!defaults) {
      return;
    }

    const { theme, adaptToDesktop } = defaults.appearance;

    const rememberPlacement = defaults.window?.rememberPlacement;

    await this.store.save({
      appearance: { theme, adaptToDesktop },
      ...(rememberPlacement === undefined ? {} : { window: { rememberPlacement } }),
    });

    // Through the mode rather than the patch, so a mode the host named at start gives way too.
    const mode = defaults.window?.mode as AppModeName | undefined;

    if (mode && mode !== this.mode.current()) {
      await this.mode.choose(mode);
    }
  }
}
