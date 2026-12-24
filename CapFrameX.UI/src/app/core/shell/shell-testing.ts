import { signal } from '@angular/core';

import { AppSettingsDto, AppSettingsPatch, CapabilityDto } from '../../data-access/contracts';

/**
 * A capabilities store that answers what a test says, without a service.
 *
 * For specs only: provide it as `Capabilities`. Nothing in the application imports this file, so
 * it is not part of any build but the tests'.
 */
export class FakeCapabilities {
  readonly known = signal(false);
  readonly all = signal<readonly CapabilityDto[]>([]);

  find(id: string): CapabilityDto | undefined {
    return this.all().find((capability) => capability.id === id);
  }

  available(id: string): boolean {
    return this.find(id)?.state === 'available';
  }

  reason(id: string): string | null {
    const capability = this.find(id);

    return capability && capability.state !== 'available' ? (capability.reason ?? null) : null;
  }

  refresh(): void {
    // Nothing to ask.
  }

  /** What the service would answer. */
  answer(capabilities: CapabilityDto[]): void {
    this.all.set(capabilities);
    this.known.set(true);
  }
}

/**
 * The settings as the service would hold them, without a service: provide it as `AppSettings`.
 *
 * Only what the shell reads - the settings and saving a patch - and every patch is kept, so a test
 * can say what would have been sent.
 */
export class FakeSettings {
  readonly settings = signal<AppSettingsDto | null>(null);
  readonly saving = signal(false);
  readonly loading = signal(false);
  readonly saved: AppSettingsPatch[] = [];

  async save(patch: AppSettingsPatch): Promise<void> {
    this.saved.push(patch);
  }

  /** What the service says the app mode is. */
  remember(mode: string, rememberPlacement?: boolean): void {
    this.settings.set({ window: { mode, rememberPlacement } } as AppSettingsDto);
  }
}
