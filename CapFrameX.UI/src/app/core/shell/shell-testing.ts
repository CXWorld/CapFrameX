import { signal } from '@angular/core';

import { CapabilityDto } from '../../data-access/contracts';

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
