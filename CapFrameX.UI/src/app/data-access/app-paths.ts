/**
 * Where the service keeps what it writes (`GET /api/app/paths`), for the settings' About page.
 *
 * Opaque strings to show, never to parse or join (UI plan 6.3).
 */
export interface AppPathsDto {
  configurationDirectory: string;
  dataDirectory: string;
  logDirectory: string;
  isPortable: boolean;
}
