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
 * Only categories with settings that exist are listed: General, Capture, Overlay, Sensors,
 * Hotkeys, Account and cloud and Updates come with the work that gives them something to set. A
 * new page is an entry here, a component and a route in `settings.routes.ts`.
 */
export const SETTINGS_PAGES: readonly SettingsPage[] = [
  {
    id: 'appearance',
    label: 'Appearance',
    icon: 'palette',
    description: 'How CapFrameX looks and how its window is laid out. Changes apply at once.',
    keywords: ['Theme', 'System', 'Light', 'Dark', 'Adapt to the desktop', 'App mode', 'Full', 'Capture', 'Overlay', 'Compact'],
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
    id: 'paths',
    label: 'Paths and storage',
    icon: 'folder',
    description: 'Where the service watches for captures, and bringing in captures from elsewhere.',
    keywords: ['Capture folder', 'Captures', 'Import', 'Folder'],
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
  const wanted = query.trim().toLowerCase();

  return !wanted || [page.label, ...page.keywords].some((text) => text.toLowerCase().includes(wanted));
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
