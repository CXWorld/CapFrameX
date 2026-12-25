import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { RUNTIME_CONFIG } from '../core/config/runtime-config';
import { RecordSummaryDto } from '../data-access/contracts';
import { NO_IMPORT } from './import-run';
import { RecordLibrary } from './record-library';
import { RecordLibraryStore } from './record-library-store';

/** jsdom has no EventSource, and the store opens the event stream when it is created. */
class FakeEventSource {
  close(): void {
    // Nothing to close.
  }
}

function records(count: number): RecordSummaryDto[] {
  return Array.from({ length: count }, (_, index) => ({
    id: `r${index}`,
    name: `record ${index}`,
    gameName: 'Doom',
    createdAt: '2026-12-08T10:00:00Z',
    durationSeconds: 60,
    runCount: 1,
    frameCount: 6000,
    sparkline: [],
    hasPcLatency: false,
    hasDisplayChange: false,
  }));
}

describe('RecordLibrary', () => {
  let fixture: ComponentFixture<RecordLibrary>;
  let store: RecordLibraryStore;
  let http: HttpTestingController;

  beforeEach(() => {
    (globalThis as { EventSource?: unknown }).EventSource = FakeEventSource;

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
      ],
    });

    store = TestBed.inject(RecordLibraryStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  /** The list, with six records of one day, choosing the way it is told to. */
  async function render(selection: 'single' | 'multiple', seriesColors = false): Promise<HTMLElement> {
    fixture = TestBed.createComponent(RecordLibrary);
    fixture.componentRef.setInput('selection', selection);
    fixture.componentRef.setInput('seriesColors', seriesColors);

    // A tick rather than waiting for stability: the import offer's question is pending until it is
    // answered below.
    await TestBed.tick();

    http.expectOne((request) => request.url === '/api/records').flush({ records: records(6), total: 6 });

    // The import offer asks what could be imported when the list appears, and whether an import runs; nothing and none, here.
    http.expectOne('/api/records/import/sources').flush({ sources: [], offered: true });
    http.expectOne('/api/records/import/run').flush(NO_IMPORT);
    await fixture.whenStable();

    return fixture.nativeElement as HTMLElement;
  }

  function card(element: HTMLElement, id: string): HTMLElement {
    return element.querySelector<HTMLElement>(`cx-record-card[data-record-id="${id}"]`)!;
  }

  async function click(target: Element, modifiers: MouseEventInit = {}): Promise<void> {
    target.dispatchEvent(new MouseEvent('click', { bubbles: true, ...modifiers }));
    await fixture.whenStable();
  }

  async function press(element: HTMLElement, key: string, modifiers: KeyboardEventInit = {}): Promise<void> {
    element
      .querySelector('[role="listbox"]')!
      .dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...modifiers }));
    await fixture.whenStable();
  }

  it('opens one record with a click where it selects one, and draws no boxes', async () => {
    const element = await render('single');

    await click(card(element, 'r2'));

    expect(store.selectedId()).toBe('r2');
    expect(store.selectedIds()).toEqual([]);
    expect(card(element, 'r2').getAttribute('aria-selected')).toBe('true');
    expect(element.querySelector('[data-check]')).toBeNull();
    expect(element.querySelector('[role="listbox"]')!.hasAttribute('aria-multiselectable')).toBe(false);
  });

  it('chooses with a click, Ctrl+click, the box and Shift+click where it selects several', async () => {
    const element = await render('multiple');
    const listbox = element.querySelector('[role="listbox"]')!;

    expect(listbox.getAttribute('aria-multiselectable')).toBe('true');

    await click(card(element, 'r1'));
    expect(store.selectedIds()).toEqual(['r1']);

    await click(card(element, 'r3'), { ctrlKey: true });
    expect(store.selectedIds()).toEqual(['r1', 'r3']);

    // The box takes a record out of the choice, or puts it in, without a modifier.
    await click(card(element, 'r1').querySelector('[data-check]')!);
    expect(store.selectedIds()).toEqual(['r3']);

    // A range starts at the record toggled last - also one just taken out, as a file manager has it.
    await click(card(element, 'r5'), { shiftKey: true });
    expect(store.selectedIds()).toEqual(['r1', 'r2', 'r3', 'r4', 'r5']);

    // A plain click starts over.
    await click(card(element, 'r0'));
    expect(store.selectedIds()).toEqual(['r0']);

    // Choosing is not opening: the open record stays what it was.
    expect(store.selectedId()).toBe('r0');
    await click(card(element, 'r2'));
    expect(store.selectedId()).toBe('r0');
  });

  it('marks the chosen cards, counts them in the heading and clears them from there', async () => {
    const element = await render('multiple');

    await click(card(element, 'r1'));
    await click(card(element, 'r4'), { ctrlKey: true });

    expect(card(element, 'r1').getAttribute('aria-selected')).toBe('true');
    expect(card(element, 'r2').getAttribute('aria-selected')).toBe('false');
    expect(element.querySelector('.count')!.textContent!.trim()).toBe('2 selected');
    expect(element.querySelector('footer')!.textContent!.trim()).toMatch(/^2 selected · 6 captures\s*Export 2…$/);

    await click(element.querySelector('button[aria-label="Clear the selection"]')!);

    expect(store.selectedIds()).toEqual([]);
    expect(element.querySelector('.count')!.textContent!.trim()).toBe('6');
    expect(element.querySelector('footer')!.textContent!.trim()).toMatch(/^6 captures\s*Export all…$/);
  });

  it('gives each chosen record its series colour, in the order they were chosen', async () => {
    const element = await render('multiple', true);

    await click(card(element, 'r4'));
    await click(card(element, 'r0'), { ctrlKey: true });

    expect(card(element, 'r4').style.getPropertyValue('--cx-record-color')).toBe('var(--cx-series-1)');
    expect(card(element, 'r0').style.getPropertyValue('--cx-record-color')).toBe('var(--cx-series-2)');
    expect(card(element, 'r1').style.getPropertyValue('--cx-record-color')).toBe('');
  });

  it('chooses from the keyboard: Space adds the record under the cursor, Shift and an arrow a range', async () => {
    const element = await render('multiple');
    const listbox = element.querySelector<HTMLElement>('[role="listbox"]')!;

    listbox.dispatchEvent(new FocusEvent('focus'));
    await fixture.whenStable();

    // The cursor starts on the open record, the first.
    await press(element, ' ');
    expect(store.selectedIds()).toEqual(['r0']);

    await press(element, 'ArrowDown');
    await press(element, 'ArrowDown');
    await press(element, ' ');
    expect(store.selectedIds()).toEqual(['r0', 'r2']);

    // From the last record chosen to where the cursor lands.
    await press(element, 'ArrowDown', { shiftKey: true });
    await press(element, 'ArrowDown', { shiftKey: true });
    expect(store.selectedIds()).toEqual(['r2', 'r3', 'r4']);
    expect(listbox.getAttribute('aria-activedescendant')).toBe('cx-record-r4');
  });
});
