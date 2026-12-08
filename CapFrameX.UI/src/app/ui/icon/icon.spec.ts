import { TestBed } from '@angular/core/testing';

import { Icon } from './icon';

describe('Icon', () => {
  it('draws the named symbol of the sprite at the size asked for', async () => {
    const fixture = TestBed.createComponent(Icon);
    fixture.componentRef.setInput('name', 'camera');
    fixture.componentRef.setInput('size', 20);
    await fixture.whenStable();

    const svg: SVGElement = fixture.nativeElement.querySelector('svg');

    expect(svg.querySelector('use')?.getAttribute('href')).toBe('icons.svg#camera');
    expect(svg.getAttribute('width')).toBe('20');
    expect(svg.getAttribute('height')).toBe('20');
  });

  it('is decoration: the text beside it names the thing', async () => {
    const fixture = TestBed.createComponent(Icon);
    fixture.componentRef.setInput('name', 'x');
    await fixture.whenStable();

    const svg: SVGElement = fixture.nativeElement.querySelector('svg');

    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('focusable')).toBe('false');
    expect(svg.getAttribute('width')).toBe('18');
  });
});
