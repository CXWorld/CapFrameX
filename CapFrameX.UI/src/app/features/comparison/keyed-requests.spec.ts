import { HttpErrorResponse } from '@angular/common/http';
import { Injector, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';

import { KeyedRequests } from './keyed-requests';

describe('KeyedRequests', () => {
  let wanted: ReturnType<typeof signal<readonly string[]>>;
  let pending: Map<string, Subject<string>>;
  let asked: string[];
  let requests: KeyedRequests<string>;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });

    wanted = signal<readonly string[]>([]);
    pending = new Map();
    asked = [];
    requests = new KeyedRequests<string>(
      () => wanted(),
      (address) => {
        const answer = new Subject<string>();

        asked.push(address);
        pending.set(address, answer);

        return answer;
      },
      TestBed.inject(Injector),
    );
  });

  function answer(address: string, value: string): void {
    pending.get(address)!.next(value);
    pending.get(address)!.complete();
  }

  it('asks for each address once, and for an added one only', () => {
    wanted.set(['/a', '/b']);
    TestBed.tick();

    expect(asked).toEqual(['/a', '/b']);
    expect(requests.get('/a')).toEqual({ state: 'loading' });

    answer('/a', 'A');
    wanted.set(['/a', '/b', '/c']);
    TestBed.tick();

    expect(asked).toEqual(['/a', '/b', '/c']);
    expect(requests.get('/a')).toMatchObject({ state: 'ready', value: 'A' });
  });

  it('forgets an address that is no longer wanted, and ignores its late answer', () => {
    wanted.set(['/a', '/b']);
    TestBed.tick();

    const late = pending.get('/b')!;

    wanted.set(['/a']);
    TestBed.tick();

    expect(late.observed).toBe(false);
    late.next('B');

    expect(requests.get('/b')).toBeUndefined();
    expect([...requests.answers().keys()]).toEqual(['/a']);
  });

  it('says why a request failed, in the service words', () => {
    wanted.set(['/a']);
    TestBed.tick();

    pending.get('/a')!.error(
      new HttpErrorResponse({ status: 409, error: { title: 'The capture behind this record cannot be read.', detail: 'It was moved.' } }),
    );

    expect(requests.get('/a')).toEqual({ state: 'failed', reason: 'The capture behind this record cannot be read. It was moved.' });
  });

  it('keeps the answer it has while it asks again', () => {
    wanted.set(['/a']);
    TestBed.tick();
    answer('/a', 'A');

    requests.reload();

    expect(asked).toEqual(['/a', '/a']);
    expect(requests.get('/a')).toMatchObject({ state: 'ready', value: 'A' });

    answer('/a', 'A2');
    expect(requests.get('/a')).toMatchObject({ state: 'ready', value: 'A2' });
  });
});
