import { readFileSync } from 'node:fs';

import { Page, Request, TestInfo, expect, test } from '@playwright/test';

import { stubService } from './stub-service';

/**
 * The sensor view against a stubbed service.
 *
 * Its endpoints are answered here, after `stubService`, so the shared stub stays as it is. The
 * event stream carries `sensors.snapshot` the way the service writes it - with an `event:` line,
 * which an `EventSource` hands only to listeners of that name.
 */

const P_LOADS = [92, 74, 61, 55, 48, 33, 27, 21];
const E_LOADS = [38, 31, 24, 22, 19, 17, 12, 11, 9, 9, 8, 6, 5, 4, 4, 3];

interface Sensor {
  id: string;
  name: string;
  type: string;
  unit: string;
  metricKey: string | null;
  logged: boolean;
  loggedByDefault: boolean;
  coreType?: string | null;
  core?: number | null;
  thread?: number | null;
  /** What the stub reads for it. */
  value: number;
}

function sensor(id: string, name: string, type: string, unit: string, value: number, extra: Partial<Sensor> = {}): Sensor {
  return { id, name, type, unit, metricKey: null, logged: false, loggedByDefault: false, value, ...extra };
}

function catalog() {
  const cpu = [
    sensor('/cpu/0/load/0', 'CPU Total', 'load', '%', 31, { metricKey: 'cpu.load', logged: true, loggedByDefault: true }),
    sensor('/cpu/0/temperature/0', 'CPU Package', 'temperature', '°C', 62, { metricKey: 'cpu.temp', logged: true, loggedByDefault: true }),
    sensor('/cpu/0/power/0', 'CPU Package', 'power', 'W', 118.4, { metricKey: 'cpu.power', logged: true, loggedByDefault: true }),
    ...P_LOADS.map((load, index) =>
      sensor(`/cpu/0/load/${index + 2}`, `Core #${index + 1} P`, 'load', '%', load, { coreType: 'P', core: index + 1 }),
    ),
    ...E_LOADS.map((load, index) =>
      sensor(`/cpu/0/load/${index + 10}`, `Core #${index + 9} E`, 'load', '%', load, { coreType: 'E', core: index + 9 }),
    ),
  ];

  const gpu = [
    sensor('/gpu/0/temperature/0', 'GPU Core', 'temperature', '°C', 71, { metricKey: 'gpu.temp', logged: true, loggedByDefault: true }),
    sensor('/gpu/0/temperature/2', 'GPU Hot Spot', 'temperature', '°C', 84, { metricKey: 'gpu.temp.hotspot', logged: true }),
    sensor('/gpu/0/temperature/3', 'GPU Memory Junction', 'temperature', '°C', 78, { logged: true }),
    sensor('/gpu/0/power/0', 'GPU Power', 'power', 'W', 412.3, { metricKey: 'gpu.power', logged: true, loggedByDefault: true }),
    sensor('/gpu/0/load/0', 'GPU Core', 'load', '%', 98, { metricKey: 'gpu.load', logged: true, loggedByDefault: true }),
    sensor('/gpu/0/fan/0', 'GPU Fan', 'fan', 'RPM', 1640),
    sensor('/gpu/0/smalldata/1', 'GPU Memory Used', 'data', 'GB', 14.2, { metricKey: 'gpu.vram.used', logged: true, loggedByDefault: true }),
  ];

  const memory = [
    sensor('/ram/data/0', 'Memory Used', 'data', 'GB', 21.4, { metricKey: 'ram.used', logged: true, loggedByDefault: true }),
    sensor('/ram/load/0', 'Memory', 'load', '%', 67),
  ];

  const drives = [sensor('/nvme/0/temperature/0', 'Temperature', 'temperature', '°C', 44)];

  return {
    telemetry: { state: 'available' },
    lowLevel: { state: 'available' },
    source: 'PawnIO 2.2 · modules 0.2.12',
    pollingIntervalMs: 250,
    devices: [
      { id: '/cpu/0', name: 'Core Ultra 9 285K', kind: 'cpu', sensors: cpu },
      { id: '/gpu/0', name: 'GeForce RTX 5090', kind: 'gpu', sensors: gpu },
      { id: '/ram', name: '32 GB DDR5-6400', kind: 'memory', sensors: memory },
      { id: '/nvme/0', name: 'Samsung SSD 990 PRO', kind: 'storage', sensors: drives },
    ],
  };
}

/** A gentle wobble, the same on every run, so the pictures can be compared. */
function wobble(seed: number, index: number): number {
  return Math.sin(index * 0.21 + seed) * 0.6 + Math.sin(index * 0.047 + seed * 2) * 1.1;
}

/** What the service would answer and send for the sensor view, and what the view asked for. */
interface SensorService {
  readonly leases: Request[];
  readonly renewals: Request[];
  readonly releases: Request[];
  readonly patches: unknown[];
}

async function stubSensors(page: Page, options: { telemetry?: { state: string; reason?: string } } = {}): Promise<SensorService> {
  const state = catalog();
  const service: SensorService = { leases: [], renewals: [], releases: [], patches: [] };

  if (options.telemetry) {
    state.telemetry = options.telemetry as typeof state.telemetry;
    state.devices = [];
  }

  const all = () => state.devices.flatMap((device) => device.sensors);
  const json = (body: unknown, status = 200) => ({ status, contentType: 'application/json', body: JSON.stringify(body) });

  await page.route('**/api/capabilities', (route) =>
    route.fulfill(
      json({
        platform: 'windows',
        osDescription: 'stub',
        processArchitecture: 'X64',
        capabilities: [
          { id: 'telemetry', name: 'Sensor telemetry', state: state.telemetry.state, scope: 'telemetry', reason: options.telemetry?.reason ?? null },
          { id: 'pmd', name: 'Power measurement devices', state: 'planned', scope: 'telemetry', reason: 'No device connected' },
          { id: 'telemetry.hwinfo', name: 'HWiNFO sensors', state: 'planned', scope: 'telemetry', reason: 'Shared memory is off' },
        ],
      }),
    ),
  );

  await page.route('**/api/sensors**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;

    if (path === '/api/sensors' && request.method() === 'GET') {
      return route.fulfill(json(state));
    }

    if (path === '/api/sensors' && request.method() === 'PATCH') {
      const patch = request.postDataJSON() as { logged?: Record<string, boolean>; pollingIntervalMs?: number };

      service.patches.push(patch);

      for (const item of all()) {
        if (patch.logged && item.id in patch.logged) {
          item.logged = patch.logged[item.id];
        }
      }

      state.pollingIntervalMs = patch.pollingIntervalMs ?? state.pollingIntervalMs;

      return route.fulfill(json(state));
    }

    if (path === '/api/sensors/leases' && request.method() === 'POST') {
      service.leases.push(request);

      return state.telemetry.state === 'available'
        ? route.fulfill(json({ id: 'lease-1', expiresInMs: 30000, windowSeconds: 120, sensorCount: all().length }))
        : route.fulfill(json({ title: 'Sensors cannot be read.', detail: options.telemetry?.reason, status: 409 }, 409));
    }

    if (path.startsWith('/api/sensors/leases/') && request.method() === 'PUT') {
      service.renewals.push(request);
      const window = (request.postDataJSON() as { windowSeconds?: number } | null)?.windowSeconds ?? 120;

      return route.fulfill(json({ id: 'lease-1', expiresInMs: 30000, windowSeconds: window, sensorCount: all().length }));
    }

    if (path.startsWith('/api/sensors/leases/') && request.method() === 'DELETE') {
      service.releases.push(request);

      return route.fulfill({ status: 204 });
    }

    if (path === '/api/sensors/history') {
      const url = new URL(request.url());
      const seconds = Number(url.searchParams.get('seconds') ?? 120);
      const ids = url.searchParams.getAll('ids');
      const end = Date.now() - 1000;
      const points = seconds * 2;
      const times = Array.from({ length: points }, (_, index) => end - (points - 1 - index) * 500);

      return route.fulfill(
        json({
          times,
          series: ids.map((id, seed) => {
            const base = all().find((item) => item.id === id)?.value ?? 0;

            return { id, values: times.map((_, index) => Math.round((base + wobble(seed, index) * (base > 200 ? 12 : 1.5)) * 10) / 10) };
          }),
        }),
      );
    }

    return route.fulfill(json({}, 404));
  });

  // What a recorded capture's sensors read; the second record's GPU ran hotter.
  await page.route('**/api/records/*/sensors', (route) => {
    const id = new URL(route.request().url()).pathname.split('/')[3];
    const hot = id === 'record-2' ? 6 : 0;
    const stat = (id: string, name: string, type: string, unit: string, minimum: number, average: number, maximum: number) => ({
      id,
      name,
      type,
      unit,
      minimum,
      average,
      maximum,
      samples: 240,
    });

    return route.fulfill(
      json({
        recordId: id,
        runCount: 1,
        devices: [
          {
            id: '/intelcpu/0',
            name: 'Core Ultra 9 285K',
            kind: 'cpu',
            sensors: [
              stat('/intelcpu/0/load/0', 'CPU Total', 'load', '%', 18, 31, 64),
              stat('/intelcpu/0/power/0', 'CPU Package', 'power', 'W', 88.1, 118.4, 141.9),
              stat('/intelcpu/0/temperature/0', 'CPU Package', 'temperature', '°C', 55, 62, 71),
            ],
          },
          {
            id: '/gpu-nvidia/0',
            name: 'GeForce RTX 5090',
            kind: 'gpu',
            sensors: [
              stat('/gpu-nvidia/0/temperature/0', 'GPU Core', 'temperature', '°C', 64 + hot, 71 + hot, 74 + hot),
              stat('/gpu-nvidia/0/power/0', 'GPU Power', 'power', 'W', 366.2, 408.7, 447.1),
              stat('/gpu-nvidia/0/load/0', 'GPU Core', 'load', '%', 91, 98, 100),
            ],
          },
        ],
      }),
    );
  });

  await page.route('**/api/events**', (route) => {
    const sensors = all();
    const payload = {
      timestamp: new Date().toISOString(),
      intervalMs: state.pollingIntervalMs,
      values: sensors.map((item) => ({ id: item.id, value: item.value })),
      windows: [30, 120, 600].map((seconds) => ({
        seconds,
        statistics: sensors.map((item) => ({
          id: item.id,
          minimum: item.value * 0.95,
          average: item.value * 0.99,
          maximum: item.value * 1.04,
        })),
      })),
    };
    const envelope = { type: 'sensors.snapshot', version: 1, sequence: 1, timestamp: payload.timestamp, payload };

    // As the service writes it: retry, then a named event.
    return route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body: `retry: 5000\n\nid: 1\nevent: sensors.snapshot\ndata: ${JSON.stringify(envelope)}\n\n`,
    });
  });

  return service;
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('sensors', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('the view reads the sensors while it is open and lets go when it closes', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    const service = await stubSensors(page);

    await page.goto('/analysis');
    await expect(page.getByRole('option').first()).toBeVisible();

    // Nothing asks for sensors before the view opens.
    expect(service.leases).toHaveLength(0);

    await page.getByRole('link', { name: 'Sensor' }).click();
    await expect.poll(() => service.leases.length).toBe(1);
    expect(service.leases[0].postDataJSON()).toEqual({ windowSeconds: 120 });

    await page.getByRole('link', { name: 'Analysis' }).click();
    await expect.poll(() => service.releases.length).toBe(1);
    expect(new URL(service.releases[0].url()).pathname).toBe('/api/sensors/leases/lease-1');

    // And nothing asks again while it stays closed.
    await page.waitForTimeout(1500);
    expect(service.leases).toHaveLength(1);
  });

  test('hardware, external sources, live values, threads and the table of a device', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubSensors(page);
    await page.goto('/sensor');

    const list = page.locator('cx-sensor-list');
    await expect(list.getByRole('option')).toHaveCount(4);
    await expect(list.locator('h2 .count')).toHaveText('37');
    await expect(list.getByRole('option').nth(1)).toContainText('GPU · 7 sensors · 6 logged');
    await expect(list).toContainText('No device connected');
    await expect(list).toContainText('Shared memory is off');
    await expect(list.locator('footer')).toContainText('PawnIO 2.2 · modules 0.2.12');

    await expect(page.locator('cx-page-header')).toContainText('Polled every 250 ms · 10 of 37 logged with captures');

    // The tiles read the well-known metrics; the GPU's table is open because it is the first GPU.
    const tiles = page.locator('cx-sensor-live .tile');
    await expect(tiles).toHaveCount(6);
    await expect(tiles.nth(0)).toContainText('71');
    await expect(tiles.nth(1)).toContainText('412');
    await expect(tiles.nth(5)).toContainText('14.2');
    await expect(page.locator('cx-sensor-live .table h4')).toHaveText('GeForce RTX 5090');
    await expect(page.locator('cx-sensor-table tbody tr')).toHaveCount(7);
    await expect(page.locator('cx-sensor-table tbody tr').first()).toContainText('71 °C');

    await expect(page.locator('cx-sensor-live .heat span')).toHaveCount(24);
    await expect(page.locator('cx-sensor-live .caption')).toHaveText(['P cores', 'E cores']);
    await expect(page.locator('cx-sensor-chart canvas').first()).toBeVisible();

    // The PMD tab is there, and says why it cannot be opened.
    const pmd = page.getByRole('tab', { name: 'Power (PMD)' });
    await expect(pmd).toBeDisabled();
    await expect(pmd).toHaveAttribute('title', 'No device connected');

    // The arrow keys reach it as they reach every tab, and it does not open.
    await page.getByRole('tab', { name: 'Selection' }).click();
    await expect(page.getByRole('tab', { name: 'Selection' })).toHaveAttribute('aria-selected', 'true');
    await page.keyboard.press('ArrowRight');
    await expect(page.getByRole('tab', { name: 'Selection' })).toHaveAttribute('aria-selected', 'true');
    await page.getByRole('tab', { name: 'Live' }).click();

    // Another device opens its own table.
    await list.getByRole('option').nth(0).click();
    await expect(page.locator('cx-sensor-live .table h4')).toHaveText('Core Ultra 9 285K');
  });

  test('the filter narrows the list and the table; the log switch changes the selection', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const service = await stubSensors(page);
    await page.goto('/sensor');

    await expect(page.locator('cx-sensor-table tbody tr')).toHaveCount(7);

    await page.getByRole('radio', { name: 'Logged' }).click();
    await expect(page.locator('cx-sensor-list').getByRole('option')).toHaveCount(3);
    await expect(page.locator('cx-sensor-table tbody tr')).toHaveCount(6);

    await page.getByRole('radio', { name: 'All' }).click();
    await page.getByRole('checkbox', { name: 'Log GPU Fan with captures' }).click();

    await expect.poll(() => service.patches).toEqual([{ logged: { '/gpu/0/fan/0': true } }]);
    await expect(page.getByRole('checkbox', { name: 'Log GPU Fan with captures' })).toHaveAttribute('aria-checked', 'true');
    await expect(page.locator('cx-page-header')).toContainText('11 of 37 logged');

    await page.getByRole('searchbox', { name: 'Filter sensors' }).fill('junction');
    await expect(page.locator('cx-sensor-table tbody tr')).toHaveCount(1);
  });

  test('a longer window renews the lease with it and asks for that much history', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const service = await stubSensors(page);
    const history = page.waitForRequest((request) => request.url().includes('/api/sensors/history?seconds=600'));

    await page.goto('/sensor');
    await expect(page.locator('cx-sensor-live .tile').first()).toContainText('71');

    await page.getByRole('radio', { name: '10 min' }).click();

    await history;
    await expect.poll(() => service.renewals.map((request) => request.postDataJSON())).toContainEqual({ windowSeconds: 600 });
    await expect(page.locator('cx-sensor-live .table .aside')).toHaveText('last 10 min');
  });

  test('a machine without sensors says why and takes no lease', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const service = await stubSensors(page, { telemetry: { state: 'unavailable', reason: 'The Linux telemetry source is not part of this service yet.' } });
    await page.goto('/sensor');

    await expect(page.locator('cx-page-header')).toContainText('The Linux telemetry source is not part of this service yet.');
    await expect(page.locator('cx-sensor-list')).toContainText('The Linux telemetry source is not part of this service yet.');
    await page.waitForTimeout(500);
    expect(service.leases).toHaveLength(0);
  });

  test('the capture statistics show what the sensors read during the capture chosen in the library', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    const service = await stubSensors(page);
    await page.goto('/sensor');
    await expect.poll(() => service.leases.length).toBe(1);

    await page.getByRole('tab', { name: 'Capture statistics' }).click();

    // A tab without live values lets the sensors go.
    await expect.poll(() => service.releases.length).toBe(1);

    // While the statistics are open, the records are the list.
    await expect(page.locator('cx-record-library').getByRole('option')).toHaveCount(8);
    await expect(page.locator('cx-sensor-list')).toHaveCount(0);

    const cards = page.locator('cx-capture-statistics .card');
    await expect(cards).toHaveCount(2);
    await expect(cards.nth(1).locator('h4')).toHaveText('GeForce RTX 5090');
    await expect(cards.nth(1).locator('tbody tr').first()).toContainText('64');
    await picture(page, testInfo, 'sensor-capture-statistics');

    await page.locator('cx-record-library').getByRole('option').nth(1).click();
    await expect(cards.nth(1).locator('tbody tr').first()).toContainText('70');

    // Back on the live tab the hardware is the list again, and the sensors are read again.
    await page.getByRole('tab', { name: 'Live' }).click();
    await expect(page.locator('cx-sensor-list')).toBeVisible();
    await expect.poll(() => service.leases.length).toBe(2);
    await expect(page.locator('cx-sensor-live .tile').first()).toContainText('71');
  });

  test('Export CSV saves every sensor the filter shows, with its value and statistics', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await stubSensors(page);
    await page.goto('/sensor');
    await expect(page.locator('cx-sensor-live .tile').first()).toContainText('71');

    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Export CSV' }).click();
    const file = await download;

    expect(file.suggestedFilename()).toMatch(/^capframex-sensors-\d{8}-\d{6}\.csv$/);

    const lines = readFileSync((await file.path())!, 'utf8').trimEnd().split('\r\n');

    expect(lines[0]).toBe('Device,Sensor,Type,Unit,Now,Min (120 s),Avg (120 s),Max (120 s),Logged,Id');
    expect(lines).toHaveLength(38);
    expect(lines).toContain('GeForce RTX 5090,GPU Core,temperature,°C,71,67.45,70.29,73.84,yes,/gpu/0/temperature/0');

    // The filter narrows the file as it narrows the table.
    await page.getByRole('radio', { name: 'Logged' }).click();
    const logged = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Export CSV' }).click();

    expect(readFileSync((await (await logged).path())!, 'utf8').trimEnd().split('\r\n')).toHaveLength(11);
  });

  for (const desktop of ['windows', 'gnome', 'kde']) {
    for (const theme of ['dark', 'light'] as const) {
      test(`the ${desktop} look, ${theme}`, async ({ page }, testInfo) => {
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? 'system' : 'custom' }, theme });
        await stubSensors(page);
        await page.goto('/sensor');

        await expect(page.locator('html')).toHaveAttribute('data-cx-skin', desktop);
        await expect(page.locator('cx-sensor-live .tile').first()).toContainText('71');
        await expect(page.locator('cx-sensor-chart canvas').first()).toBeVisible();

        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        expect(overflow, 'the page scrolls sideways').toBe(0);

        await picture(page, testInfo, `sensor-${desktop}-${theme}`);
      });
    }
  }
});
