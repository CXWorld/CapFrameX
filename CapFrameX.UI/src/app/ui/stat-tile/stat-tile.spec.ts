import { ComponentFixture, TestBed } from '@angular/core/testing';

import { StatTile } from './stat-tile';

describe('StatTile', () => {
  async function render(value: number | null | undefined, digits = 0, unit?: string): Promise<ComponentFixture<StatTile>> {
    const fixture = TestBed.createComponent(StatTile);
    fixture.componentRef.setInput('label', '1% low');
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('digits', digits);

    if (unit !== undefined) {
      fixture.componentRef.setInput('unit', unit);
    }

    await fixture.whenStable();

    return fixture;
  }

  it('shows the value with the decimals asked for and its unit', async () => {
    const fixture = await render(98.44, 1);
    const element: HTMLElement = fixture.nativeElement;

    expect(element.querySelector('.label')?.textContent).toBe('1% low');
    expect(element.querySelector('.value')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('98.4 fps');
  });

  it('takes another unit', async () => {
    const fixture = await render(32.6, 1, 'ms');

    expect(fixture.nativeElement.querySelector('.unit')?.textContent).toBe('ms');
  });

  it('shows a dash and no unit for a metric that was not measured, never a zero', async () => {
    for (const missing of [null, undefined]) {
      const fixture = await render(missing);
      const value: HTMLElement = fixture.nativeElement.querySelector('.value');

      expect(value.textContent?.trim()).toBe('—');
      expect(value.querySelector('.unit')).toBeNull();
    }
  });

  it('shows a measured zero as a zero', async () => {
    const fixture = await render(0);

    expect(fixture.nativeElement.querySelector('.value')?.textContent).toContain('0');
    expect(fixture.nativeElement.querySelector('.unit')).not.toBeNull();
  });
});
