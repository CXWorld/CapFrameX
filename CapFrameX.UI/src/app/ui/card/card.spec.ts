import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { Card } from './card';

@Component({
  imports: [Card],
  template: `<cx-card heading="Frame pacing"><p class="inside">98.6 % smooth</p></cx-card>`,
})
class Host {}

describe('Card', () => {
  it('puts its heading over what it is given', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const card: HTMLElement = fixture.nativeElement.querySelector('cx-card');

    expect(card.querySelector('h4')?.textContent?.trim()).toBe('Frame pacing');
    expect(card.querySelector('.inside')?.textContent).toBe('98.6 % smooth');
    // The heading comes first, so a screen reader meets it before the content.
    expect(card.firstElementChild?.tagName).toBe('H4');
  });
});
