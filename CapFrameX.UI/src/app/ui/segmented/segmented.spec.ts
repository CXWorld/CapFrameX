import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { Segmented, SegmentedOption } from './segmented';

@Component({
  imports: [Segmented],
  template: `<cx-segmented [options]="options" [selected]="selected()" label="Theme" (selectedChange)="selected.set($event)" />`,
})
class Host {
  readonly options: SegmentedOption[] = [
    { id: 'system', label: 'System' },
    { id: 'light', label: 'Light' },
    { id: 'dark', label: 'Dark' },
  ];

  readonly selected = signal('light');
}

describe('Segmented', () => {
  async function render() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const radios = () => Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('[role="radio"]'));

    return { fixture, radios };
  }

  it('is a named radio group with one stop in the tab order, at the chosen option', async () => {
    const { fixture, radios } = await render();

    expect(fixture.nativeElement.querySelector('[role="radiogroup"]').getAttribute('aria-label')).toBe('Theme');
    expect(radios().map((radio) => radio.getAttribute('aria-checked'))).toEqual(['false', 'true', 'false']);
    expect(radios().map((radio) => radio.tabIndex)).toEqual([-1, 0, -1]);
  });

  it('chooses what is pressed', async () => {
    const { fixture, radios } = await render();

    radios()[2].click();
    await fixture.whenStable();

    expect(fixture.componentInstance.selected()).toBe('dark');
  });

  it('moves with the arrow keys, wrapping, and the keyboard goes with the choice', async () => {
    const { fixture, radios } = await render();

    radios()[1].focus();
    radios()[1].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    await fixture.whenStable();

    expect(fixture.componentInstance.selected()).toBe('dark');
    expect(document.activeElement).toBe(radios()[2]);

    radios()[2].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    await fixture.whenStable();

    expect(fixture.componentInstance.selected()).toBe('system');
    expect(document.activeElement).toBe(radios()[0]);
  });
});
