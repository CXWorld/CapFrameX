import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { ComparisonData } from './comparison-data';
import { ComparisonState } from './comparison-state';
import { TOOL_STYLES } from './tool-styles';

/**
 * What the comparison is made of: the times between two presents, or between two changes of the picture on the display, which is
 * 1.x's "Use display change metrics". The two part where a frame is made without being shown, or shown at another pace: with frame
 * generation above all.
 *
 * One choice for every capture and every tab. Where a capture has no display times, presents count for all of them, and the button
 * says so instead of showing a choice that is not in effect.
 */
@Component({
  selector: 'cx-samples-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  template: `
    <button type="button" class="tool" [cdkMenuTriggerFor]="menu" [class.fallback]="fallback()" [attr.title]="fallback()">
      @if (fallback()) {
        <cx-icon name="alert-triangle" [size]="14" />
      }
      <span class="text">Source: {{ data.samples() === 'presents' ? 'presents' : 'display changes' }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>

    <ng-template #menu>
      <div class="cx-menu samples" cdkMenu>
        <div class="cx-menu-label">Compute from the times between</div>
        <div cdkMenuGroup>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="state.samples() === 'presents'"
            (cdkMenuItemTriggered)="state.samples.set('presents')"
          >
            Presents
          </button>
          <button
            type="button"
            class="cx-menu-item"
            cdkMenuItemRadio
            [cdkMenuItemChecked]="state.samples() === 'displaychange'"
            (cdkMenuItemTriggered)="state.samples.set('displaychange')"
          >
            Display changes
          </button>
        </div>
        <div class="cx-menu-label note">{{ fallback() ?? 'The average frame rate is always that of the presents.' }}</div>
      </div>
    </ng-template>
  `,
  styles: [
    TOOL_STYLES,
    `
      :host {
        display: inline-flex;
        min-width: 0;
      }

      .fallback cx-icon:first-child {
        color: var(--cx-warn);
      }

      .note {
        max-width: 240px;
        white-space: normal;
      }
    `,
  ],
})
export class SamplesMenu {
  protected readonly data = inject(ComparisonData);
  protected readonly state = inject(ComparisonState);

  /** Why presents count although display changes are wanted, if so. */
  protected readonly fallback = computed(() => {
    const without = this.data.withoutDisplayTimes();

    if (this.state.samples() === 'presents' || without.length === 0) {
      return null;
    }

    const name = this.data.entries().find((entry) => entry.id === without[0].id)?.name ?? without[0].name;

    return `${without.length === 1 ? `${name} has` : `${without.length} captures have`} no display times, so presents count for all.`;
  });
}
