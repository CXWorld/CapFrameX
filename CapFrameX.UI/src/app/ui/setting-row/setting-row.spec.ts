import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { SettingRow } from './setting-row';

@Component({
  imports: [SettingRow],
  template: `
    <cx-setting-row name="Stuttering factor" [hint]="hint()">
      <input aria-label="Stuttering factor" value="2.5" />
    </cx-setting-row>
  `,
})
class Host {
  readonly hint = signal<string | undefined>('How far above its local average a frame counts as a stutter.');
}

describe('SettingRow', () => {
  it('names the setting, says what it does and holds its control', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    const row: HTMLElement = fixture.nativeElement.querySelector('cx-setting-row');

    expect(row.querySelector('.name')?.textContent).toBe('Stuttering factor');
    expect(row.querySelector('.hint')?.textContent).toContain('local average');
    expect(row.querySelector('.control input')).not.toBeNull();
  });

  it('leaves the hint out where there is none', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.hint.set(undefined);
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('.hint')).toBeNull();
  });
});
