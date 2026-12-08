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
