import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { RUNTIME_CONFIG } from '../config/runtime-config';
import { BridgeEvent, BridgeEvents } from './bridge-events';

/** An event stream that delivers like a browser's: a named event to the listeners of its name only. */
class NamedEventSource {
  static last: NamedEventSource | null = null;

  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent<string>) => void) | null = null;
  onerror: (() => void) | null = null;

  private readonly listeners = new Map<string, ((event: MessageEvent<string>) => void)[]>();

  constructor() {
    NamedEventSource.last = this;
  }

  addEventListener(type: string, listener: (event: MessageEvent<string>) => void): void {
    this.listeners.set(type, [...(this.listeners.get(type) ?? []), listener]);
  }

  close(): void {
    // Nothing to close.
  }

  /** What the service sends: `event: <type>` and the envelope. */
  deliver(type: string, payload: unknown): void {
    const event = new MessageEvent<string>(type, { data: JSON.stringify({ type, version: 1, sequence: 1, timestamp: '', payload }) });

    if (type === 'message') {
      this.onmessage?.(event);
    }

    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }
}

describe('BridgeEvents', () => {
  beforeEach(() => {
    (globalThis as { EventSource?: unknown }).EventSource = NamedEventSource;

    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        { provide: RUNTIME_CONFIG, useValue: { apiBaseUrl: 'http://127.0.0.1:17337', token: 't' } },
      ],
    });
  });

  afterEach(() => TestBed.resetTestingModule());

  it('hands on the events the service names, which onmessage never sees', () => {
    const bridge = TestBed.inject(BridgeEvents);
    const received: BridgeEvent[] = [];

    bridge.events.subscribe((event) => received.push(event));
    bridge.connect();

    NamedEventSource.last!.deliver('sensors.snapshot', { values: [] });
    NamedEventSource.last!.deliver('records.changed', {});

    expect(received.map((event) => event.type)).toEqual(['sensors.snapshot', 'records.changed']);
  });
});
