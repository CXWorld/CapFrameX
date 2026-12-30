import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { answerCapabilities } from './shell-stub';
import { StubOptions, stubService } from './stub-service';

/** The question after CapFrameX has ended with an error. That what is sent is what was shown, the service's own tests say. */

const REPORT = {
  reportId: '5e0a9d2c-9d1c-4a4e-8f39-0d2f3c1c2b11',
  createdUtc: '2026-12-27T10:00:00+00:00',
  appVersion: '2.0.1.7',
  component: 'service',
  os: 'Windows 11 10.0.26300 X64',
  error: 'Error c0000005 in nvapi64.dll 32.0.15.9000 at 0000000000012345, as Windows says.',
  log: Array.from({ length: 80 }, (_, line) => `2026-12-27 10:59:${String(line % 60).padStart(2, '0')}.000 [INF] CapFrameX.Service: Line ${line}.`).join('\n'),
};

async function start(page: Page, { report = REPORT as object | null, refusals = 0, stub = {} as StubOptions } = {}) {
  const asked: string[] = [];

  await stubService(page, stub);
  await answerCapabilities(page);
  await page.route(/\/api\/crash-report(\/.*)?$/, (route) => {
    const request = route.request();

    if (request.method() === 'GET') {
      return report ? route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(report) }) : route.fulfill({ status: 204 });
    }

    asked.push([request.method(), new URL(request.url()).pathname, request.postData()].filter(Boolean).join(' '));

    if (refusals-- > 0) {
      return route.fulfill({
        status: 502,
        contentType: 'application/problem+json',
        body: JSON.stringify({ title: 'The report was not sent.', detail: "CapFrameX' server could not be reached. Try again later." }),
      });
    }

    return route.fulfill({ status: 204 });
  });
  await page.goto('/');

  return { asked, dialog: page.getByRole('dialog', { name: 'CapFrameX ended with an error' }) };
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('the report of an error', () => {
  test.use({ viewport: { width: 1280, height: 800 } });

  test('is shown whole, and sent with what the user says to it', async ({ page }, testInfo) => {
    const { asked, dialog } = await start(page, { refusals: 1 });

    await expect(dialog.getByText('Version 2.0.1.7')).toBeVisible();
    await expect(dialog.getByRole('textbox')).toBeFocused();
    await dialog.getByText('What would be sent').click();
    await expect(dialog.getByRole('region', { name: 'The report' })).toContainText(REPORT.error);
    await expect(dialog.getByRole('region', { name: 'The report' })).toContainText('Line 79.');
    await dialog.getByRole('textbox').fill('Pressed F11.');
    await picture(page, testInfo, 'asked');
    await expectNoViolations(page, testInfo, 'crash-report');

    // Enter in the field is a new line, and sends nothing.
    await dialog.getByRole('textbox').press('Enter');
    expect(asked).toEqual([]);

    await dialog.getByRole('button', { name: 'Send the report' }).click();
    await expect(dialog.getByRole('alert')).toHaveText("The report was not sent. CapFrameX' server could not be reached. Try again later.");
    await dialog.getByRole('button', { name: 'Send the report' }).click();

    const sent = page.getByRole('dialog', { name: 'The report was sent' });
    await expect(sent.getByText(REPORT.reportId)).toBeVisible();
    await expect(sent.getByRole('button', { name: 'Close' })).toBeFocused();
    await picture(page, testInfo, 'sent');
    expect(asked).toEqual(Array(2).fill(`POST /api/crash-report/${REPORT.reportId}/send {"comment":"Pressed F11."}`));

    await sent.getByRole('button', { name: 'Close' }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  test('says when it was the window, whose service went on', async ({ page }) => {
    await start(page, { report: { ...REPORT, component: 'desktop', error: 'Error 80000003 in libcef.dll 160.1.0.0 at 0000000000012345, as Windows says.' } });

    const dialog = page.getByRole('dialog', { name: 'The window of CapFrameX had an error' });
    await dialog.getByText('What would be sent').click();
    await expect(dialog.getByRole('region', { name: 'The report' })).toContainText('Part: desktop');
  });

  test('is thrown away when it is not to be sent', async ({ page }) => {
    const { asked, dialog } = await start(page);

    await dialog.getByRole('button', { name: 'Do not send' }).click();
    await expect(dialog).toHaveCount(0);
    await expect.poll(() => asked).toEqual([`DELETE /api/crash-report/${REPORT.reportId}`]);
  });

  test('stays when the question is closed without an answer', async ({ page }) => {
    const { asked, dialog } = await start(page);

    await expect(dialog.getByRole('textbox')).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    expect(asked).toEqual([]);

    await page.reload();
    await expect(dialog).toBeVisible();
  });

  test('is not asked for where nothing happened', async ({ page }) => {
    const { dialog } = await start(page, { report: null });

    await expect(page.locator('cx-status-bar')).toBeVisible();
    await page.waitForLoadState('networkidle');
    await expect(dialog).toHaveCount(0);
  });

  for (const theme of ['dark', 'light'] as const) {
    test(`fits a compact window, ${theme}`, async ({ page }, testInfo) => {
      await page.setViewportSize({ width: 420, height: 560 });
      const { dialog } = await start(page, { stub: { theme } });

      await dialog.getByText('What would be sent').click();
      await expect(dialog.getByRole('button', { name: 'Send the report' })).toBeInViewport({ ratio: 1 });
      await expect(dialog.getByRole('button', { name: 'Do not send' })).toBeInViewport({ ratio: 1 });
      await picture(page, testInfo, `compact-${theme}`);
      await expectNoViolations(page, testInfo, `crash-report-compact-${theme}`);
    });
  }
});
