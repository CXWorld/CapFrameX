import {
  centredWindow,
  dragWindow,
  envelope,
  gripAt,
  minimumSpan,
  overviewCeiling,
  stepWindow,
} from './brush-geometry';
import { domainOf, normalizeWindow, sameWindow } from './chart-window';

const DOMAIN = { start: 0, end: 100 };

describe('the brush', () => {
  it('folds a curve into the lowest and highest value of each column', () => {
    const x = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
    const y = [5, 7, 6, 300, 6, 5, null, 8, 7, 6, 5];
    const { min, max } = envelope(x, y, DOMAIN, 5);

    expect(Array.from(max)).toEqual([7, 300, 6, 8, 7]);
    expect(Array.from(min)).toEqual([5, 6, 5, 8, 5]);
  });

  it('leaves a column without values empty rather than at zero', () => {
    const { max } = envelope([0, 100], [5, 6], DOMAIN, 4);

    expect(Number.isNaN(max[1])).toBe(true);
    expect(max[3]).toBe(6);
  });

  it('keeps one stall from flattening the rest of the overview', () => {
    const maxima = Float32Array.from([...Array(99).fill(7), 400]);

    expect(overviewCeiling(maxima)).toBeCloseTo(11.2, 5);
    expect(overviewCeiling(Float32Array.from([NaN, NaN]))).toBe(1);
  });

  it('takes hold of an edge, the inside or the outside', () => {
    expect(gripAt(101, 100, 300, 7)).toBe('start');
    expect(gripAt(296, 100, 300, 7)).toBe('end');
    expect(gripAt(200, 100, 300, 7)).toBe('move');
    expect(gripAt(50, 100, 300, 7)).toBe('new');
    // A narrow selection can still be moved from its middle.
    expect(gripAt(105, 100, 110, 7)).toBe('move');
  });

  it('moves a selection without changing its width, and stops at the ends', () => {
    expect(dragWindow('move', { start: 20, end: 40 }, 30, 45, DOMAIN, 1)).toEqual({ start: 35, end: 55 });
    expect(dragWindow('move', { start: 20, end: 40 }, 30, 200, DOMAIN, 1)).toEqual({ start: 80, end: 100 });
    expect(dragWindow('move', { start: 20, end: 40 }, 30, -50, DOMAIN, 1)).toEqual({ start: 0, end: 20 });
  });

  it('resizes from either edge, and never past the other one', () => {
    expect(dragWindow('start', { start: 20, end: 40 }, 20, 10, DOMAIN, 1)).toEqual({ start: 10, end: 40 });
    expect(dragWindow('start', { start: 20, end: 40 }, 20, 90, DOMAIN, 1)).toEqual({ start: 39, end: 40 });
    expect(dragWindow('end', { start: 20, end: 40 }, 40, 70, DOMAIN, 1)).toEqual({ start: 20, end: 70 });
    expect(dragWindow('end', { start: 20, end: 40 }, 40, -5, DOMAIN, 1)).toEqual({ start: 20, end: 21 });
  });

  it('draws a new selection either way, at least as wide as allowed', () => {
    expect(dragWindow('new', { start: 0, end: 100 }, 60, 30, DOMAIN, 1)).toEqual({ start: 30, end: 60 });
    expect(dragWindow('new', { start: 0, end: 100 }, 99.8, 99.9, DOMAIN, 1)).toEqual({ start: 99, end: 100 });
  });

  it('brings a clicked part into view at the same zoom', () => {
    expect(centredWindow({ start: 0, end: 20 }, 50, DOMAIN)).toEqual({ start: 40, end: 60 });
    expect(centredWindow({ start: 0, end: 20 }, 95, DOMAIN)).toEqual({ start: 80, end: 100 });
  });

  it('moves a grip by one step of the keyboard', () => {
    expect(stepWindow('end', { start: 20, end: 40 }, 2, DOMAIN, 1)).toEqual({ start: 20, end: 42 });
    expect(stepWindow('start', { start: 20, end: 40 }, -2, DOMAIN, 1)).toEqual({ start: 18, end: 40 });
    expect(stepWindow('move', { start: 20, end: 40 }, 2, DOMAIN, 1)).toEqual({ start: 22, end: 42 });
    expect(minimumSpan(DOMAIN)).toBe(0.2);
  });
});

describe('chart windows', () => {
  it('are the first and last value of the axis', () => {
    expect(domainOf([1, 2, 5])).toEqual({ start: 1, end: 5 });
    expect(domainOf([])).toBeNull();
    expect(domainOf([3, 3])).toBeNull();
  });

  it('call a window that shows everything nothing in particular', () => {
    expect(normalizeWindow({ start: -1, end: 101 }, DOMAIN)).toBeNull();
    expect(normalizeWindow({ start: 0, end: 100 }, DOMAIN)).toBeNull();
    expect(normalizeWindow({ start: 10, end: 120 }, DOMAIN)).toEqual({ start: 10, end: 100 });
  });

  it('compare to a millionth of their width', () => {
    expect(sameWindow({ start: 1, end: 2 }, { start: 1 + 1e-7, end: 2 })).toBe(true);
    expect(sameWindow({ start: 1, end: 2 }, { start: 1.001, end: 2 })).toBe(false);
    expect(sameWindow(null, null)).toBe(true);
  });
});
