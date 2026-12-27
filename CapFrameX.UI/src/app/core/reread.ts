import { Resource, Signal, effect, signal, untracked } from '@angular/core';

/** What can be read again: every `httpResource`. */
type Rereadable = Pick<Resource<unknown>, 'isLoading'> & { reload(): boolean };

/**
 * Answers a function that reads a resource again: at once, or as soon as the answer it waits for is
 * there.
 *
 * `reload` alone is not enough for something that is announced. A resource takes no second request
 * while one is on its way, and that one may have been answered before the change: of two changes
 * that come close together, the last one would never be shown.
 *
 * `held` is for a resource that is also set from elsewhere, with what the service answered to a
 * change of ours. Setting it throws away the request that is on its way, so nothing is read until
 * that is done.
 *
 * Called where an injector is at hand, as `effect` is.
 */
export function rereader(resource: Rereadable, held: Signal<boolean> = signal(false)): () => void {
  const outdated = signal(false);

  const reread = (): void =>
    untracked(() => outdated.set(held() || (!resource.reload() && resource.isLoading())));

  effect(() => {
    if (outdated() && !held() && !resource.isLoading()) {
      reread();
    }
  });

  return reread;
}
