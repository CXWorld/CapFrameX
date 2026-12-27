import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { LOOKS, Look, NARROW, expectAbove, expectNoSidewaysScroll, expectWhole, nameOf, stubOptionsOf } from './narrow';
import { stubService } from './stub-service';

/**
 * The capture view against a stubbed service: the process list, the state, start and stop, the run
 * history and the settings, and a service that cannot capture.
 *
 * The capture's endpoints are answered here, by routes registered after the shared stub, so the
 * stub stays the shell's and the looks'.
 */

test.use({ viewport: { width: 1280, height: 800 } });

const AS_OF = '2026-12-08T16:10:31Z';

interface CaptureFixture {
  state: Record<string, unknown>;
  starts: number;
  stops: number;
  pinned: number[];
  patches: Record<string, unknown>[];
}

function sparkline(base: number, jitter: number): number[] {
  return Array.from({ length: 48 }, (_, index) => base + Math.sin(index * 1.7) * jitter + (index % 7 === 0 ? jitter : 0));
}

const PROCESSES = [
  { processId: 4242, name: 'Cyberpunk2077', gameName: 'Cyberpunk 2077', graphicsApi: 'DXGI', presentMode: 'Hardware: Independent Flip', framesPerSecond: 143, gpuBusyShare: 0.92, idleSeconds: 0, hasGeneratedFrames: false, recentFrameTimes: sparkline(6.9, 0.6), ignored: false, isTarget: true },
  { processId: 1880, name: 'steamwebhelper', gameName: null, graphicsApi: 'DXGI', presentMode: 'Composed: Flip', framesPerSecond: 60, gpuBusyShare: 0.03, idleSeconds: 0, hasGeneratedFrames: false, recentFrameTimes: sparkline(16.6, 0.3), ignored: false, isTarget: false },
  { processId: 9120, name: 'Discord', gameName: null, graphicsApi: 'DXGI', presentMode: 'Composed: Flip', framesPerSecond: 12, gpuBusyShare: 0.01, idleSeconds: 0, hasGeneratedFrames: false, recentFrameTimes: sparkline(83, 20), ignored: true, isTarget: false },
];

const TARGET = { processId: 4242, processName: 'Cyberpunk2077', pinned: false, reason: 'gpuDominant', detail: 'GPU busy 92 %', candidates: 2 };

const SETTINGS = {
  hotkey: 'F11',
  resetHistoryHotkey: 'Alt+R',
  captureTimeSeconds: 20,
  startDelaySeconds: 0,
  hotkeySound: 'voice',
  hotkeySoundVolume: 25,
  hideOverlayWhileCapturing: true,
  logSensors: true,
  useRunHistory: true,
  historyRuns: 3,
  secondMetric: 'p1',
  thirdMetric: 'p0dot2',
  aggregate: true,
  saveAggregationOnly: false,
  outlierHandling: 'replace',
  outlierPercentage: 3,
  relatedMetric: 'second',
  updateIgnoreList: true,
  suggestIgnored: false,
};

const HISTORY = {
  enabled: true,
  slots: 3,
  secondMetric: 'p1',
  thirdMetric: 'p0dot2',
  relatedMetric: 'second',
  outlierPercentage: 3,
  aggregate: true,
  runs: [
    { index: 1, capturedAt: '2026-12-08T16:10:02Z', processName: 'Cyberpunk2077', durationSeconds: 20, frameCount: 2824, average: 141.2, second: 98.7, third: 86.1, deviationPercent: null, outlier: false, fileName: 'CapFrameX-Cyberpunk2077.exe-2026-12-08T171002.json' },
  ],
  resultSoFar: { average: 141.2, second: 98.7, third: 86.1, runs: 1 },
  aggregated: null,
  aggregatedFileName: null,
};

const LOG = [
  { at: '2026-12-08T16:09:41Z', text: 'Target Cyberpunk2077 (auto)', level: 'info' },
  { at: '2026-12-08T16:10:02Z', text: 'Run 1 saved · 20.0 s · 2,824 frames', level: 'info' },
  { at: '2026-12-08T16:10:31Z', text: 'Capturing Cyberpunk2077 for 20.0 s', level: 'info' },
];

function status(state: string, extra: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    state,
    available: true,
    unavailableReason: null,
    source: 'PresentMon 2.5.1',
    target: TARGET,
    captureTimeSeconds: 20,
    elapsedSeconds: state === 'capturing' ? 12.4 : null,
    delayRemainingSeconds: null,
    run: state === 'capturing' ? 2 : null,
    runs: 3,
    asOf: AS_OF,
    message: null,
    ...extra,
  };
}

/** The frames of a capture 12.4 s in, at about 143 fps, with a few spikes: what the stream would send. */
function liveBatch(state: string): Record<string, unknown> {
  const start = 1000;
  const times: number[] = [];
  const frameTimes: number[] = [];
  let time = start - 0.5;
  let index = 0;

  while (time < start + 12.4) {
    const wobble = Math.sin(index * 0.37) * 0.45 + Math.sin(index * 0.071) * 0.35;
    const spike = index % 431 === 200 ? 3.6 : index % 977 === 500 ? 2.2 : 0;
    const frame = 6.9 + wobble + spike;

    time += frame / 1000;
    times.push(Number(time.toFixed(5)));
    frameTimes.push(Number(frame.toFixed(3)));
    index++;
  }

  return {
    processId: 4242,
    times,
    frameTimes,
    metrics: { current: 143, average: 141.8, onePercentLow: 99.2, p1: 101.4, frameTime: 6.9, windowSeconds: 20, windowFrames: times.length },
    captureStartSeconds: state === 'capturing' ? start : null,
    state,
  };
}

/** Answers the capture's endpoints and the capabilities, after the shared stub. */
async function stubCapture(
  page: Page,
  options: { state?: string; unavailable?: string; processes?: 'some' | 'none' } = {},
): Promise<CaptureFixture> {
  const fixture: CaptureFixture = {
    state: options.unavailable
      ? status('idle', { available: false, unavailableReason: options.unavailable, target: null, source: 'none' })
      : status(options.state ?? 'armed'),
    starts: 0,
    stops: 0,
    pinned: [],
    patches: [],
  };

  await page.route('**/api/capabilities', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        platform: 'windows',
        osDescription: 'Windows 11',
        processArchitecture: 'X64',
        capabilities: [
          options.unavailable
            ? { id: 'capture', name: 'Frame capture', state: 'unavailable', scope: 'capture', reason: options.unavailable }
            : { id: 'capture', name: 'Frame capture (PresentMon 2.5.1)', state: 'available', scope: 'capture', reason: null },
          options.unavailable
            ? { id: 'capture.sound', name: 'Capture announcements', state: 'unavailable', scope: 'capture', reason: 'This service plays no sounds yet.' }
            : { id: 'capture.sound', name: 'Capture announcements', state: 'available', scope: 'capture', reason: null },
        ],
      }),
    }),
  );

  // The live stream: one batch as soon as the view subscribes.
  await page.routeWebSocket('**/api/stream**', (socket) => {
    socket.onMessage((message) => {
      const command = JSON.parse(String(message)) as { subscribe?: string };

      if (command.subscribe === 'capture.live' && !options.unavailable) {
        socket.send(JSON.stringify({ topic: 'capture.live', payload: liveBatch(String(fixture.state['state'])) }));
      }
    });
  });

  await page.route('**/api/capture/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    const json = (body: unknown, code = 200) =>
      route.fulfill({ status: code, contentType: 'application/json', body: JSON.stringify(body) });

    switch (`${request.method()} ${path}`) {
      case 'GET /api/capture/state':
        return json(options.processes === 'none' ? { ...fixture.state, state: 'idle', target: null } : fixture.state);
      case 'GET /api/capture/processes':
        if (options.unavailable) {
          return json({ processes: [], target: null, ignoredNames: [], watching: false });
        }

        return json(
          options.processes === 'none'
            ? { processes: [], target: null, ignoredNames: ['Battle.net', '1Password', '3DMark', 'Discord'], watching: true }
            : { processes: PROCESSES, target: TARGET, ignoredNames: ['Battle.net', '1Password', '3DMark', 'Discord'], watching: true },
        );
      case 'PUT /api/capture/target': {
        const { processId } = request.postDataJSON() as { processId: number };
        fixture.pinned.push(processId);

        return json({ processes: PROCESSES, target: { ...TARGET, processId, pinned: true, reason: 'pinned' }, ignoredNames: [], watching: true });
      }
      case 'GET /api/capture/history':
        return json(HISTORY);
      case 'GET /api/capture/settings':
        return json(SETTINGS);
      case 'PATCH /api/capture/settings':
        fixture.patches.push(request.postDataJSON() as Record<string, unknown>);

        return json({ ...SETTINGS, ...(request.postDataJSON() as object) });
      case 'GET /api/capture/log':
        return json(LOG);
      case 'POST /api/capture/start':
        fixture.starts++;

        if (options.unavailable) {
          return json({ title: 'The capture did not start.', detail: options.unavailable, status: 409 }, 409);
        }

        fixture.state = status('capturing', { elapsedSeconds: 0, run: 2 });

        return json(fixture.state, 202);
      case 'POST /api/capture/stop':
        fixture.stops++;
        fixture.state = status('processing');

        return json(fixture.state, 202);
      default:
        return json({}, 404);
    }
  });

  return fixture;
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('capture', () => {
  test('lists the processes with the target on top, the others below and the ignored ones apart', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page);
    await page.goto('/capture');

    const list = page.locator('cx-capture-processes');
    const cards = list.locator('cx-capture-process-card');

    await expect(cards).toHaveCount(3);
    await expect(cards.nth(0)).toContainText('Cyberpunk2077');
    await expect(cards.nth(0)).toHaveClass(/target/);
    await expect(list).toContainText('auto-selected');
    await expect(cards.nth(1)).toContainText('steamwebhelper');
    await expect(cards.nth(2)).toHaveClass(/ignored/);
    await expect(list).toContainText('4 processes');

    // The context list stands where the record library stands in the analysis view.
    const box = (await list.boundingBox())!;
    expect(box.width).toBe(272);
  });

  test('pins a process by clicking it', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture');

    await page.locator('cx-capture-process-card', { hasText: 'steamwebhelper' }).click();

    await expect.poll(() => fixture.pinned).toEqual([1880]);
  });

  test('starts and stops a capture and shows its state', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture');

    const state = page.locator('cx-capture-state');
    await expect(state).toHaveAttribute('data-state', 'armed');
    await expect(state).toContainText('Ready');

    await page.getByRole('button', { name: /Start capture/ }).click();

    await expect(state).toHaveAttribute('data-state', 'capturing');
    await expect(state).toContainText('run 2 of 3');
    await expect(page.locator('cx-capture-history')).toContainText('2 · recording');
    expect(fixture.starts).toBe(1);

    await page.getByRole('button', { name: /Stop capture/ }).click();

    await expect(state).toHaveAttribute('data-state', 'processing');
    expect(fixture.stops).toBe(1);
  });

  test('draws the stream: the live frame times, the numbers in the banner and the run being recorded', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await stubCapture(page, { state: 'capturing' });
    await page.goto('/capture');

    const state = page.locator('cx-capture-state');

    await expect(state).toContainText('143');
    await expect(state).toContainText('141.8');
    await expect(state).toContainText('99.2');
    await expect(state).toContainText('6.9');
    await expect(page.locator('cx-live-chart canvas')).toHaveCount(1);
    await expect(page.locator('cx-capture-history tr.live')).toContainText('141.8');
  });

  test('shows the run history with the result so far', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await stubCapture(page);
    await page.goto('/capture');

    const history = page.locator('cx-capture-history');

    await expect(history.locator('th')).toHaveText(['Run', 'Avg', 'P1', 'P0.2', 'Δ P1']);
    await expect(history.locator('tbody tr')).toHaveCount(3);
    await expect(history).toContainText('141.2');
    await expect(history).toContainText('3 · pending');
    await expect(history).toContainText('Result so far · 1 of 3 runs');
    await expect(history).toContainText('Mark and replace outliers above 3 % on P1');
  });

  test('sends a changed setting to the service', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture');

    const time = page.getByLabel('Capture time in seconds, 0 records until stopped');
    await expect(time).toHaveValue('20');
    await time.fill('60');
    await time.press('Enter');

    await expect.poll(() => fixture.patches).toEqual([{ captureTimeSeconds: 60 }]);
  });

  test('a service that cannot capture says why, and the button stays disabled', async ({ page }) => {
    const reason = 'Capture on Linux takes its frames from the CapFrameX Vulkan layer, and this service does not talk to it yet.';

    await stubService(page, { desktop: { desktop: 'gnome', titleBar: 'custom' } });
    await stubCapture(page, { unavailable: reason });
    await page.goto('/capture');

    await expect(page.locator('cx-capture-processes')).toContainText(reason);
    await expect(page.locator('cx-page-header')).toContainText(reason);
    await expect(page.getByRole('button', { name: /Start capture/ })).toBeDisabled();

    // No player: the sound setting says why instead of pretending to do something.
    await expect(page.getByLabel('Hotkey sound', { exact: true })).toBeDisabled();
    await expect(page.locator('cx-capture-settings label[title]')).toHaveAttribute('title', 'This service plays no sounds yet.');
  });

  test('a changed sound volume goes to the service, which plays it as a preview', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture');

    await expect(page.getByLabel('Hotkey sound', { exact: true })).toBeEnabled();
    await page.getByLabel('Hotkey sound volume').fill('60');

    await expect.poll(() => fixture.patches).toEqual([{ hotkeySoundVolume: 60 }]);
  });

  for (const desktop of ['windows', 'gnome', 'kde'] as const) {
    for (const theme of ['dark', 'light'] as const) {
      test(`looks: ${desktop}, ${theme}`, async ({ page }, testInfo) => {
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? undefined : 'custom' }, theme });
        await stubCapture(page, { state: 'capturing' });
        await page.goto('/capture');

        await expect(page.locator('cx-capture-process-card')).toHaveCount(3);
        await expect(page.locator('cx-capture-state')).toHaveAttribute('data-state', 'capturing');
        await expect(page.locator('cx-capture-history')).toContainText('141.2');
        await expect(page.locator('cx-live-chart canvas')).toHaveCount(1);
        await expect(page.locator('cx-capture-state')).toContainText('99.2');

        // Nothing of the view may run off the window at the reference size.
        const overflow = await page.locator('cx-workspace').evaluate((element) => element.scrollWidth - element.clientWidth);
        expect(overflow).toBeLessThanOrEqual(0);

        await picture(page, testInfo, `capture-${desktop}-${theme}`);
      });
    }
  }
});

test.describe('capture, accessibility', () => {
  test('axe finds nothing with processes listed, with none, with the ignore list open and without capture', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page, { state: 'capturing' });
    await page.goto('/capture');
    await expect(page.locator('cx-capture-process-card')).toHaveCount(3);
    await expect(page.locator('cx-live-chart canvas')).toHaveCount(1);
    await expectNoViolations(page, testInfo, 'capture-processes');

    // The ignore list opened for editing.
    await page.getByRole('button', { name: 'Manage' }).click();
    await expect(page.getByRole('list', { name: 'Ignored processes' })).toBeVisible();
    await expectNoViolations(page, testInfo, 'capture-manage');
  });

  test('axe finds nothing when nothing presents', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'gnome', titleBar: 'custom' }, theme: 'light' });
    await stubCapture(page, { processes: 'none' });
    await page.goto('/capture');
    await expect(page.locator('cx-capture-processes')).toContainText('No process is presenting');
    await expectNoViolations(page, testInfo, 'capture-none');
  });

  test('axe finds nothing when the service cannot capture', async ({ page }, testInfo) => {
    await stubService(page, { desktop: { desktop: 'kde' } });
    await stubCapture(page, { unavailable: 'Capture on Linux takes its frames from the CapFrameX Vulkan layer.' });
    await page.goto('/capture');
    await expect(page.locator('cx-capture-processes')).toContainText('Vulkan layer');
    await expectNoViolations(page, testInfo, 'capture-unavailable');
  });

  test('the cards are buttons in lists: one captures the process, the eye ignores it', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture');

    const others = page.getByRole('list', { name: 'Also presenting' });

    await others.getByRole('button', { name: /^Capture steamwebhelper/ }).press('Enter');
    await expect.poll(() => fixture.pinned).toEqual([1880]);

    await expect(page.getByRole('list', { name: /Target/ }).getByRole('button', { name: /the capture target/ })).toHaveAttribute('aria-current', 'true');
    await expect(page.getByRole('button', { name: 'Ignore steamwebhelper' })).toBeAttached();
    await expect(page.getByRole('list', { name: 'Ignored' }).getByRole('button', { name: /^Discord/ })).toBeDisabled();
  });
});

test.describe('capture, a narrow window', () => {
  for (const look of LOOKS) {
    test(`${nameOf(look)}: no card lies over another, and every field of the settings shows its value`, async ({ page }, testInfo) => {
      await narrowCapture(page, testInfo, look);
    });
  }

  async function narrowCapture(page: Page, testInfo: TestInfo, look: Look): Promise<void> {
    await page.setViewportSize(NARROW);
    await stubService(page, stubOptionsOf(look));
    await stubCapture(page);
    await page.goto('/capture');
    await expect(page.locator('cx-capture-process-card')).toHaveCount(3);
    await expect(page.locator('cx-capture-history tbody tr')).toHaveCount(3);

    // The run history is as tall as its runs need, so the cards under it start where it ends.
    await expectAbove(page.locator('cx-capture-history'), page.locator('cx-capture-log'));
    await expectAbove(page.locator('section.live'), page.locator('cx-capture-settings'));

    // Nothing of the history is cut off inside its card either.
    const inside = await page.locator('cx-capture-history').evaluate((card) => card.scrollHeight - card.clientHeight);
    expect(inside).toBeLessThanOrEqual(0);

    await expectWhole(page.locator('cx-capture-settings').locator('input[type="text"], input[type="number"]'));
    await expect(page.getByRole('textbox', { name: 'Capture hotkey' })).toHaveValue('F11');

    // The heading stays one line; the legend goes under it.
    const heading = (await page.getByRole('heading', { name: 'Live frame times' }).boundingBox())!;
    expect(heading.height).toBeLessThan(24);

    await expectNoSidewaysScroll(page);
    await picture(page, testInfo, `capture-narrow-${look.desktop}-${look.theme}`);
  }

  test('a history of many runs makes its row taller instead of lying over the log', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page);

    // Ten runs to a history; the settings allow twenty.
    await page.route('**/api/capture/history', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ...HISTORY, slots: 10 }) }),
    );
    await page.goto('/capture');
    await expect(page.locator('cx-capture-history tbody tr')).toHaveCount(10);

    const history = page.locator('cx-capture-history');

    await expectAbove(history, page.locator('cx-capture-log'));
    expect(await history.evaluate((card) => card.scrollHeight - card.clientHeight)).toBeLessThanOrEqual(0);

    // The window is not tall enough for all of it, so the workspace scrolls to the rest.
    expect(await page.locator('cx-workspace').evaluate((element) => element.scrollHeight - element.clientHeight)).toBeGreaterThan(0);
    await expectNoSidewaysScroll(page);
  });

  test('a window wide enough keeps the four fields of the settings in one row', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page);
    await page.goto('/capture');

    const fields = page.locator('cx-capture-settings .field');

    await expect(fields).toHaveCount(4);

    const tops = await fields.evaluateAll((elements) => elements.map((element) => Math.round(element.getBoundingClientRect().top)));

    expect(new Set(tops).size).toBe(1);
  });
});

test.describe('capture, the rail', () => {
  test('an available capture opens from the rail', async ({ page }) => {
    await stubService(page, { desktop: { desktop: 'windows' } });
    await stubCapture(page);
    await page.goto('/analysis');

    const entry = page.locator('cx-rail').getByRole('link', { name: 'Capture' });

    await expect(entry).not.toHaveAttribute('aria-disabled');
    await entry.click();
    await expect(page).toHaveURL(/\/capture$/);
    await expect(page.locator('cx-capture-process-card')).toHaveCount(3);
  });

  test('an unavailable capture is disabled on the rail with the reason, and the view says it too', async ({ page }) => {
    const reason = 'Capture on Linux takes its frames from the CapFrameX Vulkan layer, and this service does not talk to it yet.';

    await stubService(page, { desktop: { desktop: 'gnome' } });
    await stubCapture(page, { unavailable: reason });
    await page.goto('/analysis');

    const entry = page.locator('cx-rail').getByRole('link', { name: 'Capture' });

    await expect(entry).toHaveAttribute('aria-disabled', 'true');
    await expect(entry).toHaveAccessibleDescription(reason);

    // A deep link still opens the view, which says why itself.
    await page.goto('/capture');
    await expect(page.locator('cx-page-header')).toContainText(reason);
  });
});

test.describe('capture, the compact window', () => {
  const COMPACT = { width: 420, height: 640 };

  test('is the control column: target, ring, live numbers, start and stop, three settings, the last runs', async ({ page }) => {
    await page.setViewportSize(COMPACT);
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    const fixture = await stubCapture(page);
    await page.goto('/capture?cx-mode=capture');

    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'compact');
    await expect(page.locator('cx-capture-processes')).toHaveCount(0);

    const panel = page.locator('cx-capture-panel');

    await expect(panel.getByRole('button', { name: /Capture target: Cyberpunk2077/ })).toBeVisible();
    await expect(panel.locator('cx-ring')).toBeVisible();
    await expect(panel.getByLabel('Capture time in seconds, 0 records until stopped')).toHaveValue('20');
    await expect(panel.getByLabel('Start delay in seconds')).toHaveValue('0');
    await expect(panel.getByLabel('Capture hotkey')).toHaveValue('F11');
    await expect(panel.locator('cx-capture-history')).toContainText('Run 1 · 20.0 s');

    // Nothing runs off the narrow window.
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBe(0);

    // The process list is folded into the picker.
    await panel.getByRole('button', { name: /Capture target/ }).click();
    await page.getByRole('menuitemradio', { name: /steamwebhelper/ }).click();
    await expect.poll(() => fixture.pinned).toEqual([1880]);

    await panel.getByRole('button', { name: /Start capture/ }).click();
    await expect(panel).toHaveAttribute('data-state', 'capturing');
    await expect(panel.getByRole('button', { name: /Stop capture/ })).toBeVisible();
  });

  test('"Open in Analysis" switches to the full window at the analysis', async ({ page }) => {
    await page.setViewportSize(COMPACT);
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page);
    await page.goto('/capture?cx-mode=capture');

    await page.getByRole('link', { name: 'Open in Analysis' }).click();

    await expect(page).toHaveURL(/\/analysis$/);
    await expect(page.locator('html')).toHaveAttribute('data-cx-layout', 'full');
  });

  test('axe finds nothing in the compact window', async ({ page }, testInfo) => {
    await page.setViewportSize(COMPACT);
    await stubService(page, { desktop: { desktop: 'windows', titleBar: 'custom' } });
    await stubCapture(page, { state: 'capturing' });
    await page.goto('/capture?cx-mode=capture');
    await expect(page.locator('cx-capture-panel cx-live-chart canvas')).toHaveCount(1);

    await expectNoViolations(page, testInfo, 'capture-compact');
  });

  for (const desktop of ['windows', 'gnome', 'kde'] as const) {
    for (const theme of ['dark', 'light'] as const) {
      test(`compact looks: ${desktop}, ${theme}`, async ({ page }, testInfo) => {
        await page.setViewportSize(COMPACT);
        await stubService(page, { desktop: { desktop, titleBar: desktop === 'kde' ? undefined : 'custom' }, theme });
        await stubCapture(page, { state: 'capturing' });
        await page.goto('/capture?cx-mode=capture');

        await expect(page.locator('cx-capture-panel cx-live-chart canvas')).toHaveCount(1);
        await expect(page.locator('cx-capture-panel')).toContainText('143');

        await picture(page, testInfo, `capture-compact-${desktop}-${theme}`);
      });
    }
  }
});
