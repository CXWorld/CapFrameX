import { AxisRange, roundRange } from './steady-range';

/** Width and height of a tile's sparkline drawing. */
export const SPARK_WIDTH = 160;
export const SPARK_HEIGHT = 22;

/**
 * What a sparkline's height stands for: a load is a share of the whole, a temperature reads against
 * the twenty degrees around it, everything else against zero. Scaled to its own highest and lowest
 * reading instead, a sparkline made a mountain range of one degree more or less, and every tile
 * told of the same unrest whatever its sensor did.
 */
export function sparkRange(type: string, minimum: number, maximum: number): AxisRange {
  switch (type.toLowerCase()) {
    case 'load':
      return [0, 100];
    case 'temperature':
      return roundRange(minimum, maximum, { minimumSpan: 20 });
    case 'power':
      return roundRange(minimum, maximum, { minimumSpan: 5, zeroBased: true });
    default:
      return roundRange(minimum, maximum, { minimumSpan: 1, zeroBased: true });
  }
}

/**
 * A tile's sparkline: the line, and the area under it. It lies on the window as the charts below it
 * do, the newest reading at the right edge and a short history starting part of the way along;
 * spread over the whole width, it would be pressed together a little more with every reading.
 */
export function sparkPaths(
  times: readonly number[],
  values: readonly (number | null)[],
  windowSeconds: number,
  rangeFor: (minimum: number, maximum: number) => AxisRange,
): { line: string; area: string } | null {
  const end = times.at(-1) ?? 0;
  const points = values
    .map((value, index) => ({ value, x: SPARK_WIDTH * (1 - (end - times[index]) / 1000 / windowSeconds) }))
    .filter((point): point is { value: number; x: number } => point.value !== null && point.x >= 0);

  if (points.length < 2) {
    return null;
  }

  const all = points.map((point) => point.value);
  const [low, high] = rangeFor(Math.min(...all), Math.max(...all));
  const y = (value: number) => {
    const share = Math.min(Math.max((value - low) / (high - low), 0), 1);

    return SPARK_HEIGHT - 2 - share * (SPARK_HEIGHT - 4);
  };
  const line = points.map((point, index) => `${index === 0 ? 'M' : 'L'}${point.x.toFixed(1)},${y(point.value).toFixed(1)}`).join(' ');
  const first = points[0].x.toFixed(1);
  const last = points[points.length - 1].x.toFixed(1);

  return { line, area: `${line} L${last},${SPARK_HEIGHT} L${first},${SPARK_HEIGHT} Z` };
}
