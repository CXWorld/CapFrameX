import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { RecordLibraryStore } from '../../library/record-library-store';
import { PageHeader } from '../../ui/page-header/page-header';
import { ComparisonData } from './comparison-data';
import { SavedSets } from './saved-sets';

/**
 * The title of the comparison and what it holds.
 *
 * The title is the open set's name. The subheading says what the captures have in common, as the
 * mockup writes it: the game, how many captures, and the processors and graphics cards they were
 * taken on, each named once - and whether the comparison changed since its set was saved. Actions
 * for the comparison go into the content.
 */
@Component({
  selector: 'cx-comparison-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PageHeader],
  host: { class: 'cx-comparison-header' },
  template: `
    <cx-page-header [heading]="heading()">
      <p class="subheading" cxSubheading>
        <span>{{ facts() }}</span>
        @if (sets.modified()) {
          <span class="modified" title="Changed since it was saved"><i aria-hidden="true"></i>modified</span>
        }
        <ng-content select="[cxStatus]" />
      </p>

      <div class="actions">
        <ng-content />
      </div>
    </cx-page-header>
  `,
  styles: `
    :host {
      display: block;
      flex: none;
    }

    .subheading {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0 6px;
      min-height: 18px;
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .actions {
      display: flex;
      flex: none;
      gap: 6px;
    }

    .modified {
      display: inline-flex;
      align-items: center;
      gap: 5px;
    }

    .modified::before {
      content: '·';
    }

    .modified i {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: var(--cx-warn);
    }
  `,
})
export class ComparisonHeader {
  private readonly data = inject(ComparisonData);
  private readonly library = inject(RecordLibraryStore);
  protected readonly sets = inject(SavedSets);

  /** The title: the saved set's name where one is open, else what the view is. */
  protected readonly heading = computed(() => this.sets.open()?.name ?? 'Comparison');

  /** "Cyberpunk 2077 · 4 captures · Core Ultra 9 285K, Radeon RX 7900 XTX". */
  protected readonly facts = computed(() => {
    const entries = this.data.entries();

    if (entries.length === 0) {
      return this.library.empty() ? 'Several captures side by side' : 'Choose captures in the list to compare them.';
    }

    const games = new Set(entries.map((entry) => entry.game));
    const { cpus, gpus } = this.data.hardware();
    const hardware = [...cpus.slice(0, 2), ...gpus.slice(0, 2)];
    const more = cpus.length + gpus.length - hardware.length;

    return [
      games.size === 1 ? [...games][0] : `${games.size} games`,
      `${entries.length} ${entries.length === 1 ? 'capture' : 'captures'}`,
      hardware.length > 0 ? hardware.join(', ') + (more > 0 ? ` and ${more} more` : '') : null,
    ]
      .filter((part) => !!part)
      .join(' · ');
  });
}
