import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';

import { Capabilities } from '../service/capabilities';
import { AppSettings } from '../settings/app-settings';
import { Rail } from './rail';
import { FakeCapabilities, FakeSettings } from './shell-testing';

describe('Rail', () => {
  let capabilities: FakeCapabilities;
  let fixture: ComponentFixture<Rail>;

  beforeEach(async () => {
    capabilities = new FakeCapabilities();

    TestBed.configureTestingModule({
      imports: [Rail],
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([{ path: '**', children: [] }]),
        { provide: Capabilities, useValue: capabilities },
        { provide: AppSettings, useValue: new FakeSettings() },
      ],
    });

    // The mode switch at the rail's foot is deferred, which needs the components compiled first.
    await TestBed.compileComponents();
    await TestBed.inject(Router).navigateByUrl('/analysis');
    fixture = TestBed.createComponent(Rail);
    await fixture.whenStable();
  });

  function link(label: string): HTMLAnchorElement {
    return fixture.nativeElement.querySelector(`a[aria-label="${label}"]`);
  }

  it('is one stop in the tab order, at the open view', () => {
    const stops = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('a')).filter(
      (candidate) => candidate.tabIndex === 0,
    );

    expect(stops).toEqual([link('Analysis')]);
    expect(link('Analysis').getAttribute('aria-current')).toBe('page');
  });

  it('keeps an entry it cannot open in reach, and says why', async () => {
    capabilities.answer([
      { id: 'capture', name: 'Capture', state: 'unavailable', scope: 'service', reason: 'PresentMon is missing.' },
    ]);
    await fixture.whenStable();

    const capture = link('Capture');
    const description = fixture.nativeElement.querySelector(`#${capture.getAttribute('aria-describedby')}`);

    expect(capture.hasAttribute('href')).toBe(false);
    expect(capture.getAttribute('aria-disabled')).toBe('true');
    expect(capture.getAttribute('role')).toBe('link');
    expect(capture.title).toBe('Capture: PresentMon is missing.');
    expect(description.textContent.trim()).toBe('PresentMon is missing.');

    // Analysis needs no capability, and says its shortcut instead.
    expect(link('Analysis').getAttribute('href')).toBe('/analysis');
    expect(link('Analysis').title).toBe('Analysis (Ctrl+2)');
    expect(link('Analysis').getAttribute('aria-keyshortcuts')).toBe('Control+2');
  });

  it('moves with the arrow keys, wrapping, across both groups', async () => {
    const press = (key: string) =>
      (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true }));

    link('Analysis').focus();
    press('ArrowUp');
    expect(document.activeElement).toBe(link('Capture'));

    press('ArrowUp');
    expect(document.activeElement).toBe(link('Settings'));

    press('ArrowDown');
    expect(document.activeElement).toBe(link('Capture'));

    press('End');
    expect(document.activeElement).toBe(link('Settings'));

    press('Home');
    expect(document.activeElement).toBe(link('Capture'));

    // The tab stop follows the keyboard, so Tab back into the rail lands where it left.
    await fixture.whenStable();
    expect(link('Capture').tabIndex).toBe(0);
    expect(link('Analysis').tabIndex).toBe(-1);
  });
});
