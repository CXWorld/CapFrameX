import { Page } from '@playwright/test';

/** An update the stubbed service knows of. */
export const NEWER = {
  version: '2.1.0.3',
  beta: false,
  releasedAt: '2026-12-24T12:00:00+00:00',
  summary: 'CapFrameX 2.1 draws the overlay with RTSS as well.',
  highlights: ['RTSS is one more way for every overlay', 'A decimal comma is taken in every number field'],
  size: 178_300_000,
  older: false,
};

export const OLDER = { ...NEWER, version: '2.0.0.0', summary: null, highlights: [], older: true };
export const BETA = { ...NEWER, version: '2.2.0.1', beta: true };

export interface StubUpdates {
  /** What was asked for, as method, end of the path and version. */
  readonly asked: string[];

  /** Has the service say something new by itself. */
  say(now: object): Promise<void>;
}

/**
 * Answers what the page asks about updates. A download stays at 42 % until the test says more, by an event as the service sends it.
 *
 * Call after `stubService`; its event stream is replaced by one the test speaks through.
 */
export async function answerUpdates(page: Page, start: object = {}, refusal?: string): Promise<StubUpdates> {
  let now: Record<string, unknown> = {
    state: 'available', installed: '2.0.1.0', detail: null, release: NEWER, percent: null, checkedAt: '2026-12-26T09:30:00+00:00', releases: [BETA, NEWER, OLDER],
    serverReachable: true, ...start,
  };
  const asked: string[] = [];

  await page.addInitScript(() => {
    const listeners: [string, (event: MessageEvent) => void][] = [];

    // The page's stream, and a way for the test to send through it.
    class Stream extends EventTarget {
      onopen: (() => void) | null = null;
      onerror: (() => void) | null = null;

      constructor() {
        super();
        setTimeout(() => this.onopen?.());
      }

      override addEventListener(type: string, listener: EventListenerOrEventListenerObject | null): void {
        listeners.push([type, listener as (event: MessageEvent) => void]);
      }

      close(): void {
        listeners.length = 0;
      }
    }

    Object.assign(window, {
      EventSource: Stream,
      cxSend: (type: string, payload: unknown) => {
        const data = JSON.stringify({ type, version: 1, sequence: 1, timestamp: '2026-12-26T09:30:00Z', payload });

        listeners.filter(([name]) => name === type).forEach(([, listener]) => listener(new MessageEvent(type, { data })));
      },
    });
  });

  await page.route(/\/api\/updates(\/[a-z]+)?$/, (route) => {
    const request = route.request();
    const what = new URL(request.url()).pathname.replace('/api/updates', '');
    const json = (body: unknown, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });

    if (request.method() === 'GET') {
      return json(now);
    }

    const { version } = (request.postDataJSON() ?? {}) as { version?: string };
    asked.push([request.method(), what, version].filter(Boolean).join(' '));

    if (refusal && request.method() === 'POST') {
      return route.fulfill({ status: 409, contentType: 'application/problem+json', body: JSON.stringify({ title: 'The update is not installed.', detail: refusal }) });
    }

    const release = [BETA, NEWER, OLDER].find((one) => one.version === version) ?? now['release'];

    now = {
      ...now,
      ...(what === '/download'
        ? request.method() === 'DELETE' ? { state: 'available', percent: null } : { state: 'downloading', percent: 42, release }
        : what === '/install' ? { state: 'installing', release } : {}),
    };

    return json(now, 202);
  });

  return {
    asked,
    say: async (changes) => {
      now = { ...now, ...changes };
      await page.evaluate((payload) => (window as unknown as { cxSend(type: string, payload: unknown): void }).cxSend('updates.changed', payload), now);
    },
  };
}
