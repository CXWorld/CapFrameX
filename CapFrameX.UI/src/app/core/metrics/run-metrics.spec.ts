import { MetricInfoDto } from '../../data-access/analysis-contracts';
import { relatedMetricChoices, runMetricChoices } from './run-metrics';

function metric(key: string, name: string, source = 'frametimes'): MetricInfoDto {
  return { key, name, label: name, description: name, source };
}

const CATALOG = [
  metric('average', 'Average'),
  metric('p1', 'P1'),
  metric('onePercentLowAverage', '1% low'),
  metric('gpuActiveAverage', 'GPU active', 'gpuActive'),
];

describe('runMetricChoices', () => {
  it('offers none first, then the frame time metrics without the average', () => {
    expect(runMetricChoices(CATALOG)).toEqual([
      { key: 'none', name: 'None' },
      { key: 'p1', name: 'P1' },
      { key: 'onePercentLowAverage', name: '1% low' },
    ]);
  });

  it('keeps a chosen metric the service did not list, under its short name', () => {
    expect(runMetricChoices([], ['p0dot2', 'none'])).toEqual([
      { key: 'none', name: 'None' },
      { key: 'p0dot2', name: 'P0.2' },
    ]);
  });

  it('lists a chosen metric once', () => {
    expect(runMetricChoices(CATALOG, ['p1', 'p1']).filter((choice) => choice.key === 'p1')).toHaveLength(1);
  });
});

describe('relatedMetricChoices', () => {
  it('names the second and the third by the metrics chosen for them', () => {
    expect(relatedMetricChoices('p1', 'p0dot2')).toEqual([
      { id: 'average', label: 'Average' },
      { id: 'second', label: 'P1' },
      { id: 'third', label: 'P0.2' },
    ]);
  });
});
