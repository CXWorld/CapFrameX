import { Component, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { SearchField } from './search-field';

@Component({
  imports: [SearchField],
  template: `<cx-search-field [(value)]="query" placeholder="Search captures" />`,
})
class Host {
  readonly query = signal('cyber');
  readonly field = viewChild.required(SearchField);
}

describe('SearchField', () => {
  it('is a search box named by its placeholder, showing the value it is bound to', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const input: HTMLInputElement = fixture.nativeElement.querySelector('input');

    expect(input.type).toBe('search');
    expect(input.getAttribute('aria-label')).toBe('Search captures');
    expect(input.value).toBe('cyber');
  });

  it('hands what is typed back', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const input: HTMLInputElement = fixture.nativeElement.querySelector('input');
    input.value = 'doom';
    input.dispatchEvent(new Event('input'));

    expect(fixture.componentInstance.query()).toBe('doom');
  });

  it('takes the keyboard when asked', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    fixture.componentInstance.field().focus();

    expect(document.activeElement).toBe(fixture.nativeElement.querySelector('input'));
  });
});
