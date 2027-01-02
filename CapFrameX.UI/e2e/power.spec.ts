import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { LOOKS, NARROW, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import { SettingsSections, answerCapabilities, answerSettingsSections } from './shell-stub';
import { stubService } from './stub-service';

/** The power view, and the measured power of a capture in the sensor view, against a stubbed service. */

const METERS = [
  { id: 'powenetics', name: 'Powenetics v2', available: true, reason: null, needsPort: true, ports: ['COM3', 'COM5'], sampleMs: [1, 2, 5, 10, 20, 50], defaultSampleMs: 1 },
  { id: 'benchlab', name: 'BENCHLAB', available: true, reason: null, needsPort: false, ports: [], sampleMs: [25, 50, 100, 200, 500, 1000], defaultSampleMs: 100 },
];

interface PowerService {
  readonly settings: SettingsSections;
  readonly starts: unknown[];
  stops: number;
  readings: number;
  refuse: string | null;
}

/** A gentle wobble, the same on every run, so the pictures can be compared. */
const wave = (seed: number, index: number) => Math.sin(index * 0.21 + seed) * 6 + Math.sin(index * 0.047 + seed * 2) * 11;

async function stubPower(page: Page, theme: 'dark' | 'light' = 'dark', meters: typeof METERS = METERS): Promise<PowerService> {
  const settings = await answerSettingsSections(page, { theme });
  const service: PowerService = { settings, starts: [], stops: 0, readings: 0, refuse: null };
  let status: Record<string, unknown> = { state: 'off', meters };
  const json = (body: unknown, code = 200) => ({ status: code, contentType: 'application/json', body: JSON.stringify(body) });

  await answerCapabilities(page, [
    { id: 'telemetry', name: 'Sensor telemetry', state: 'available', scope: 'telemetry', reason: null },
    { id: 'pmd', name: 'Power measurement devices', state: 'available', scope: 'telemetry', reason: null },
  ]);
  await page.route('**/api/sensors/**', (route) => route.fulfill(json({ id: 'lease-1', expiresInMs: 30000, windowSeconds: 120, sensorCount: 5, times: [], series: [] })));
  await page.route('**/api/power**', (route) => route.fulfill(json(status)));
  await page.route('**/api/power/start', (route) => {
    service.starts.push(route.request().postDataJSON());

    if (service.refuse) {
      return route.fulfill(json({ title: 'No power is measured.', detail: service.refuse, status: 409 }, 409));
    }

    const { meter, port } = route.request().postDataJSON() as { meter: string; port: string | null };
    status = { state: 'measuring', meter, port, sampleMs: 1, deviceRate: port ? 979 : null, lost: port ? 0 : null, meters };

    return route.fulfill(json(status));
  });
  await page.route('**/api/power/stop', (route) => {
    service.stops++;
    status = { state: 'off', meters };

    return route.fulfill(json(status));
  });
  await page.route('**/api/power/readings**', (route) => {
    service.readings++;
    const seconds = Number(new URL(route.request().url()).searchParams.get('seconds'));
    const curve = (watts: number, seed: number) => Array.from({ length: 300 }, (_, index) => Math.round((watts + wave(seed, index)) * 10) / 10);
    const statistics = (watts: number) => ({ now: watts, minimum: watts - 17, average: watts - 0.6, maximum: watts + 17 });

    return route.fulfill(
      json({
        state: 'measuring',
        times: Array.from({ length: 300 }, (_, index) => 1_798_000_000_000 + (index * seconds * 1000) / 300),
        gpu: curve(402.3, 0),
        cpu: curve(118.7, 1),
        system: curve(610.2, 2),
        gpuStatistics: statistics(402.3),
        cpuStatistics: statistics(118.7),
        systemStatistics: statistics(610.2),
        rails: [
          { name: 'PCIe slot 12 V', volts: 12.08, amperes: 1.42, watts: 17.2 },
          { name: 'PCIe 1', volts: 12.02, amperes: 32.04, watts: 385.1 },
          { name: 'EPS 1', volts: 12.05, amperes: 9.85, watts: 118.7 },
          { name: 'ATX 5 V standby', volts: 5.04, amperes: null, watts: 1.1 },
        ],
        deviceRate: 979,
        lost: 0,
      }),
    );
  });

  return service;
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('the power view', () => {
  for (const look of LOOKS.slice(1)) {
    test(`the long name of a port on Linux fits (${nameOf(look)})`, async ({ page }, testInfo) => {
      const ports = ['usb-FTDI_FT232R_USB_UART_A50285BI-if00-port0', 'usb-Silicon_Labs_CP2102N_USB_to_UART_Bridge_Controller_9a8e5f3c2d1b0a49-if00-port0'];

      await page.setViewportSize(NARROW);
      await stubService(page, stubOptionsOf(look));
      await stubPower(page, look.theme, [{ ...METERS[0], ports }, METERS[1]]);
      await page.goto('/pmd');

      const choice = page.locator('cx-power-view').getByRole('combobox', { name: /port/i });

      await choice.selectOption(ports[1]);
      await expect(choice).toHaveValue(ports[1]);
      expect((await choice.boundingBox())!.width).toBeLessThanOrEqual(360);
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, 'pmd-linux-port');
    });
  }

  test('a device is chosen, started, read and stopped', async ({ page }, testInfo) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await stubService(page, stubOptionsOf(LOOKS[0]));
    const service = await stubPower(page);
    await page.goto('/sensor');
    await expect(page.locator('cx-sensor-list')).toContainText('In the view PMD');
    await page.locator('cx-rail').getByRole('link', { name: 'PMD' }).click();
    await expect(page).toHaveURL(/\/pmd$/);

    const panel = page.locator('cx-power-view');
    const start = panel.getByRole('button', { name: 'Start', exact: true });

    // Two ports: nobody guesses which one it is.
    await expect(panel.getByRole('status')).toHaveText('Choose the serial port the device is at.');
    await expect(start).toBeDisabled();
    expect(service.readings).toBe(0);
    await picture(page, testInfo, 'power-off');

    await panel.getByLabel('Serial port').selectOption('COM5');
    await panel.getByLabel('A reading every').selectOption('10');
    await expect.poll(() => service.settings.patches).toEqual([{ power: { sampleMs: 10 } }]);

    service.refuse = 'Nothing at COM5 answers like a Powenetics v2.';
    await start.click();
    await expect(panel.getByRole('alert')).toHaveText('Nothing at COM5 answers like a Powenetics v2.');

    service.refuse = null;
    await start.click();
    await expect(panel.getByRole('alert')).toHaveCount(0);
    expect(service.starts.at(-1)).toEqual({ meter: 'powenetics', port: 'COM5' });
    await expect(panel.getByRole('status')).toHaveText('Measuring at COM5 · 979 packets/s');
    await expect(panel.locator('.tile').first()).toContainText('402.3');
    await expect(panel.locator('.tile').first()).toContainText('min 385.3 · avg 401.7 · max 419.3');
    await expect(panel.locator('cx-sensor-chart canvas')).toBeVisible();
    await expect(panel.getByRole('row', { name: /PCIe 1/ })).toContainText('32.04 A');
    await expect(panel.getByRole('row', { name: /standby/ })).toContainText('—');
    await expect(panel.getByLabel('Device', { exact: true })).toBeDisabled();
    await expectNoViolations(page, testInfo, 'power-measuring');
    await picture(page, testInfo, 'power-measuring');

    // It goes on when the view is closed, and nobody asks for readings then.
    await page.locator('cx-rail').getByRole('link', { name: 'Sensors' }).click();
    await expect(page.locator('cx-sensor-view')).toBeVisible();
    const asked = service.readings;
    await page.waitForTimeout(1200);
    expect(service.readings - asked).toBeLessThanOrEqual(1);
    expect(service.stops).toBe(0);

    await page.locator('cx-rail').getByRole('link', { name: 'PMD' }).click();
    await expect(panel.locator('.tile').first()).toContainText('402.3');
    await panel.getByRole('button', { name: 'Stop' }).click();
    await expect(panel.getByRole('status')).toContainText('Choose the serial port');
    expect(service.stops).toBe(1);

    // What was measured stays to be read; nothing is "now".
    await expect(panel.locator('.tile').first().locator('.value')).toHaveText('—');
    await expect(panel.locator('.tile').first()).toContainText('avg 401.7');
  });

  test('a device without a port starts at once, and the two switches are settings', async ({ page }) => {
    await stubService(page, stubOptionsOf(LOOKS[0]));
    const service = await stubPower(page);
    await page.goto('/pmd');

    const panel = page.locator('cx-power-view');
    await panel.getByLabel('Device', { exact: true }).selectOption('benchlab');
    await expect(panel.getByLabel('Serial port')).toHaveCount(0);
    await expect(panel.getByLabel('A reading every')).toHaveValue('100');
    await expect(panel.getByRole('switch', { name: 'Log power with captures' })).toHaveAttribute('aria-checked', 'true');
    await panel.getByRole('switch', { name: 'Log power with captures' }).click();
    await panel.getByRole('switch', { name: 'Start with CapFrameX' }).click();
    await expect.poll(() => service.settings.patches).toEqual([{ power: { logWithCaptures: false } }, { power: { automatic: true } }]);

    await panel.getByRole('button', { name: 'Start', exact: true }).click();
    await expect(panel.getByRole('status')).toHaveText('Measuring · 979 packets/s');
    expect(service.starts).toEqual([{ meter: 'benchlab', port: null }]);
  });

  for (const look of LOOKS) {
    test(`${nameOf(look)}: a narrow window holds it`, async ({ page }, testInfo) => {
      await page.setViewportSize(NARROW);
      await stubService(page, stubOptionsOf(look));
      await stubPower(page, look.theme);
      await page.goto('/pmd');
      const panel = page.locator('cx-power-view');
      await panel.getByLabel('Serial port').selectOption('COM5');
      await panel.getByRole('button', { name: 'Start', exact: true }).click();
      await expect(panel.locator('.tile').first()).toContainText('402.3');
      await expectNoSidewaysScroll(page);
      await picture(page, testInfo, `power-narrow-${look.desktop}-${look.theme}`);
    });
  }
});

test('the statistics of a capture draw what was measured beside what the sensors said', async ({ page }, testInfo) => {
  await page.setViewportSize({ width: 1280, height: 900 });
  await stubService(page, stubOptionsOf(LOOKS[0]));
  await stubPower(page);
  const asked: string[] = [];
  const row = (id: string, name: string, average: number) => ({ id, name, type: 'power', unit: 'W', minimum: average - 20, average, maximum: average + 20, samples: 1000 });

  await page.route('**/api/records/*/sensors', (route) => {
    const id = new URL(route.request().url()).pathname.split('/')[3];
    const device = { id: '/pmd', name: 'Power measurement device', kind: 'psu', sensors: [row('/pmd/power/gpu', 'GPU power, measured', 402), row('/pmd/power/cpu', 'CPU power, measured', 119)] };

    return route.fulfill({
      contentType: 'application/json',
      body: JSON.stringify({ recordId: id, runCount: 1, devices: [{ id: '/gpu/0', name: 'GeForce RTX 5090', kind: 'gpu', sensors: [row('/gpu/0/power/0', 'GPU Power', 381)] }, ...(id === 'record-1' ? [device] : [])] }),
    });
  });
  await page.route('**/api/records/*/power', (route) => {
    const id = new URL(route.request().url()).pathname.split('/')[3];
    const times = Array.from({ length: 600 }, (_, index) => index / 10);
    const curve = (key: string, watts: number, measured: boolean, every: number, seed: number) => ({
      key,
      measured,
      times: times.filter((_, index) => index % every === 0),
      watts: times.filter((_, index) => index % every === 0).map((time) => watts + wave(seed, time * 10)),
    });

    asked.push(id);

    return route.fulfill({
      contentType: 'application/json',
      body: JSON.stringify({
        recordId: id,
        curves: [curve('gpu', 402, true, 1, 0), curve('cpu', 119, true, 1, 1), curve('system', 610, true, 1, 2), curve('gpu', 381, false, 5, 0), curve('cpu', 112, false, 5, 1)],
      }),
    });
  });

  await page.goto('/sensor?tab=statistics');
  const charts = page.locator('cx-power-curves .card');
  await expect(charts).toHaveCount(3);
  await expect(charts.nth(0)).toContainText('Measured');
  await expect(charts.nth(0)).toContainText('Sensor');
  await expect(charts.nth(2)).not.toContainText('Sensor');
  await expect(charts.nth(0).locator('canvas')).toBeVisible();
  await expectNoViolations(page, testInfo, 'power-of-a-capture');
  await picture(page, testInfo, 'power-of-a-capture');

  // A capture without a device has no curves, and is not asked for any.
  await page.locator('cx-record-library').getByRole('option').nth(1).click();
  await expect(charts).toHaveCount(0);
  expect(new Set(asked)).toEqual(new Set(['record-1']));
});
