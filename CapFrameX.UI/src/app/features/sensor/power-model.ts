import { PowerCurveDto, PowerMeterDto } from '../../data-access/power';
import type { SensorChartLine } from './sensor-chart';

/** The three powers: colours as in the other charts of the view, which draw the card and the processor too. */
export const POWERS = [
  { key: 'gpu', label: 'GPU', color: '--cx-series-1' },
  { key: 'cpu', label: 'CPU', color: '--cx-series-3' },
  { key: 'system', label: 'System', color: '--cx-series-2' },
] as const;

/** One chart: a part, what was measured of it and what its own sensor said. */
export interface PowerCurveChart {
  readonly title: string;
  readonly times: readonly number[];
  readonly seconds: number;
  readonly lines: readonly SensorChartLine[];
}

/** The charts of a capture's curves: one for each part that was measured. */
export function powerCharts(curves: readonly PowerCurveDto[]): readonly PowerCurveChart[] {
  return POWERS.flatMap((power) => {
    const measured = curves.find((curve) => curve.key === power.key && curve.measured);

    if (!measured) {
      return [];
    }

    const sensor = curves.find((curve) => curve.key === power.key && !curve.measured);

    return [
      {
        title: `${power.label} power`,
        times: measured.times.map((time) => time * 1000),
        seconds: measured.times.at(-1) ?? 0,
        lines: [
          { label: 'Measured', color: power.color, values: measured.watts },
          ...(sensor ? [{ label: 'Sensor', color: '--cx-text-muted', values: atTimes(sensor, measured.times) }] : []),
        ],
      },
    ];
  });
}

/** A curve at the times of another one, on the straight line between its points; nothing before its first and after its last. */
export function atTimes(curve: PowerCurveDto, times: readonly number[]): readonly (number | null)[] {
  let next = 0;

  return times.map((time) => {
    while (next < curve.times.length && curve.times[next] < time) {
      next++;
    }

    if (next === curve.times.length || (next === 0 && curve.times[0] > time)) {
      return null;
    }

    if (curve.times[next] === time) {
      return curve.watts[next];
    }

    const share = (time - curve.times[next - 1]) / (curve.times[next] - curve.times[next - 1]);

    return curve.watts[next - 1] + share * (curve.watts[next] - curve.watts[next - 1]);
  });
}

/** The time the device knows that comes closest to the one wanted, as the service picks it. */
export function fittingSample(meter: PowerMeterDto, wanted: number | null | undefined): number {
  return wanted
    ? meter.sampleMs.reduce((best, known) => (Math.abs(known - wanted) < Math.abs(best - wanted) ? known : best), meter.sampleMs[0])
    : meter.defaultSampleMs;
}

/** A number with its unit, or a dash for one the device does not measure. */
export function powerNumber(value: number | null | undefined, digits: number, unit = ''): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '—' : `${value.toFixed(digits)}${unit ? ` ${unit}` : ''}`;
}
