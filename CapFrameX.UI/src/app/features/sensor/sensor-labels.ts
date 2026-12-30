import { Capabilities } from '../../core/service/capabilities';
import { SensorDeviceDto } from '../../data-access/sensor-contracts';
import { loggedCount } from './sensor-model';

/** The icon of each kind of hardware. */
const ICONS: Readonly<Record<string, string>> = {
  cpu: 'cpu',
  gpu: 'cpu-2',
  memory: 'server-2',
  storage: 'database',
  motherboard: 'circuit-cell',
  network: 'network',
  battery: 'battery-2',
  psu: 'plug',
};

/** What each kind of hardware is called. */
const KINDS: Readonly<Record<string, string>> = {
  cpu: 'CPU',
  gpu: 'GPU',
  memory: 'Memory',
  storage: 'Storage',
  motherboard: 'Mainboard',
  network: 'Network',
  battery: 'Battery',
  psu: 'Power supply',
};

/** The icon of a kind of hardware. */
export function hardwareIcon(kind: string): string {
  return ICONS[kind] ?? 'box';
}

/** What a kind of hardware is called. */
export function hardwareKind(kind: string): string {
  return KINDS[kind] ?? 'Other';
}

/** A device's line under its name: kind, how many sensors, how many of them are logged. */
export function deviceMeta(device: SensorDeviceDto): string {
  const logged = loggedCount(device);
  const parts = [hardwareKind(device.kind), `${device.sensors.length} sensor${device.sensors.length === 1 ? '' : 's'}`];

  if (logged > 0) {
    parts.push(`${logged} logged`);
  }

  return parts.join(' · ');
}

/** A source of readings beside the hardware, as the service reports it. */
export interface ExternalSource {
  readonly id: string;
  readonly name: string;
  readonly icon: string;
  readonly available: boolean;
  readonly note: string;
}

/**
 * PMD and HWiNFO, as the service's capabilities describe them. One this machine cannot offer is
 * listed all the same, with the service's reason (UI plan 6.3), so nothing differs between
 * platforms in silence.
 */
export function externalSources(capabilities: Capabilities): ExternalSource[] {
  return [
    // Whether one is connected shows when it is started, which is done in its tab.
    externalSource(capabilities, 'pmd', 'PMD', 'bolt', 'In the tab Power (PMD)'),
    externalSource(capabilities, 'telemetry.hwinfo', 'HWiNFO', 'plug', 'Connected'),
  ];
}

function externalSource(capabilities: Capabilities, id: string, name: string, icon: string, ready: string): ExternalSource {
  const available = capabilities.available(id);
  const note = available
    ? ready
    : capabilities.known()
      ? (capabilities.reason(id) ?? 'Not available')
      : 'Asking the service…';

  return { id, name, icon, available, note };
}
