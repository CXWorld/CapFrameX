import { MetricInfoDto } from '../../data-access/analysis-contracts';
import { metricShortName } from '../../data-access/capture-contracts';

/** A metric a picker offers. */
export interface MetricChoice {
  readonly key: string;
  readonly name: string;
}

/** The key that stands for "no metric here". */
export const NO_METRIC = 'none';

/**
 * The metrics a run can be measured by besides its average: what the second and the third metric of
 * the run history and of an aggregation choose from.
 *
 * CapFrameX 1.x's list without the average, which always stands first, and without the GPU-busy
 * metrics, which a run measured on frame times cannot give. A chosen metric the service did not
 * list - while the list is on its way, or from a newer service - is kept at the end, so a field
 * never shows something else than what is set.
 */
export function runMetricChoices(catalog: readonly MetricInfoDto[], chosen: readonly string[] = []): MetricChoice[] {
  const choices: MetricChoice[] = [
    { key: NO_METRIC, name: 'None' },
    ...catalog
      .filter((metric) => metric.source === 'frametimes' && metric.key !== 'average')
      .map((metric) => ({ key: metric.key, name: metric.name })),
  ];

  for (const key of chosen) {
    if (!choices.some((choice) => choice.key === key)) {
      choices.push({ key, name: metricShortName(key) });
    }
  }

  return choices;
}

/** What "second" and "third" stand for, by the names of the metrics chosen for them. */
export function relatedMetricChoices(second: string, third: string): { id: 'average' | 'second' | 'third'; label: string }[] {
  return [
    { id: 'average', label: 'Average' },
    { id: 'second', label: metricShortName(second) },
    { id: 'third', label: metricShortName(third) },
  ];
}
