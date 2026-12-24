/**
 * The window section of the settings: the app mode, and whether the window comes back where it was
 * (UI plan 4a).
 *
 * Its own file, beside `contracts.ts`, so the section is added to the shared settings types with
 * one line each.
 */

/** The app modes, as the service names them. */
export type AppModeName = 'full' | 'capture' | 'overlay';

export interface WindowSettingsDto {
  /** The app mode the window was last switched to. */
  mode: AppModeName | string;

  /** Whether the window opens where the user left it. Not there in a service from before the setting. */
  rememberPlacement?: boolean;
}

export interface WindowSettingsPatch {
  mode?: AppModeName;
  rememberPlacement?: boolean;
}
