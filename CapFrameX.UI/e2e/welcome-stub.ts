import { Page } from '@playwright/test';

import { StubOptions } from './stub-service';

/** The settings of a service that has never been asked anything, and what it was told since. */
export interface WelcomeFixture {
  settings: { welcome?: { answered: boolean }; window: { mode: string }; import: { offered: boolean } } & Record<string, unknown>;
  readonly patches: Record<string, unknown>[];

  /** Why it takes no change, while it does not. */
  refusal: { title: string; detail: string } | null;
}

export function welcomeFixture(answered: boolean | undefined = false): WelcomeFixture {
  return {
    settings: {
      ...(answered === undefined ? {} : { welcome: { answered } }),
      window: { mode: 'full' },
      import: { offered: answered === true },
    },
    patches: [],
    refusal: null,
  };
}

/** Answers the settings from the fixture, over those of `stubService`. Several pages may share one: the service is one. */
export async function stubWelcome(page: Page, fixture: WelcomeFixture, options: StubOptions = {}): Promise<void> {
  const others = {
    paths: { captureDirectory: 'C:\\Users\\Player\\Documents\\CapFrameX\\Captures' },
    appearance: { theme: options.theme ?? 'dark', adaptToDesktop: options.adaptToDesktop ?? true },
    analysis: { metrics: [], stutteringFactor: 2.5, stutteringThreshold: 25, outlierMethod: 'None', lShapeMetric: 'frametimes' },
  };

  await page.route('**/api/settings', async (route) => {
    if (route.request().method() === 'PATCH') {
      const patch = route.request().postDataJSON() as Record<string, Record<string, unknown>>;

      if (fixture.refusal) {
        await route.fulfill({
          status: 503,
          contentType: 'application/problem+json',
          body: JSON.stringify({ ...fixture.refusal, status: 503 }),
        });

        return;
      }

      fixture.patches.push(patch);

      for (const [section, values] of Object.entries(patch)) {
        fixture.settings[section] = { ...(fixture.settings[section] as object | undefined), ...values };
      }
    }

    await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ...others, ...fixture.settings }) });
  });
}
