import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { PageHeader } from './page-header';

@Component({
  imports: [PageHeader],
  template: `
    <cx-page-header heading="Cyberpunk 2077" [subheading]="subheading()">
      <button type="button">Export</button>
    </cx-page-header>
  `,
})
class Host {
  readonly subheading = signal<string | undefined>('Analysis · 1 run');
}

describe('PageHeader', () => {
  it('is the page title, with its line below and the view actions beside it', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const header: HTMLElement = fixture.nativeElement.querySelector('cx-page-header');

    expect(header.querySelector('h1')?.textContent).toBe('Cyberpunk 2077');
    expect(header.querySelector('p')?.textContent).toBe('Analysis · 1 run');
    expect(header.querySelector('button')?.textContent).toBe('Export');
  });

  it('leaves the line out where there is none', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.subheading.set(undefined);
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('cx-page-header p')).toBeNull();
  });
});
