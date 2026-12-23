import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { defineConfig, devices } from '@playwright/test';

/**
 * End-to-end configuration.
 *
 * These tests drive the built application against a **running CapFrameX service**, not a mock: the
 * chart gate is a statement about real captures, and a fixture would measure the fixture. The dev
 * host is started here because it is cheap and stateless; the service is not, because it needs
 * administrator rights and owns the database.
 *
 * Port 4200 is not a preference: it is the origin the service's guard accepts.
 *
 * `looks.spec.ts` is the exception to "not a mock": it is about the shell and the stylesheets, and
 * answers the API from `stub-service.ts` so it runs where no service does.
 *
 * Set `CX_E2E_CHANNEL` (for example to `msedge` or `chrome`) to drive a browser that is installed
 * instead of the build Playwright downloads. Edge signs in with the Windows account of whoever runs
 * the tests, in every profile it makes, and is kept from it here.
 *
 * Set `CX_E2E_PORT` to serve the build somewhere else than on 4200, for the tests that answer the
 * API themselves. A second checkout tested at the same time would otherwise find the first one's
 * dev host on 4200 and test that build; with a port of its own nothing is reused.
 *
 * The `kit` project checks the kit page (`/dev/kit`, `kit.spec.ts`), which only a development
 * build has: its server builds one into `dist/capframex-ui-kit` and serves it on the next port,
 * while every other test runs in `chromium` against the production build. Set `CX_E2E_KIT=0` to
 * leave it out of a run and save the build.
 */
const ownPort = Number(process.env['CX_E2E_PORT']) || 0;
const port = ownPort || 4200;
const kitPort = port + 1;
const withKit = process.env['CX_E2E_KIT'] !== '0';
const channel = process.env['CX_E2E_CHANNEL'] || undefined;

/**
 * Keeps Edge from signing in by itself. Neither `--guest` nor `--allow-browser-signin=false` does
 * (Edge 159). Of two `--disable-features` only the last one counts, so this one repeats Playwright's
 * own, which has no way to be asked for.
 */
function withoutAccount(): string[] {
  const source = readFileSync(join(__dirname, 'node_modules/playwright-core/lib/server/electron/loader.js'), 'utf8');
  const list = /disabledFeatures = \[([^\]]*)\]/.exec(source)?.[1].match(/^\s*"\w+"/gm);

  if (!list?.length) {
    throw new Error('playwright.config.ts does not find the features Playwright switches off. Without them, Edge is not started.');
  }

  return ['--disable-features=' + [...list.map((name) => name.trim().slice(1, -1)), 'msImplicitSignin'].join(',')];
}

const browser = {
  ...devices['Desktop Chrome'],
  viewport: { width: 1440, height: 900 },
  channel,
  launchOptions: channel?.startsWith('msedge') ? { args: withoutAccount() } : {},
};

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: `http://localhost:${port}`,
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'chromium', testIgnore: /kit\.spec\.ts$/, use: browser },
    ...(withKit
      ? [{ name: 'kit', testMatch: /kit\.spec\.ts$/, use: { ...browser, baseURL: `http://localhost:${kitPort}` } }]
      : []),
  ],
  webServer: [
    {
      command: 'node tools/dev-host.mjs',
      url: `http://localhost:${port}`,
      reuseExistingServer: ownPort === 0,
      timeout: 30_000,
    },
    ...(withKit
      ? [
          {
            command: 'npx ng build --configuration development --output-path dist/capframex-ui-kit && node tools/dev-host.mjs',
            env: { CX_E2E_PORT: String(kitPort), CX_DIST: 'dist/capframex-ui-kit/browser' },
            url: `http://localhost:${kitPort}`,
            reuseExistingServer: ownPort === 0,
            timeout: 180_000,
          },
        ]
      : []),
  ],
});
