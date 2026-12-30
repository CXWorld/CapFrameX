/** One entry in the navigation rail. */
export interface RailItem {
  /** The route it activates. */
  readonly path: string;

  /** What it is called, for the tooltip, the window title and the menus. */
  readonly label: string;

  /** What the rail prints under the icon, and so its accessible name, where the name is too long. */
  readonly short?: string;

  /** The icon in the sprite. */
  readonly icon: string;

  /** Whether it sits at the bottom, away from the views. */
  readonly trailing?: boolean;

  /**
   * The capability (`/api/capabilities`) the view cannot work without, where there is one.
   *
   * Only a view that is useless without a part of the service names one: Capture needs a frame
   * source, Sensor the telemetry, PMD a service that can speak to such a device. The views that
   * read records - Analysis, Comparison, Aggregation, Report - need nothing but the service itself,
   * which every platform has. Overlay names none either: the designs, their previews and the
   * options are there on a machine that cannot show an overlay, and the view says why it cannot. An
   * entry whose capability is not available stays in the rail, cannot be opened and says the
   * service's reason (UI plan 6.3).
   */
  readonly capability?: string;
}

/**
 * The rail, in the order the mockup shows it. PMD is not on the mockup's rail: it was a tab of Sensor there, and 1.x' users look for it here.
 *
 * This list is the navigation: the router's routes are declared in the same order, and
 * `Ctrl+1..9` counts down the entries the app mode shows. Adding a view means adding it here and
 * in `app.routes.ts`, and nowhere else.
 */
export const RAIL_ITEMS: readonly RailItem[] = [
  { path: '/capture', label: 'Capture', icon: 'camera', capability: 'capture' },
  { path: '/analysis', label: 'Analysis', icon: 'chart-line' },
  { path: '/overlay', label: 'Overlay', icon: 'eye' },
  { path: '/comparison', label: 'Comparison', short: 'Compare', icon: 'arrows-left-right' },
  { path: '/aggregation', label: 'Aggregation', short: 'Aggregate', icon: 'stack-2' },
  { path: '/sensor', label: 'Sensor', short: 'Sensors', icon: 'activity', capability: 'telemetry' },
  { path: '/pmd', label: 'Power (PMD)', short: 'PMD', icon: 'bolt', capability: 'pmd' },
  { path: '/report', label: 'Report', icon: 'file-description' },
  { path: '/settings', label: 'Settings', icon: 'settings', trailing: true },
];
