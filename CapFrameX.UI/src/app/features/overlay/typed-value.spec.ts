import { Component, provideZonelessChangeDetection, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { TypedValue } from './typed-value';

@Component({ imports: [TypedValue], template: `<input [cxTypedValue]="value()" />` })
class Host {
  readonly value = signal<unknown>(16);
  readonly typed = viewChild.required(TypedValue);
}

describe('a field somebody types in', () => {
  let host: Host;
  let field: HTMLInputElement;

  const type = (text: string) => {
    field.value = text;
    field.dispatchEvent(new Event('input'));
  };
  const answer = (value: unknown) => {
    host.value.set(value);
    TestBed.tick();
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });

    const fixture = TestBed.createComponent(Host);

    host = fixture.componentInstance;
    field = fixture.nativeElement.querySelector('input');
    TestBed.tick();
  });

  it('shows what the design has', () => {
    expect(field.value).toBe('16');
    answer(null);
    expect(field.value).toBe('');
  });

  it('keeps what is typed until it was sent', () => {
    type('9');
    answer(24);
    expect(field.value).toBe('9');

    // Sent, it follows the design again.
    field.dispatchEvent(new Event('change'));
    field.dispatchEvent(new Event('blur'));
    expect(field.value).toBe('9');
    answer(90);
    expect(field.value).toBe('90');
  });

  it('gives what is refused up for what there is by then', () => {
    type('900');
    field.dispatchEvent(new Event('change'));
    answer(24);
    type('901');
    field.dispatchEvent(new Event('change'));
    host.typed().again();
    expect(field.value).toBe('24');

    // Somebody who types again already is not disturbed.
    type('9');
    host.typed().again();
    expect(field.value).toBe('9');
  });

  it('shows what it missed when it is left without a change', () => {
    type('1');
    answer(24);
    type('16');
    field.dispatchEvent(new Event('blur'));
    expect(field.value).toBe('24');
  });
});
