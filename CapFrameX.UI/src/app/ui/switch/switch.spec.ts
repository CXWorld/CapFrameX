import { ComponentFixture, TestBed } from '@angular/core/testing';

import { Switch } from './switch';

describe('Switch', () => {
  async function render(checked: boolean, disabled = false): Promise<ComponentFixture<Switch>> {
    const fixture = TestBed.createComponent(Switch);
    fixture.componentRef.setInput('label', 'Adapt to the desktop');
    fixture.componentRef.setInput('checked', checked);
    fixture.componentRef.setInput('disabled', disabled);
    await fixture.whenStable();

    return fixture;
  }

  function button(fixture: ComponentFixture<Switch>): HTMLButtonElement {
    return fixture.nativeElement.querySelector('button');
  }

  it('is a switch with a name and its state', async () => {
    const fixture = await render(true);

    expect(button(fixture).getAttribute('role')).toBe('switch');
    expect(button(fixture).getAttribute('aria-label')).toBe('Adapt to the desktop');
    expect(button(fixture).getAttribute('aria-checked')).toBe('true');
  });

  it('turns over when pressed and says so', async () => {
    const fixture = await render(false);
    const changes: boolean[] = [];
    fixture.componentInstance.checked.subscribe((value) => changes.push(value));

    button(fixture).click();
    await fixture.whenStable();

    expect(changes).toEqual([true]);
    expect(button(fixture).getAttribute('aria-checked')).toBe('true');
  });

  it('does nothing while it is disabled', async () => {
    const fixture = await render(false, true);

    expect(button(fixture).disabled).toBe(true);
  });
});
