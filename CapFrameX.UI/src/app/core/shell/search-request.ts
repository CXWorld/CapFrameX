import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';

/**
 * A request to search the captures, from wherever the user is.
 *
 * The search box belongs to the record library, the field in the header and `Ctrl K` belong to the
 * shell. This is what connects them without either knowing the other: the shell asks, the library
 * notices that the count moved and puts the cursor in its box.
 */
@Injectable({ providedIn: 'root' })
export class SearchRequest {
  private readonly router = inject(Router);

  /** How many times a search was asked for. Only a change means something. */
  readonly count = signal(0);

  /** Opens the view that holds the captures and asks it to take the keyboard. */
  ask(): void {
    void this.router.navigateByUrl('/analysis').then(() => this.count.update((count) => count + 1));
  }
}
