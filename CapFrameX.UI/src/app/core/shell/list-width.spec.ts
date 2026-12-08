import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { ListWidth } from './list-width';

describe('ListWidth', () => {
  function create(): ListWidth {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });

    return TestBed.inject(ListWidth);
  }

  beforeEach(() => localStorage.clear());

  it('is the token width until the user drags it', () => {
    const list = create();

    expect(list.chosen()).toBeNull();
    expect(list.width()).toBe(list.standard);
  });

  it('holds a width within its limits and keeps it for the next start', () => {
    const list = create();

    list.set(1000);
    expect(list.width()).toBe(ListWidth.Maximum);

    list.set(10);
    expect(list.width()).toBe(ListWidth.Minimum);

    list.set(301.4);
    expect(list.width()).toBe(301);
    expect(localStorage.getItem(ListWidth.StorageKey)).toBe('301');
  });

  it('writes a drag down only when it ends', () => {
    const list = create();

    list.set(330, false);
    expect(localStorage.getItem(ListWidth.StorageKey)).toBeNull();

    list.remember();
    expect(localStorage.getItem(ListWidth.StorageKey)).toBe('330');
  });

  it('starts at the width it was left at, held within the limits', () => {
    localStorage.setItem(ListWidth.StorageKey, '9999');

    expect(create().width()).toBe(ListWidth.Maximum);
  });

  it('goes back to the token width and forgets the chosen one', () => {
    const list = create();

    list.set(350);
    list.reset();

    expect(list.chosen()).toBeNull();
    expect(localStorage.getItem(ListWidth.StorageKey)).toBeNull();
  });
});
