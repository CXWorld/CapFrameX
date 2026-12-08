import { SensorDto, SensorsResponse } from '../../data-access/sensor-contracts';
import { CHARTED_METRICS, formatTile, formatValue, sensorFor, threadGroups, toCsv } from './sensor-model';

function sensor(id: string, extra: Partial<SensorDto> = {}): SensorDto {
  return { id, name: id, type: 'load', unit: '%', metricKey: null, logged: false, loggedByDefault: false, ...extra };
}

const CATALOG: SensorsResponse = {
  telemetry: { state: 'available' },
  lowLevel: { state: 'available' },
  source: null,
  pollingIntervalMs: 250,
  devices: [
    {
      id: 'cpu',
      name: 'Core Ultra 9 285K',
      kind: 'cpu',
      sensors: [
        sensor('total', { metricKey: 'cpu.load' }),
        sensor('e2', { coreType: 'E', core: 10 }),
        sensor('p1t2', { coreType: 'P', core: 1, thread: 2 }),
        sensor('p1t1', { coreType: 'P', core: 1, thread: 1 }),
        sensor('e1', { coreType: 'E', core: 9 }),
        sensor('clock', { type: 'clock', coreType: 'P', core: 1 }),
      ],
    },
    { id: 'gpu0', name: 'RTX 5090', kind: 'gpu', sensors: [sensor('t0', { type: 'temperature', unit: '°C', metricKey: 'gpu.temp' })] },
    { id: 'gpu1', name: 'Arc B580', kind: 'gpu', sensors: [sensor('t1', { type: 'temperature', unit: '°C', metricKey: 'gpu.temp' })] },
  ],
};

describe('sensor model', () => {
  it('finds a metric on the first device that serves it', () => {
    expect(sensorFor(CATALOG, 'gpu.temp')?.id).toBe('t0');
    expect(sensorFor(CATALOG, 'gpu.power')).toBeNull();
    expect(sensorFor(null, 'gpu.temp')).toBeNull();
  });

  it('groups the thread loads by core type, P before E, in core and thread order', () => {
    const groups = threadGroups(CATALOG);

    expect(groups.map((group) => group.label)).toEqual(['P cores', 'E cores']);
    expect(groups[0].sensors.map((item) => item.id)).toEqual(['p1t1', 'p1t2']);
    expect(groups[1].sensors.map((item) => item.id)).toEqual(['e1', 'e2']);
  });

  it('shows each kind of reading with the decimals of CapFrameX 1.x', () => {
    expect(formatValue(71.4, 'temperature')).toBe('71');
    expect(formatValue(412.27, 'power')).toBe('412.3');
    expect(formatValue(1.2345, 'voltage')).toBe('1.235');
    expect(formatValue(1640, 'fan')).toBe('1,640');
    expect(formatValue(null, 'fan')).toBe('—');
    expect(formatTile(412.27, 'power')).toBe('412');
    expect(formatTile(14.234, 'data')).toBe('14.2');
  });

  it('draws every metric a tile or a chart needs, once', () => {
    expect(CHARTED_METRICS).toContain('gpu.temp.hotspot');
    expect(new Set(CHARTED_METRICS).size).toBe(CHARTED_METRICS.length);
  });

  it('writes CSV a spreadsheet reads the same in every locale', () => {
    const csv = toCsv(
      [
        { device: 'GPU, the big one', sensor: sensor('t0', { name: 'GPU "Core"', type: 'temperature', unit: '°C', logged: true }), now: 71.25, statistics: { minimum: 68, average: 70.4444, maximum: 72 } },
        { device: 'CPU', sensor: sensor('x'), now: null, statistics: null },
      ],
      120,
    );

    expect(csv.split('\r\n')).toEqual([
      'Device,Sensor,Type,Unit,Now,Min (120 s),Avg (120 s),Max (120 s),Logged,Id',
      '"GPU, the big one","GPU ""Core""",temperature,°C,71.25,68,70.444,72,yes,t0',
      'CPU,x,load,%,,,,,no,x',
      '',
    ]);
  });
});
