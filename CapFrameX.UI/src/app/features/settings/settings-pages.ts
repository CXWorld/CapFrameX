import { hasWords } from '../../core/search';

/** One page of the settings, as its category in the list. */
export interface SettingsPage {
  /** Its address under `/settings`. */
  readonly id: string;

  readonly label: string;
  readonly icon: string;

  /** The line under the page's title. */
  readonly description: string;

  /** The names of the settings on it, so the search finds the page by them. */
  readonly keywords: readonly string[];
}

/**
 * The categories, in the order of the mockup.
 *
 * Only categories with settings that exist are listed: General, Overlay and Hotkeys come with the
 * work that gives them something to set. There is no account, so no category for one. Until Hotkeys has more
 * than the capture's two, they are on the Capture page. Aggregation and Report are not in the
 * mockup's list; they stand after Analysis, named as their views are, because each view keeps
 * settings of its own. A new page is an entry here, a component and a route in
 * `settings.routes.ts`.
 */
export const SETTINGS_PAGES: readonly SettingsPage[] = [
  {
    id: 'appearance',
    label: 'Appearance',
    icon: 'palette',
    description: 'How CapFrameX looks and where it sits on this system. Changes apply at once.',
    keywords: [
      'Theme',
      'System',
      'Light',
      'Dark',
      'Adapt to the desktop',
      'App mode',
      'Full',
      'Capture',
      'Overlay',
      'Compact',
      'Start with the system',
      'Autostart',
      'Login',
    ],
  },
  {
    id: 'capture',
    label: 'Capture',
    icon: 'camera',
    description: 'Hotkeys, what a capture records, the run history and its outliers. The capture view shows most of them too.',
    keywords: [
      'Hotkey',
      'Hotkeys',
      'Start and stop',
      'Reset the run history',
      'Sound',
      'Volume',
      'Capture time',
      'Start delay',
      'Hide the overlay',
      'Log sensors',
      'Run history',
      'Runs',
      'Second metric',
      'Third metric',
      'Outlier',
      'Aggregate the runs',
      'Ignored programs',
      'Ignore list',
      'Suggest my changes',
    ],
  },
  {
    id: 'analysis',
    label: 'Analysis',
    icon: 'chart-line',
    description: 'The options every analysis is computed with. A change recomputes the open record.',
    keywords: [
      'Stuttering factor',
      'Low FPS threshold',
      'Moving average',
      'Time window',
      'Decimal places',
      'Rounding',
      'Outliers',
      'L-shape',
    ],
  },
  {
    id: 'aggregation',
    label: 'Aggregation',
    icon: 'stack-2',
    description: 'How saved captures are aggregated. The run history of the capture view has its own options, under Capture.',
    keywords: ['Second metric', 'Third metric', 'Outlier', 'Median', 'Runs'],
  },
  {
    id: 'report',
    label: 'Report',
    icon: 'file-description',
    description: 'What the report table shows. Columns are chosen and moved at the table itself.',
    keywords: ['Row of averages', 'Average row', 'Power from PMD', 'Columns', 'Default columns'],
  },
  {
    id: 'sensors',
    label: 'Sensors',
    icon: 'activity',
    description: 'How often the sensors are read, and what captures log.',
    keywords: ['Polling', 'Interval', 'Read the sensors every', 'Logged', 'Log', 'Defaults'],
  },
  {
    id: 'paths',
    label: 'Paths and storage',
    icon: 'folder',
    description: 'The folder whose capture files are in the list, bringing captures in, and getting them out as files.',
    keywords: ['Capture folder', 'Captures', 'Import', 'Export', 'Files', 'Database', 'Folder'],
  },
  {
    id: 'mcp',
    label: 'AI access',
    icon: 'plug',
    description: 'Lets an AI assistant on this PC use CapFrameX, over the Model Context Protocol (MCP).',
    keywords: ['MCP', 'Model Context Protocol', 'Assistant', 'Claude', 'ChatGPT', 'Access token', 'Server', 'Address'],
  },
  {
    id: 'updates',
    label: 'Updates',
    icon: 'download',
    description: 'Newer versions of CapFrameX, and what is new in them.',
    keywords: ['Update', 'Version', 'Check for updates', 'Automatic', 'Look by itself', 'Beta', 'Offer betas', 'Older version', 'Download', 'Install'],
  },
  {
    id: 'about',
    label: 'About',
    icon: 'info-circle',
    description: 'The service this window talks to, and where it keeps its files.',
    keywords: ['Version', 'Platform', 'Configuration folder', 'Data folder', 'Logs', 'Portable'],
  },
];

/** Whether a page has something the search asks for. */
export function pageMatches(page: SettingsPage, query: string): boolean {
  return hasWords([page.label, ...page.keywords].join(' '), query);
}

/** The page of that id, if there is one. */
export function findSettingsPage(id: string | null | undefined): SettingsPage | undefined {
  return SETTINGS_PAGES.find((page) => page.id === id);
}

/**
 * The layout every page shares: its title, then its cards in as many columns as fit - two in the
 * full window, one in a compact one.
 */
export const SETTINGS_PAGE_STYLES = `
  :host {
    display: flex;
    flex-direction: column;
    gap: var(--cx-space-5);
    min-width: 0;
  }

  .cards {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(340px, 100%), 1fr));
    align-items: start;
    gap: var(--cx-space-5);
    max-width: 1040px;
  }
`;
