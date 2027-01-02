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
  { id: 'pmd', state: 'available' },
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

/** What `/api/app/autostart` answers. */
export interface StubAutostart {
  enabled: boolean;
  available: boolean;
  reason: string | null;
}

/**
 * Answers `/api/app/autostart`, and keeps what is asked for unless `refusal` says why not.
 *
 * Registered after `answerSettingsPages`, which answers with a service that can.
 */
export async function answerAutostart(page: Page, state: StubAutostart, refusal?: string): Promise<unknown[]> {
  const asked: unknown[] = [];

  await page.route('**/api/app/autostart', (route) => {
    if (route.request().method() === 'PUT') {
      const body = route.request().postDataJSON() as { enabled: boolean };

      asked.push(body);

      if (refusal) {
        return route.fulfill({
          status: 409,
          contentType: 'application/problem+json',
          body: JSON.stringify({ title: 'The start with the system was not changed.', detail: refusal }),
        });
      }

      state = { ...state, enabled: body.enabled };
    }

    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(state) });
  });

  return asked;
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

/** The capture section as a fresh installation has it. */
export const CAPTURE_DEFAULTS = {
  hotkey: 'F11',
  resetHistoryHotkey: 'Alt+R',
  captureTimeSeconds: 20,
  startDelaySeconds: 0,
  hotkeySound: 'voice',
  hotkeySoundVolume: 25,
  hideOverlayWhileCapturing: false,
  logSensors: true,
  useRunHistory: true,
  historyRuns: 3,
  secondMetric: 'p1',
  thirdMetric: 'p0dot2',
  aggregate: false,
  saveAggregationOnly: false,
  outlierHandling: 'replace',
  outlierPercentage: 3,
  relatedMetric: 'second',
  updateIgnoreList: true,
  suggestIgnored: false,
};

/** The sections of the settings that the views keep, as a fresh installation has them. */
export const SECTION_DEFAULTS = {
  capture: CAPTURE_DEFAULTS,
  sensors: { pollingIntervalMs: 250, logged: {} as Record<string, boolean> },
  power: { meter: null as string | null, port: null as string | null, sampleMs: null as number | null, logWithCaptures: true, automatic: false },
  report: { columns: ['date', 'time', 'comment', 'average', 'p1'], showAverageRow: false, usePmdValues: false },
  aggregation: { secondMetric: 'p1', thirdMetric: 'p0dot2', relatedMetric: 'second', outlierPercentage: 3 },
  updates: { automatic: true, betas: false },
  mcp: { enabled: false, accessToken: null as string | null },
};

/** The metrics the pickers of the settings choose from. */
const METRICS = [
  ['average', 'Average', 'frametimes'],
  ['p5', 'P5', 'frametimes'],
  ['p1', 'P1', 'frametimes'],
  ['p0dot2', 'P0.2', 'frametimes'],
  ['onePercentLowAverage', '1% low', 'frametimes'],
  ['gpuActiveAverage', 'GPU active average', 'gpuActive'],
].map(([key, name, source]) => ({ key, name, label: name, description: name, source }));

/** The columns a report has, for the names the Report page lists. */
const REPORT_COLUMNS = [
  ['game', 'Game'],
  ['date', 'Date'],
  ['time', 'Time'],
  ['comment', 'Comment'],
  ['average', 'Average'],
  ['p1', 'P1'],
  ['max', 'Max'],
  ['cpuPower', 'CPU power'],
].map(([key, name]) => ({ key, name, label: name, group: 'capture', kind: 'text', unit: null, digits: null, description: `${name} of the capture` }));

/** Five sensors of two devices, three of them logged. */
function sensorCatalog(pollingIntervalMs: number, changed: Record<string, boolean>) {
  const sensor = (id: string, name: string, loggedByDefault: boolean) => ({
    id,
    name,
    type: 'temperature',
    unit: '°C',
    metricKey: null,
    logged: changed[id] ?? loggedByDefault,
    loggedByDefault,
  });

  return {
    telemetry: { state: 'available' },
    lowLevel: { state: 'available' },
    source: 'stub',
    pollingIntervalMs,
    devices: [
      { id: 'cpu-0', name: 'Core Ultra 9 285K', kind: 'cpu', sensors: [sensor('cpu-0/package', 'CPU Package', true), sensor('cpu-0/core-1', 'Core #1', false)] },
      {
        id: 'gpu-0',
        name: 'GeForce RTX 5090',
        kind: 'gpu',
        sensors: [sensor('gpu-0/core', 'GPU Core', true), sensor('gpu-0/hot-spot', 'GPU Hot Spot', true), sensor('gpu-0/fan', 'GPU Fan', false)],
      },
    ],
  };
}

/** What `answerSettingsSections` keeps and records. */
export interface SettingsSections {
  /** The sections as they are now. */
  readonly sections: typeof SECTION_DEFAULTS;

  /** Every patch that was sent, in order. */
  readonly patches: Record<string, unknown>[];
}

/**
 * Answers the settings with the sections the views keep - capture, sensors, report, aggregation -
 * and what their pages read besides: the metric list, the sensor catalogue, the report's columns.
 *
 * Call after `stubService` and `answerSettingsPages`. A patch is merged into its section and
 * recorded; `refuse` answers every patch with a refusal instead.
 */
export async function answerSettingsSections(
  page: Page,
  options: { sections?: Partial<typeof SECTION_DEFAULTS>; refuse?: string; theme?: 'dark' | 'light' } = {},
): Promise<SettingsSections> {
  const json = (body: unknown, status = 200) => ({ status, contentType: 'application/json', body: JSON.stringify(body) });
  const fixture: SettingsSections = {
    sections: structuredClone({ ...SECTION_DEFAULTS, ...options.sections }),
    patches: [],
  };
  const base = {
    analysis: {
      stutteringFactor: 2.5,
      stutteringThreshold: 25,
      movingAverageWindowSize: 500,
      intervalAverageWindowTime: 500,
      fpsValuesRoundingDigits: 1,
      outlierMethod: 'None',
      metrics: ['average', 'p95', 'onePercentLowAverage', 'zerodotOnePercentLowAverage'],
      lShapeMetric: 'Frametimes',
    },
    paths: { captureDirectory: 'C:\\Users\\Player\\Documents\\CapFrameX\\Captures' },
    // The theme is a setting: the page wears what this answer says, whatever the stub before it said.
    appearance: { theme: options.theme ?? 'dark', adaptToDesktop: true },
    import: { offered: true },
    window: { mode: 'full' },
  };

  await page.route('**/api/settings', (route) => {
    const request = route.request();

    if (request.method() === 'PATCH') {
      const patch = request.postDataJSON() as Record<string, Record<string, unknown>>;

      fixture.patches.push(patch);

      if (options.refuse) {
        return route.fulfill({
          status: 400,
          contentType: 'application/problem+json',
          body: JSON.stringify({ title: 'The settings were not changed.', detail: options.refuse }),
        });
      }

      const sections = fixture.sections as unknown as Record<string, Record<string, unknown>>;

      for (const [name, changes] of Object.entries(patch)) {
        const { resetLogged, resetColumns, renewToken, ...fields } = changes;

        // The service makes the token, at the first time it is switched on.
        if (name === 'mcp' && (renewToken || (fields['enabled'] && !sections[name]['accessToken']))) {
          sections[name]['accessToken'] = (renewToken ? 'b' : 'a').repeat(64);
        }

        if (resetLogged) {
          sections[name]['logged'] = {};
        }

        if (resetColumns) {
          sections[name]['columns'] = [...SECTION_DEFAULTS.report.columns];
        }

        Object.assign(sections[name] ?? (base as unknown as Record<string, Record<string, unknown>>)[name] ?? {}, fields);
      }
    }

    return route.fulfill(json({ ...base, ...fixture.sections }));
  });

  await page.route('**/api/settings/defaults', (route) =>
    route.fulfill(json({ ...base, appearance: { theme: 'system', adaptToDesktop: true }, ...SECTION_DEFAULTS })),
  );
  await page.route('**/api/analysis/metrics', (route) => route.fulfill(json(METRICS)));
  await page.route('**/api/sensors', (route) =>
    route.fulfill(json(sensorCatalog(fixture.sections.sensors.pollingIntervalMs, fixture.sections.sensors.logged))),
  );
  await page.route('**/api/report', (route) => route.fulfill(json({ columns: REPORT_COLUMNS, rows: [], average: null })));

  return fixture;
}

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
  await answerAutostart(page, { enabled: false, available: true, reason: null });
}
