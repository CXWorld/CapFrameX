import { TestBed } from '@angular/core/testing';

import { Logo } from './logo';

describe('Logo', () => {
  it('is an image named CapFrameX, drawn at the size asked for', async () => {
    const fixture = TestBed.createComponent(Logo);
    fixture.componentRef.setInput('size', 32);
    await fixture.whenStable();

    const svg: SVGElement = fixture.nativeElement.querySelector('svg');

    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('CapFrameX');
    expect(svg.getAttribute('width')).toBe('32');
  });

  it('keeps the brand colours whatever the theme', async () => {
    const fixture = TestBed.createComponent(Logo);
    await fixture.whenStable();

    const fills = Array.from<Element>(fixture.nativeElement.querySelectorAll('[fill], [stroke]')).map(
      (element) => element.getAttribute('fill') ?? element.getAttribute('stroke'),
    );

    expect(fills).toContain('#0271f9');
    expect(fills).toContain('#8ee53f');
  });
});
