import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { TabRow, toolsCrowdTabs } from './tab-row';

@Component({
  imports: [TabRow],
  template: `
    <cx-tab-row>
      <div role="tablist"><button role="tab">Frame times</button></div>
      <span cxTools>Y: Full</span>
    </cx-tab-row>
  `,
})
class Host {}

describe('TabRow', () => {
  it('holds the tabs first and the tools in their place at the end', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const row: HTMLElement = fixture.nativeElement.querySelector('cx-tab-row');

    expect(row.firstElementChild?.getAttribute('role')).toBe('tablist');
    expect(row.querySelector('.tools [cxTools]')?.textContent).toBe('Y: Full');

    // Nothing measures in a test's document, so the row stays as the mockup draws it.
    expect(row.classList).not.toContain('stacked');
  });

  it('stacks the tools when they would lie over a tab', () => {
    // Tabs to 480, tools of 330: 826 with the space between them.
    expect(toolsCrowdTabs(480, 330, 904)).toBe(false);
    expect(toolsCrowdTabs(480, 330, 826)).toBe(false);
    expect(toolsCrowdTabs(480, 330, 825)).toBe(true);
    expect(toolsCrowdTabs(480, 330, 648)).toBe(true);
  });

  it('never stacks tools that are not there', () => {
    expect(toolsCrowdTabs(480, 0, 300)).toBe(false);
  });
});
