import { Directive, ElementRef, effect, inject, input } from '@angular/core';

/**
 * What a field shows, except while somebody types in it.
 *
 * A field sends what it holds when it is left, and the answer brings the design as it is then. Who has gone back into the
 * field meanwhile would lose what they type if it were written over: the field would hold the old value again and have
 * nothing to send. For the same reason what is refused makes way for what the design has by then ({@link again}), not for
 * what it had when the field was left.
 */
@Directive({
  selector: 'input[cxTypedValue], textarea[cxTypedValue]',
  exportAs: 'cxTypedValue',
  host: {
    '(input)': 'typing = true',
    '(change)': 'typing = false',
    '(blur)': 'left()',
  },
})
export class TypedValue {
  readonly value = input.required<unknown>({ alias: 'cxTypedValue' });

  /** Whether there is something in the field that was neither sent nor put back yet. */
  protected typing = false;

  private readonly field = inject<ElementRef<HTMLInputElement | HTMLTextAreaElement>>(ElementRef).nativeElement;

  constructor() {
    effect(() => {
      this.value();
      this.again();
    });
  }

  /** Shows what there is, in place of something that was not taken. */
  again(): void {
    if (!this.typing) {
      this.field.value = String(this.value() ?? '');
    }
  }

  /** A field that holds again what it held when it was entered has no change to tell, but may have missed one. */
  protected left(): void {
    if (this.typing) {
      this.typing = false;
      this.again();
    }
  }
}
