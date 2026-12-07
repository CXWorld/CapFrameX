import { ComponentFixture, TestBed } from '@angular/core/testing';

import { Ring, RingSegment } from './ring';

describe('Ring', () => {
  async function render(segments: RingSegment[]): Promise<ComponentFixture<Ring>> {
    const fixture = TestBed.createComponent(Ring);
    fixture.componentRef.setInput('segments', segments);
    fixture.componentRef.setInput('size', 100);
    fixture.componentRef.setInput('width', 10);
    await fixture.whenStable();

    return fixture;
  }

  /** The drawn parts: every circle but the track under them. */
  function parts(fixture: ComponentFixture<Ring>): SVGCircleElement[] {
    return [...fixture.nativeElement.querySelectorAll('circle:not(.track)')];
  }

  it('draws a part for every share there is, and none for a share of zero', async () => {
    const drawn = parts(
      await render([
        { percent: 99, color: 'green' },
        { percent: 0, color: 'red' },
        { percent: 1, color: 'orange' },
      ]),
    );

    expect(drawn.length).toBe(2);
  });

  it('starts each part where the one before it ended', async () => {
    const circumference = 2 * Math.PI * 45;
    const drawn = parts(
      await render([
        { percent: 50, color: 'green' },
        { percent: 25, color: 'red' },
      ]),
    );

    expect(Number(drawn[0].getAttribute('stroke-dashoffset'))).toBeCloseTo(0);
    expect(Number(drawn[1].getAttribute('stroke-dashoffset'))).toBeCloseTo(-circumference / 2);
    expect(parseFloat(drawn[1].getAttribute('stroke-dasharray') ?? '')).toBeCloseTo(circumference / 4);
  });

  it('draws a share as small as it is', async () => {
    // 0.2 % of stutter is 0.2 % of the ring. Rounding it up to something visible would show more
    // than was measured.
    const circumference = 2 * Math.PI * 45;
    const [, stutter] = parts(
      await render([
        { percent: 99.8, color: 'green' },
        { percent: 0.2, color: 'red' },
      ]),
    );

    expect(parseFloat(stutter.getAttribute('stroke-dasharray') ?? '')).toBeCloseTo(circumference * 0.002);
  });
});
