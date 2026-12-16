import { Injectable, computed, effect, inject, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';

import { AppSettings } from '../../core/settings/app-settings';
import { RecordLibraryStore } from '../../library/record-library-store';
import { ComparisonState, ComparisonTab, isComparisonTab } from './comparison-state';
import { SavedSets } from './saved-sets';

/**
 * Keeps the address bar and the comparison in step: which tab is open and which saved set
 * (`/comparison?set=…&tab=lshape`), so a reload or a link opens them, and the back button returns
 * to what was open before.
 *
 * The records of an unsaved comparison are not in the URL, on purpose. They are the record
 * library's selection, which the views that work on several records share - a URL of this view
 * that rewrote it would decide for the other two what is still open in this round - and what is
 * meant to outlast a reload or to be passed on is what was meant to be kept, which is a saved set.
 * Eight record ids would also make an address of three hundred characters.
 *
 * The bars, where the view starts, leave the tab out. The rail knows nothing of tabs or sets: a
 * view entered through it without either opens what was open when it was left, and the URL is made
 * to say so again. A set named by the URL is opened; its saved tab is opened with it unless the
 * URL names one.
 *
 * What was open when the application was closed is not in any URL. The service remembers that
 * set (`comparison.lastSetId` of the settings, written by `SavedSets`), and the first time the
 * view is opened in a run its id is put into the address, from where it opens like any other.
 *
 * Provided by the comparison view, so it lives exactly as long as the route.
 */
@Injectable()
export class ComparisonNavigator {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly state = inject(ComparisonState);
  private readonly sets = inject(SavedSets);
  private readonly settings = inject(AppSettings);

  /** This view's choice in the library: a restart's set is not opened over captures already chosen. */
  private readonly choice = inject(RecordLibraryStore).selection('comparison');

  /** The set from before a restart, while it is on its way into the address; see the constructor. */
  private restoring: string | null = null;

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
      const set = query.get('set');

      untracked(() => {
        const entered = entering;
        const open = this.state.openSet();

        entering = false;

        // Back from another view through the rail, which names neither.
        if (entered && named === null && set === null && (this.state.tab() !== 'bars' || open)) {
          this.go({ tab: this.state.tab() === 'bars' ? null : this.state.tab(), set: open?.id ?? null }, true);

          return;
        }

        this.state.tab.set(this.tab());

        if (set !== null && set !== open?.id) {
          // The set from before a restart was not asked for by hand: if it is gone, nothing is
          // said, and the service is told to forget it.
          const restored = set === this.restoring;

          this.restoring = null;

          void this.sets.openSet(set, restored).then((tab) => {
            if (tab === null) {
              // A set that cannot be opened - deleted, in another window - leaves the address.
              this.go({ set: null }, true);

              if (restored) {
                this.sets.forget();
              }
            } else if (named === null && tab !== 'bars') {
              this.go({ tab }, true);
            }
          });
        } else if (set === null && open && !entered) {
          // The back button, past the moment a set was opened.
          this.sets.close();
        }
      });
    });

    // After a restart, the set that was open last opens again (architecture plan, "Persistent
    // comparison sets"). Once per run of the application, the first time the view is opened with
    // the settings known, and only where nothing says otherwise: an address that names a set, a
    // set already open or captures already chosen all win over what was open yesterday.
    effect(() => {
      const settings = this.settings.settings();
      const query = this.query();

      if (!settings || !query || this.state.lastSetOffered) {
        return;
      }

      untracked(() => {
        const last = settings.comparison?.lastSetId ?? null;

        this.state.lastSetOffered = true;

        // What the service holds, so it is only told when that changes. What was noted while the
        // settings were on their way - a set opened, or let go - is newer than they are, and stays.
        if (this.state.rememberedSetId === undefined) {
          this.state.rememberedSetId = last;
        }

        if (last !== null && query.get('set') === null && this.state.openSet() === null && this.choice.ids().length === 0) {
          this.restoring = last;
          this.go({ set: last }, true);
        }
      });
    });
  }

  /** Opens a tab. */
  show(tab: ComparisonTab): void {
    this.go({ tab: tab === 'bars' ? null : tab }, false);
  }

  /** Opens a saved set, on the tab it was saved on. */
  openSet(id: string): void {
    this.go({ set: id, tab: null }, false);
  }

  /** Lets go of the open set; the comparison stays on screen. */
  closeSet(): void {
    this.sets.close();
    this.go({ set: null }, false);
  }

  /** Makes the URL name the set that is open now - after a save as, a deletion. */
  followOpenSet(): void {
    const open = this.state.openSet();

    if ((this.query()?.get('set') ?? null) !== (open?.id ?? null)) {
      this.go({ set: open?.id ?? null }, false);
    }
  }

  private go(params: Record<string, string | null>, replaceUrl: boolean): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: params, queryParamsHandling: 'merge', replaceUrl });
  }
}
