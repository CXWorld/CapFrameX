import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { Workspace } from './workspace';

@Component({
  imports: [Workspace],
  template: `<cx-workspace><h1>Analysis</h1><p>Frame times</p></cx-workspace>`,
})
class Host {}

describe('Workspace', () => {
  it('holds the view in the order it is given', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const workspace: HTMLElement = fixture.nativeElement.querySelector('cx-workspace');

    expect(workspace.classList).toContain('cx-workspace');
    expect(Array.from(workspace.children).map((child) => child.tagName)).toEqual(['H1', 'P']);
  });
});
