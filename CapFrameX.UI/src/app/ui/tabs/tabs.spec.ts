import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { TabItem, Tabs } from './tabs';

@Component({
  imports: [Tabs],
  template: `<cx-tabs [tabs]="tabs" [selected]="selected()" label="Charts" (selectedChange)="selected.set($event)" />`,
})
class Host {
  readonly tabs: TabItem[] = [
    { id: 'frametimes', label: 'Frame times' },
    { id: 'fps', label: 'FPS' },
    { id: 'lshape', label: 'L-shape' },
  ];

  readonly selected = signal('frametimes');
}

describe('Tabs', () => {
  async function render() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const tabs = () => Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('[role="tab"]'));

    return { fixture, tabs };
  }

  it('is a named tab list with one stop in the tab order, at the selected tab', async () => {
    const { fixture, tabs } = await render();

    expect(fixture.nativeElement.querySelector('[role="tablist"]').getAttribute('aria-label')).toBe('Charts');
    expect(tabs().map((tab) => tab.getAttribute('aria-selected'))).toEqual(['true', 'false', 'false']);
    expect(tabs().map((tab) => tab.tabIndex)).toEqual([0, -1, -1]);
  });

  it('selects what is pressed', async () => {
    const { fixture, tabs } = await render();

    tabs()[1].click();
    await fixture.whenStable();

    expect(fixture.componentInstance.selected()).toBe('fps');
  });

  it('moves with the arrow keys, wrapping, and the keyboard goes with the selection', async () => {
    const { fixture, tabs } = await render();

    tabs()[0].focus();
    tabs()[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    await fixture.whenStable();

    expect(fixture.componentInstance.selected()).toBe('lshape');
    expect(document.activeElement).toBe(tabs()[2]);
  });
});
