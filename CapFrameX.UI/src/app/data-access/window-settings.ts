/**
 * The window section of the settings: the app mode (UI plan 4a).
 *
 * Its own file, beside `contracts.ts`, so the section is added to the shared settings types with
 * one line each.
 */

/** The app modes, as the service names them. */
export type AppModeName = 'full' | 'capture' | 'overlay';

export interface WindowSettingsDto {
  /** The app mode the window was last switched to. */
  mode: AppModeName | string;
}

export interface WindowSettingsPatch {
  mode?: AppModeName;
}
