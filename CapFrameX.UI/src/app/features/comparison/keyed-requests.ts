import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injector, Signal, effect, inject, signal, untracked } from '@angular/core';
import { Observable, Subscription } from 'rxjs';

import { describeError } from '../../core/http/problem-details';

/** Where one request stands. */
export type Answer<T> =
  | { readonly state: 'loading' }
  | { readonly state: 'ready'; readonly value: T; readonly receivedAt: number }
  | { readonly state: 'failed'; readonly reason: string };

/**
 * The answers to a changing set of requests, one per address.
 *
 * A comparison asks the same thing of every chosen record - its detail, its analysis, its frames -
 * and the set of records changes one at a time. `httpResource` holds one request; this holds as
 * many as the addresses `wanted` names, asks for each one once, keeps its answer while it is still
 * wanted, and cancels and forgets what no longer is. Adding a fifth record asks for the fifth
 * record only.
 *
 * Addresses are strings for the reason `analysisUrl` gives in the analysis view: two equal strings
 * are the same request, two equal objects built afresh are not.
 *
 * Created in an injection context; everything still on its way is cancelled when that context is
 * destroyed, so a view that provides its loaders lets go of them with its route.
 */
export class KeyedRequests<T> {
  private readonly answersSignal = signal<ReadonlyMap<string, Answer<T>>>(new Map());
  private readonly pending = new Map<string, Subscription>();

  /** The answer to every address that is wanted, by address. */
  readonly answers: Signal<ReadonlyMap<string, Answer<T>>> = this.answersSignal.asReadonly();

  constructor(
    wanted: () => readonly string[],
    private readonly fetch: (address: string) => Observable<T>,
    injector: Injector = inject(Injector),
  ) {
    effect(
      () => {
        const addresses = wanted();

        untracked(() => this.sync(addresses));
      },
      { injector },
    );

    injector.get(DestroyRef).onDestroy(() => {
      for (const request of this.pending.values()) {
        request.unsubscribe();
      }

      this.pending.clear();
    });
  }

  /** The answer to one address, or nothing where it is not wanted. */
  get(address: string): Answer<T> | undefined {
    return this.answers().get(address);
  }

  /** Asks again for every address that is wanted and matches, keeping the old answer meanwhile. */
  reload(matches: (address: string) => boolean = () => true): void {
    for (const address of this.answersSignal().keys()) {
      if (matches(address)) {
        this.start(address, true);
      }
    }
  }

  private sync(addresses: readonly string[]): void {
    const wanted = new Set(addresses);
    const current = this.answersSignal();
    const next = new Map<string, Answer<T>>();
    let changed = false;

    for (const [address, answer] of current) {
      if (wanted.has(address)) {
        next.set(address, answer);
      } else {
        changed = true;
        this.pending.get(address)?.unsubscribe();
        this.pending.delete(address);
      }
    }

    const added = addresses.filter((address) => !next.has(address));

    for (const address of added) {
      next.set(address, { state: 'loading' });
      changed = true;
    }

    if (changed) {
      this.answersSignal.set(next);
    }

    for (const address of added) {
      this.start(address, false);
    }
  }

  private start(address: string, keepAnswer: boolean): void {
    this.pending.get(address)?.unsubscribe();

    if (!keepAnswer) {
      this.put(address, { state: 'loading' });
    }

    const request = this.fetch(address).subscribe({
      next: (value) => this.put(address, { state: 'ready', value, receivedAt: performance.now() }),
      error: (failure: unknown) => {
        this.pending.delete(address);
        this.put(address, { state: 'failed', reason: explain(failure) });
      },
      complete: () => this.pending.delete(address),
    });

    // A request that answered synchronously - a test's - is already done and must not stay listed.
    if (!request.closed) {
      this.pending.set(address, request);
    }
  }

  private put(address: string, answer: Answer<T>): void {
    // Only while the address is still wanted: an answer that arrives for one that was dropped
    // would bring it back.
    if (!this.answersSignal().has(address)) {
      return;
    }

    const next = new Map(this.answersSignal());

    next.set(address, answer);
    this.answersSignal.set(next);
  }
}

/** A failure in one sentence, the service's own words where it gave some. */
export function explain(failure: unknown): string {
  if (!(failure instanceof HttpErrorResponse)) {
    return 'Something went wrong.';
  }

  const described = describeError(failure);

  return described.detail ? `${described.title} ${described.detail}` : described.title;
}
