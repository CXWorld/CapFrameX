import { Page } from '@playwright/test';

/**
 * The shell's own answers on top of `stub-service.ts`.
 *
 * Registered after `stubService`, so they win over it for their paths: Playwright asks the routes
 * in the opposite order of their registration. Kept apart from the shared stub, which every track
 * of the work reads, so the shell's needs do not become everybody's.
 */

/** A capability as `/api/capabilities` reports it. */
export interface StubCapability {
  id: string;
  state: 'available' | 'unavailable' | 'planned';
  reason?: string;
}

/** What a machine that can do everything answers. */
export const EVERYTHING: StubCapability[] = [
  { id: 'capture', state: 'available' },
  { id: 'telemetry', state: 'available' },
  { id: 'overlay', state: 'available' },
];

/** Answers `/api/capabilities` with these. */
export async function answerCapabilities(page: Page, capabilities: StubCapability[] = EVERYTHING): Promise<void> {
  await page.route('**/api/capabilities', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        platform: 'windows',
        osDescription: 'stub',
        processArchitecture: 'X64',
        capabilities: capabilities.map((capability) => ({ name: capability.id, scope: 'service', ...capability })),
      }),
    }),
  );
}

/**
 * Lets the host name the app mode to start in, as `window.__CX__.mode`.
 *
 * Call after `stubService`: its init script defines `__CX__`, this one runs after it and adds the
 * mode to what it defined.
 */
export async function nameStartMode(page: Page, mode: string): Promise<void> {
  await page.addInitScript((startMode) => {
    const globals = { ...window.__CX__, mode: startMode };

    Object.defineProperty(window, '__CX__', { configurable: true, get: () => globals, set: () => undefined });
  }, mode);
}

/** What the service's About endpoints answer here. */
export const ABOUT = {
  version: {
    applicationName: 'CapFrameX.Service.Api',
    version: '2.0.0.0',
    informationalVersion: '2.0.0-preview',
    targetFramework: '.NETCoreApp,Version=v11.0',
    processArchitecture: 'X64',
    platform: 'windows',
  },
  paths: {
    configurationDirectory: 'C:\\Users\\Player\\AppData\\Roaming\\CapFrameX\\Configuration',
    dataDirectory: 'C:\\Users\\Player\\AppData\\Local\\CapFrameX',
    logDirectory: 'C:\\Users\\Player\\AppData\\Local\\CapFrameX\\Logs',
    isPortable: false,
  },
};

/**
 * Answers what the settings pages read besides the settings: the defaults "Reset this page" goes
 * back to, the version and the folders.
 */
export async function answerSettingsPages(page: Page): Promise<void> {
  const json = (body: unknown) => ({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });

  await page.route('**/api/settings/defaults', (route) =>
    route.fulfill(
      json({
        analysis: {
          stutteringFactor: 2.5,
          stutteringThreshold: 25,
          movingAverageWindowSize: 100,
          intervalAverageWindowTime: 500,
          fpsValuesRoundingDigits: 1,
          outlierMethod: 'None',
          metrics: ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage'],
          lShapeMetric: 'Frametimes',
        },
        paths: { captureDirectory: 'C:\\Users\\Player\\Documents\\CapFrameX\\Captures' },
        appearance: { theme: 'system', adaptToDesktop: true },
        import: { offered: false },
        window: { mode: 'full' },
      }),
    ),
  );
  await page.route('**/api/app/version', (route) => route.fulfill(json(ABOUT.version)));
  await page.route('**/api/app/paths', (route) => route.fulfill(json(ABOUT.paths)));
}
