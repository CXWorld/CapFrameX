import { Page, chromium, test as base } from '@playwright/test';

/**
 * The page a gate measures.
 *
 * A browser of Playwright's, as in every other test. Or, with `CX_E2E_CDP=<port>`, the one page of a program that is running already and
 * has that debugging port: the desktop host in its build for measuring, or an Edge beside it (UI plan 6.2b, Q6). For the host `CX_E2E_CDP_BASE`
 * says where the application is there: `app://capframex/`.
 *
 * The gates are about what the user sees move, so the shell has to pass the same ones, and not copies of them.
 */
const port = process.env['CX_E2E_CDP'];

async function attached(address: string): Promise<Page> {
  const browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
  const page = browser.contexts()[0].pages()[0];
  const goto = page.goto.bind(page);

  // Its context was not made by the test, so it has no base address.
  page.goto = (url, options) => goto(new URL(url, address).href, options);

  return page;
}

export const test = port
  ? base.extend<{ page: Page }>({
      // The program goes on after the test: whoever started it ends it.
      page: async ({ baseURL }, use) => use(await attached(process.env['CX_E2E_CDP_BASE'] ?? baseURL!)),
    })
  : base;

export { expect } from '@playwright/test';
