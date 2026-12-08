import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { Chip } from './chip';

@Component({
  imports: [Chip],
  template: `<cx-chip>GeForce RTX 5090</cx-chip>`,
})
class Host {}

describe('Chip', () => {
  it('shows what it is given, as text a screen reader reads', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const chip: HTMLElement = fixture.nativeElement.querySelector('cx-chip');

    expect(chip.textContent).toBe('GeForce RTX 5090');
    expect(chip.classList).toContain('cx-chip');
  });
});
