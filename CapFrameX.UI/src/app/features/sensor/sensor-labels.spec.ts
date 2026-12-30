import { Capabilities } from '../../core/service/capabilities';
import { SensorDeviceDto } from '../../data-access/sensor-contracts';
import { deviceMeta, externalSources, hardwareIcon, hardwareKind } from './sensor-labels';

function device(kind: string, logged: number, total: number): SensorDeviceDto {
  return {
    id: kind,
    name: kind,
    kind,
    sensors: Array.from({ length: total }, (_, index) => ({
      id: `${kind}-${index}`,
      name: `${index}`,
      type: 'load',
      unit: '%',
      metricKey: null,
      logged: index < logged,
      loggedByDefault: false,
    })),
  };
}

/** What the list and the compact picker say about hardware and the sources beside it. */
describe('sensor labels', () => {
  it('names a device by its kind, its sensors and how many are logged', () => {
    expect(deviceMeta(device('gpu', 6, 7))).toBe('GPU · 7 sensors · 6 logged');
    expect(deviceMeta(device('storage', 0, 1))).toBe('Storage · 1 sensor');
    expect(hardwareKind('toaster')).toBe('Other');
    expect(hardwareIcon('toaster')).toBe('box');
  });

  it("lists PMD and HWiNFO whatever the service says, with its reason where they are not available", () => {
    const capabilities = {
      known: () => true,
      available: (id: string) => id === 'telemetry.hwinfo',
      reason: (id: string) => (id === 'pmd' ? 'No device connected' : null),
    } as unknown as Capabilities;

    expect(externalSources(capabilities).map((source) => [source.name, source.available, source.note])).toEqual([
      ['PMD', false, 'No device connected'],
      ['HWiNFO', true, 'Connected'],
    ]);

    // One that can be measured with is not one that is connected.
    const all = { known: () => true, available: () => true, reason: () => null } as unknown as Capabilities;
    expect(externalSources(all)[0].note).toBe('In the tab Power (PMD)');
  });

  it('says nothing it does not know before the service answered', () => {
    const capabilities = { known: () => false, available: () => false, reason: () => null } as unknown as Capabilities;

    expect(externalSources(capabilities).every((source) => source.note === 'Asking the service…')).toBe(true);
  });
});
