import { CdkMenu, CdkMenuItem, CdkMenuItemCheckbox, CdkMenuTrigger } from '@angular/cdk/menu';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { MenuKeepOpen } from './menu-keep-open';

@Component({
  imports: [CdkMenu, CdkMenuItem, CdkMenuItemCheckbox, CdkMenuTrigger, MenuKeepOpen],
  template: `
    <button type="button" class="trigger" [cdkMenuTriggerFor]="menu">Columns</button>
    <ng-template #menu>
      <div class="cx-menu" cdkMenu>
        <button
          type="button"
          class="kept"
          cdkMenuItemCheckbox
          cxMenuKeepOpen
          [cdkMenuItemChecked]="shown()"
          (cdkMenuItemTriggered)="shown.set(!shown())"
        >
          Average
        </button>
        <button type="button" class="plain" cdkMenuItem (cdkMenuItemTriggered)="pressed.set(pressed() + 1)">Reset</button>
        <button type="button" class="group" cdkMenuItem cxMenuKeepOpen [cdkMenuTriggerFor]="submenu">Sensors</button>
      </div>
    </ng-template>
    <ng-template #submenu>
      <div class="cx-menu" cdkMenu>
        <button type="button" class="inner" cdkMenuItem>GPU load</button>
      </div>
    </ng-template>
  `,
})
class Host {
  readonly shown = signal(false);
  readonly pressed = signal(0);
}

describe('MenuKeepOpen', () => {
  async function open() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    fixture.nativeElement.querySelector('.trigger').click();
    await fixture.whenStable();

    const item = (selector: string) => document.querySelector<HTMLButtonElement>(selector);

    return { fixture, item };
  }

  afterEach(() => document.querySelectorAll('.cdk-overlay-container').forEach((container) => (container.innerHTML = '')));

  it('switches the entry and leaves the menu open on a click', async () => {
    const { fixture, item } = await open();

    item('.kept')!.click();
    await fixture.whenStable();

    expect(fixture.componentInstance.shown()).toBe(true);
    expect(item('.kept')).not.toBeNull();
    expect(item('.kept')!.getAttribute('aria-checked')).toBe('true');

    item('.kept')!.click();
    await fixture.whenStable();

    expect(fixture.componentInstance.shown()).toBe(false);
    expect(item('.kept')!.getAttribute('aria-checked')).toBe('false');
  });

  it('opens a submenu on a click and leaves it open on the next, which the CDK would close', async () => {
    const { fixture, item } = await open();

    item('.group')!.click();
    await fixture.whenStable();
    expect(item('.inner')).not.toBeNull();

    item('.group')!.click();
    await fixture.whenStable();
    expect(item('.inner')).not.toBeNull();
  });

  it('leaves the other entries to close the menu as before', async () => {
    const { fixture, item } = await open();

    item('.plain')!.click();
    await fixture.whenStable();

    expect(fixture.componentInstance.pressed()).toBe(1);
    expect(item('.kept')).toBeNull();
  });
});
