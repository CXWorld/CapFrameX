import { ChangeDetectionStrategy, Component, ElementRef, input, model, viewChild } from '@angular/core';

import { Icon } from '../icon/icon';

/**
 * The search box above a context list.
 *
 * Two-way by signal, and the debounce lives in the store rather than here: what counts as "the
 * user stopped typing" depends on what the search costs, and that is the store's business.
 */
@Component({
  selector: 'cx-search-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { class: 'cx-search-field' },
  template: `
    <cx-icon name="search" [size]="14" />
    <input
      #field
      type="search"
      [attr.placeholder]="placeholder()"
      [attr.aria-label]="placeholder()"
      [value]="value()"
      (input)="value.set($any($event.target).value)"
    />
  `,
  styles: `
    :host {
      position: relative;
      display: block;
      flex: none;
    }

    cx-icon {
      position: absolute;
      top: 50%;
      left: 9px;
      color: var(--cx-text-faint);
      pointer-events: none;
      transform: translateY(-50%);
    }

    /* Height, border and surface are the field tokens', through the rule for every input. */
    input {
      width: 100%;
      padding-left: 30px;
    }
  `,
})
export class SearchField {
  readonly value = model('');
  readonly placeholder = input('Search');

  private readonly field = viewChild.required<ElementRef<HTMLInputElement>>('field');

  /** Puts the cursor in the box; the shell binds this to the '/' key. */
  focus(): void {
    this.field().nativeElement.focus();
  }
}
