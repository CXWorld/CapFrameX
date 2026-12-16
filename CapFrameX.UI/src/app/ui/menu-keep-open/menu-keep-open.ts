import { CdkMenuItem, CdkMenuTrigger } from '@angular/cdk/menu';
import { DestroyRef, Directive, ElementRef, inject } from '@angular/core';

/**
 * Keeps a menu open when one of its entries is clicked: `<button cdkMenuItemCheckbox cxMenuKeepOpen>`.
 *
 * The CDK closes the whole menu on every click, also on a checkbox entry, which is right for a
 * choice and wrong for a list of things to switch on and off - a picker of twenty columns would
 * open twenty times. Space already keeps it open (the CDK's own rule for selectable entries);
 * Enter still closes it, as a menu's Enter does.
 *
 * Where it belongs: on the entries of a list to tick, and on the radio entries of a menu that
 * holds more than one choice made together - what names a capture first and second, what a list
 * is sorted by and which way. A menu of a single choice closes with the choice and has none.
 *
 * The entry's click is taken before the CDK's listener sees it (a capture listener on the entry
 * itself runs first) and announced as the entry's `cdkMenuItemTriggered`, so the caller's handler
 * runs as it would; a checkbox entry's tick follows the caller's `cdkMenuItemChecked`.
 *
 * On an entry that opens a submenu it keeps that submenu open: the CDK opens it as soon as the
 * pointer enters the entry and toggles it on a click, so the click that follows the pointer closed
 * what the pointer had just opened. A click on a closed one still opens it.
 */
@Directive({ selector: '[cxMenuKeepOpen]' })
export class MenuKeepOpen {
  constructor() {
    const item = inject(CdkMenuItem);
    const submenu = inject(CdkMenuTrigger, { optional: true, self: true });
    const element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

    const click = (event: MouseEvent) => {
      if (item.disabled || (submenu && !submenu.isOpen())) {
        return;
      }

      if (submenu) {
        event.stopImmediatePropagation();
        return;
      }

      event.stopImmediatePropagation();
      event.preventDefault();
      item.triggered.emit();
    };

    element.addEventListener('click', click, { capture: true });
    inject(DestroyRef).onDestroy(() => element.removeEventListener('click', click, { capture: true }));
  }
}
