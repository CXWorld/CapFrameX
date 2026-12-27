import { readFile } from 'node:fs/promises';

import { Page, TestInfo, expect, test } from '@playwright/test';

import { expectNoViolations } from './axe';
import { comparisonService } from './comparison-fixture';
import { stubLibrary } from './library-stub';
import { LOOKS, NARROW, expectNoSidewaysScroll, nameOf, stubOptionsOf } from './narrow';
import { answerSettingsSections } from './shell-stub';
import { StubOptions, stubService } from './stub-service';

/** Captures from one user to another in a file: how the list makes one, the file that is opened, and a comparison that goes along. */

const CAPTURE = { runCount: 1, frameCount: 6000, durationSeconds: 60, processor: 'Ryzen 7 9800X3D', gpu: 'Radeon RX 9070 XT', sparkline: [9, 10, 9] };

const FOUND = {
  title: 'Two drivers',
  note: 'Same scene twice.\n<img src=x onerror=alert(1)>',
  createdAt: '2026-12-27T12:00:00Z',
  createdBy: 'CapFrameX 2.0.0.0',
  captures: [
    { ...CAPTURE, index: 0, file: 'a.json', gameName: 'Doom: The Dark Ages', comment: '25.11.1', capturedAt: '2026-12-20T18:00:00Z', averageFps: 143.6 },
    { ...CAPTURE, index: 1, file: 'b.json', gameName: 'Doom: The Dark Ages', comment: '25.12.1', capturedAt: '2026-12-20T18:10:00Z', averageFps: 151.2 },
    { ...CAPTURE, index: 2, file: 'c.json', gameName: 'Cyberpunk 2077', capturedAt: '2026-12-19T18:10:00Z', averageFps: 99, recordId: 'record-3' },
    { index: 3, file: 'broken.json', durationSeconds: 0, runCount: 0, frameCount: 0, problem: 'The file is no capture, or it is damaged.' },
  ],
  comparison: { name: 'Drivers', description: null, captureCount: 2 },
};

interface Service {
  readonly made: Record<string, unknown>[];
  readonly looked: string[];
  readonly taken: { query: string; body: string }[];
}

/** Answers `/api/share` out of this file. */
async function answerShare(page: Page, found: object | null = FOUND): Promise<Service> {
  const service: Service = { made: [], looked: [], taken: [] };
  const headers = { 'Access-Control-Allow-Origin': '*', 'Access-Control-Expose-Headers': 'Content-Disposition' };

  await page.route(
    (url) => url.pathname.startsWith('/api/share'),
    async (route) => {
      const request = route.request();
      const url = new URL(request.url());

      if (request.method() === 'OPTIONS') {
        return route.fulfill({ status: 204, headers: { ...headers, 'Access-Control-Allow-Headers': '*', 'Access-Control-Allow-Methods': '*' } });
      }

      if (url.pathname === '/api/share') {
        service.made.push(request.postDataJSON() as Record<string, unknown>);

        return route.fulfill({
          status: 200,
          contentType: 'application/octet-stream',
          headers: { ...headers, 'Content-Disposition': `attachment; filename="_.capframex"; filename*=UTF-8''F%C3%BCr%20dich.capframex` },
          body: 'PK…CapFrameX export: 2 of 2',
        });
      }

      const body = request.postDataBuffer()?.toString('utf8') ?? '';

      if (url.pathname === '/api/share/look') {
        service.looked.push(body);

        return found
          ? route.fulfill({ status: 200, headers, contentType: 'application/json', body: JSON.stringify(found) })
          : route.fulfill({ status: 400, headers, contentType: 'application/problem+json', body: JSON.stringify({ title: 'The file could not be opened.', detail: 'This is no file of CapFrameX.' }) });
      }

      service.taken.push({ query: url.searchParams.toString(), body });

      const saved = url.searchParams.get('comparison') === 'true';

      return route.fulfill({
        status: 200,
        headers,
        contentType: 'application/json',
        body: JSON.stringify({
          imported: 2, alreadyKnown: 1, failed: 0, errors: [], recordIds: ['record-1', 'record-2', 'record-3'],
          ...(saved ? { comparisonId: 'set-9', comparisonName: 'Drivers (2)' } : {}),
        }),
      });
    },
  );

  return service;
}

async function open(page: Page, options: StubOptions = { desktop: { desktop: 'windows', titleBar: 'custom' } }, path = '/analysis', found: object | null = FOUND): Promise<Service> {
  await stubService(page, options);
  await answerSettingsSections(page);
  await stubLibrary(page, 12);

  const service = await answerShare(page, found);

  await page.goto(path);

  return service;
}

/** A file dragged into the window from outside and let go over an element. */
async function drop(page: Page, files: { name: string; content: string }[], over = 'body'): Promise<void> {
  const transfer = await page.evaluateHandle((all) => {
    const data = new DataTransfer();

    all.forEach((file) => data.items.add(new File([file.content], file.name)));

    return data;
  }, files);

  await page.dispatchEvent(over, 'dragover', { dataTransfer: transfer });
  await expect(page.locator('cx-file-drop .veil')).toBeVisible();
  await page.dispatchEvent(over, 'drop', { dataTransfer: transfer });
  await expect(page.locator('cx-file-drop .veil')).toHaveCount(0);
}

async function picture(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const path = testInfo.outputPath(`${name}.png`);

  await page.screenshot({ path });
  await testInfo.attach(name, { path, contentType: 'image/png' });
}

test.describe('sharing captures', () => {
  test.beforeEach(({ page }) => page.setViewportSize({ width: 1280, height: 800 }));

  test('the chosen captures become one file with what there is to say about them', async ({ page }, testInfo) => {
    const service = await open(page, undefined, '/report');

    await page.locator('cx-record-card').nth(0).locator('[data-check]').click();
    await page.locator('cx-record-card').nth(2).locator('[data-check]').click();
    await page.locator('cx-record-card').nth(3).locator('[data-check]').click();
    await page.locator('cx-record-card').nth(2).click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Share 3 captures…' }).click();

    await expect(page.getByRole('dialog', { name: 'Share 3 captures' })).toBeVisible();
    const dialog = page.getByRole('dialog', { name: /^Share / });
    const list = dialog.getByRole('list', { name: 'Captures for the file' });
    await expect(dialog.getByLabel('Title')).toBeFocused();
    await list.getByRole('button').nth(1).click();
    await expect(list.getByRole('listitem')).toHaveCount(2);

    await dialog.getByLabel('Title').fill(' Für dich ');
    await dialog.getByLabel('Note').fill('Same scene twice.');
    await expectNoViolations(page, testInfo, 'share');
    await picture(page, testInfo, 'share');

    const [download] = await Promise.all([page.waitForEvent('download'), dialog.getByRole('button', { name: 'Save file…' }).click()]);

    expect(download.suggestedFilename()).toBe('Für dich.capframex');
    expect((await readFile((await download.path())!)).toString('utf8')).toContain('CapFrameX export: 2 of 2');
    expect(service.made).toHaveLength(1);
    expect(service.made[0]).toMatchObject({ title: 'Für dich', note: 'Same scene twice.' });
    expect(service.made[0]['ids']).toHaveLength(2);
    await expect(dialog).toHaveCount(0);
    await expect(page.locator('cx-record-library footer .said')).toHaveText('Saved Für dich.capframex');
    // What was left out of the file is chosen in the list still.
    await expect(page.locator('cx-record-library footer')).toContainText('Export 3…');
  });

  test('one capture is shared where a list opens one at a time, and nothing is made without the user', async ({ page }) => {
    const service = await open(page);
    await page.locator('cx-record-card').nth(1).click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Share…' }).click();

    const dialog = page.getByRole('dialog', { name: 'Share this capture' });
    await expect(dialog.getByRole('listitem')).toHaveCount(1);
    await expect(dialog.getByRole('listitem').getByRole('button')).toHaveCount(0);
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog).toHaveCount(0);
    expect(service.made).toEqual([]);
    await expect(page).toHaveURL(/\/analysis/);

    // The open capture's own menu does the same.
    await page.getByRole('button', { name: 'Export', exact: true }).click();
    await page.getByRole('menuitem', { name: 'Share…' }).click();
    const [download] = await Promise.all([page.waitForEvent('download'), dialog.getByRole('button', { name: 'Save file…' }).click()]);
    expect(download.suggestedFilename()).toBe('Für dich.capframex');
    await expect(page.locator('cx-export-menu .status')).toHaveText('Saved Für dich.capframex');
    expect(service.made).toHaveLength(1);
  });

  test('there is no page for it, and none for a cloud', async ({ page }) => {
    await open(page, undefined, '/share');
    await expect(page).toHaveURL(/\/analysis/);
    await page.goto('/cloud');
    await expect(page).toHaveURL(/\/analysis/);
    await expect(page.locator('cx-rail').getByRole('link')).toContainText(['Capture', 'Analysis', 'Overlay', 'Compare', 'Aggregate', 'Sensors', 'Report', 'Settings']);
  });

  test('a file that is dropped shows what is in it before anything is imported', async ({ page }, testInfo) => {
    const service = await open(page, undefined, '/analysis');

    await drop(page, [{ name: 'drivers.capframex', content: 'the file' }]);

    const dialog = page.getByRole('dialog', { name: 'Two drivers' });
    await expect(dialog).toContainText('4 captures · CapFrameX 2.0.0.0 · 27 Dec 2026');
    expect(service.looked).toEqual(['the file']);
    expect(service.taken).toEqual([]);

    // What a stranger wrote is a text, whatever it looks like.
    await expect(dialog.locator('.note')).toContainText('<img src=x onerror=alert(1)>');
    await expect(dialog.locator('img')).toHaveCount(0);

    const captures = dialog.getByRole('list', { name: 'Captures in the file' }).getByRole('checkbox');
    await expect(captures).toHaveCount(4);
    expect(await captures.evaluateAll((all) => all.map((box) => [(box as HTMLInputElement).checked, (box as HTMLInputElement).disabled]))).toEqual([
      [true, false],
      [true, false],
      [false, true],
      [false, true],
    ]);
    await expect(dialog).toContainText('In your library');
    await expect(dialog).toContainText('The file is no capture, or it is damaged.');
    await expectNoViolations(page, testInfo, 'share-open');
    await picture(page, testInfo, 'share-open');

    await captures.nth(1).uncheck();
    await dialog.getByRole('button', { name: 'Import 1 capture' }).click();

    await expect(dialog.getByRole('status')).toHaveText('2 captures imported · 1 was there already · comparison "Drivers (2)" saved');
    // The one that is there already goes along, for the comparison.
    expect(service.taken).toEqual([{ query: 'captures=0&captures=2&comparison=true', body: 'the file' }]);

    await dialog.getByRole('button', { name: 'Open the comparison' }).click();
    await expect(page).toHaveURL(/\/comparison\?.*set=set-9/);
  });

  test('without the comparison only the captures are taken over, and the first one is shown', async ({ page }) => {
    const service = await open(page);

    const [picker] = await Promise.all([page.waitForEvent('filechooser'), page.getByRole('button', { name: 'Open a file with captures' }).click()]);
    await picker.setFiles({ name: 'x.capframex', mimeType: '', buffer: Buffer.from('picked') });

    const dialog = page.getByRole('dialog', { name: 'Two drivers' });
    await dialog.getByRole('checkbox', { name: /Save the comparison/ }).uncheck();
    await dialog.getByRole('button', { name: 'Import 2 captures' }).click();
    await dialog.getByRole('button', { name: 'Show in Analysis' }).click();

    await expect(page).toHaveURL(/\/analysis/);
    expect(service.taken).toEqual([{ query: 'captures=0&captures=1&comparison=false', body: 'picked' }]);
  });

  test('what cannot be opened is said, and the page stays where it is', async ({ page }) => {
    const service = await open(page, undefined, '/analysis', null);

    await drop(page, [{ name: 'holiday.jpg', content: 'JFIF' }]);
    await expect(page.locator('cx-status-bar')).toContainText(/holiday\.jpg was not opened|1 problem/);
    await expect(page.getByRole('dialog')).toHaveCount(0);

    await drop(page, [{ name: 'a.json', content: '{}' }, { name: 'b.json', content: '{}' }]);
    expect(service.looked).toHaveLength(1);
    await expect(page).toHaveURL(/\/analysis/);
  });

  test('a file the user opens by a double click comes through the desktop host, one after the other', async ({ page }) => {
    let name: string | null = 'first.capframex';

    await page.exposeFunction('cxOpenedName', () => name);
    await page.addInitScript(() => {
      const host = window as unknown as { cxHost: object; cxOpenedName: () => Promise<string | null> };

      host.cxHost = { files: { opened: () => host.cxOpenedName() } };
    });
    await page.route(
      (url) => url.pathname === '/host/opened',
      (route) => {
        const content = name;

        name = null;

        return content === null || content.startsWith('gone') ? route.fulfill({ status: 404 }) : route.fulfill({ status: 200, contentType: 'application/octet-stream', body: content });
      },
    );

    const service = await open(page, undefined, '/analysis');
    const dialog = page.getByRole('dialog', { name: 'Two drivers' });

    // The one the window was started with.
    await expect(dialog).toBeVisible();
    expect(service.looked).toEqual(['first.capframex']);

    // Another one while this one is open: it waits, and is not forgotten.
    name = 'second.capframex';
    await page.evaluate(() => window.cxOpened?.());
    await expect.poll(() => name).toBeNull();
    expect(service.looked).toHaveLength(1);
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect.poll(() => service.looked).toEqual(['first.capframex', 'second.capframex']);
    await dialog.getByRole('button', { name: 'Cancel' }).click();

    name = 'gone.capframex';
    await page.evaluate(() => window.cxOpened?.());
    await expect(page.locator('cx-status-bar')).toContainText(/gone\.capframex was not opened|1 problem/);
    expect(service.looked).toHaveLength(2);
  });

  test('a comparison goes along with its captures', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await comparisonService(page, { desktop: { desktop: 'windows' } });
    const service = await answerShare(page);

    await page.goto('/comparison');
    await page.locator('cx-record-card').nth(0).locator('[data-check]').click();
    await page.locator('cx-record-card').nth(1).locator('[data-check]').click();
    await page.getByRole('button', { name: 'Export', exact: true }).click();
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: 'Share with its captures…' }).click()]);

    expect(download.suggestedFilename()).toBe('Für dich.capframex');
    const comparison = service.made[0]['comparison'] as { name: string; items: { recordId: string }[]; options: { tab: string } };
    expect(comparison.name).toBe('Cyberpunk 2077, 2 captures');
    expect(comparison.items.map((item) => item.recordId)).toEqual(['cmp-1', 'cmp-2']);
    expect(comparison.options.tab).toBe('bars');
  });

  for (const look of LOOKS) {
    test(`fits a small window (${nameOf(look)})`, async ({ page }, testInfo) => {
      await page.setViewportSize(NARROW);
      await open(page, stubOptionsOf(look));
      await page.locator('cx-record-card').nth(0).click({ button: 'right' });
      await page.getByRole('menuitem', { name: 'Share…' }).click();

      const share = await page.locator('cx-share-dialog .cx-dialog-actions').boundingBox();
      expect(share!.y + share!.height).toBeLessThanOrEqual(NARROW.height);
      await expectNoSidewaysScroll(page);
      await expectNoViolations(page, testInfo, `share-narrow-${look.desktop}-${look.theme}`);
      await picture(page, testInfo, `share-narrow-${look.desktop}-${look.theme}`);
      await page.getByRole('button', { name: 'Cancel' }).click();
      await page.locator('cx-record-library input[type=file]').setInputFiles({ name: 'x.capframex', mimeType: '', buffer: Buffer.from('x') });

      const actions = await page.locator('cx-shared-file-dialog .cx-dialog-actions').boundingBox();
      expect(actions!.y + actions!.height).toBeLessThanOrEqual(NARROW.height);
      await picture(page, testInfo, `share-narrow-open-${look.desktop}-${look.theme}`);
    });
  }
});
