import { Page } from '@playwright/test';

/** What a test tells the desktop host to answer. */
export interface HostAnswers {
  /** The folder the user chooses in the dialog, by its purpose; none where nothing is chosen. */
  readonly chosen?: Readonly<Record<string, string>>;

  /** What comes of a file the page saves: `saved:` and its name, `cancelled` or `failed`. */
  readonly saved?: string;

  /** What comes of showing a folder or a file. */
  readonly shown?: 'shown' | 'missing' | 'failed';
}

/** The desktop host, as far as the page sees it: writes down what is asked of it. */
export async function stubHost(page: Page, answers: HostAnswers = {}): Promise<() => Promise<string[]>> {
  await page.addInitScript((given) => {
    const calls: string[] = [];
    const say = (call: string, ...of: unknown[]) => void calls.push([call, ...of.map((one) => JSON.stringify(one))].join(' '));
    const shown = given.shown ?? 'shown';

    Object.assign(window, {
      hostCalls: calls,
      cxHost: {
        window: {
          minimize: () => say('minimize'),
          toggleMaximize: () => say('toggleMaximize'),
          close: () => say('close'),
          setLayout: (layout: { mode: string; remember?: boolean }) => say('setLayout', layout.mode, layout.remember ?? null),
        },
        files: {
          chooseFolder: async (purpose: string) => (say('chooseFolder', purpose), given.chosen?.[purpose] ?? null),
          openFolder: async (folder: string) => (say('openFolder', folder), shown),
          revealRecord: async (id: string) => (say('revealRecord', id), shown),
          // As long as the user takes for the dialog.
          saved: (name: string) => (say('saved', name.split('_')[0]), new Promise((done) => setTimeout(() => done(given.saved ?? 'cancelled'), 1500))),
        },
        service: { retry: () => say('retry') },
      },
    });
  }, answers);

  return () => page.evaluate(() => (window as unknown as { hostCalls: string[] }).hostCalls);
}
