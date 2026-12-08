import { Injectable, computed, effect, inject, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';

import { ComparisonState, ComparisonTab, isComparisonTab } from './comparison-state';

/**
 * Keeps the address bar and the comparison in step: which tab is open is in the URL
 * (`/comparison?tab=lshape`), so a reload or a link opens it, and the back button returns to the
 * tab before.
 *
 * The bars, where the view starts, leave the URL `/comparison`. The rail knows nothing of tabs: a
 * view entered through it without one opens the tab that was open when it was left, and the URL is
 * made to say so again.
 *
 * Provided by the comparison view, so it lives exactly as long as the route.
 */
@Injectable()
export class ComparisonNavigator {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly state = inject(ComparisonState);

  private readonly query = toSignal(this.route.queryParamMap);

  /** The tab the URL names, or the bars. */
  readonly tab = computed<ComparisonTab>(() => {
    const named = this.query()?.get('tab');

    return isComparisonTab(named) ? named : 'bars';
  });

  constructor() {
    let entering = true;

    effect(() => {
      const query = this.query();

      if (!query) {
        return;
      }

      const named = query.get('tab');

      untracked(() => {
        const entered = entering;

        entering = false;

        if (named === null && entered && this.state.tab() !== 'bars') {
          this.go({ tab: this.state.tab() }, true);

          return;
        }

        this.state.tab.set(this.tab());
      });
    });
  }

  /** Opens a tab. */
  show(tab: ComparisonTab): void {
    this.go({ tab: tab === 'bars' ? null : tab }, false);
  }

  private go(params: Record<string, string | null>, replaceUrl: boolean): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: params, queryParamsHandling: 'merge', replaceUrl });
  }
}
