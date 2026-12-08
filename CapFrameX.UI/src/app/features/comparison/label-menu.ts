import { CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger } from '@angular/cdk/menu';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { LABEL_CONTEXTS, LabelContext, contextName } from './comparison-labels';
import { ComparisonState } from './comparison-state';
import { TOOL_STYLES } from './tool-styles';

/**
 * What the captures are called: up to two facts about each, as 1.x's two label choices.
 *
 * One menu with both choices rather than two, because they are read together: "Comment, then
 * GPU" names a capture "8P + 16E · RTX 5090".
 */
@Component({
  selector: 'cx-label-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkMenu, CdkMenuGroup, CdkMenuItemRadio, CdkMenuTrigger, Icon],
  template: `
    <button type="button" class="tool" [cdkMenuTriggerFor]="menu" [attr.aria-label]="'Label: ' + summary() + ', choose what names the captures'">
      <cx-icon name="tag" [size]="14" />
      <span class="text">Label: {{ summary() }}</span>
      <cx-icon name="chevron-down" [size]="13" />
    </button>

    <ng-template #menu>
      <div class="cx-menu" cdkMenu>
        <div class="cx-menu-label">Name captures by</div>
        <div cdkMenuGroup>
          @for (option of firstOptions; track option.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="state.label().first === option.id"
              (cdkMenuItemTriggered)="setFirst(option.id)"
            >
              {{ option.label }}
            </button>
          }
        </div>
        <hr class="cx-menu-separator" />
        <div class="cx-menu-label">Then by</div>
        <div cdkMenuGroup>
          @for (option of options; track option.id) {
            <button
              type="button"
              class="cx-menu-item"
              cdkMenuItemRadio
              [cdkMenuItemChecked]="state.label().second === option.id"
              (cdkMenuItemTriggered)="setSecond(option.id)"
            >
              {{ option.label }}
            </button>
          }
        </div>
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
    `,
  ],
})
export class LabelMenu {
  protected readonly state = inject(ComparisonState);

  protected readonly options = LABEL_CONTEXTS;

  /** The first fact cannot be "None": a label of nothing is the date and time anyway. */
  protected readonly firstOptions = LABEL_CONTEXTS.filter((option) => option.id !== 'none');

  /** "Comment", "Comment, GPU". */
  protected readonly summary = computed(() => {
    const { first, second } = this.state.label();

    return second === 'none' || second === first ? contextName(first) : `${contextName(first)}, ${contextName(second)}`;
  });

  protected setFirst(context: LabelContext): void {
    this.state.label.update((label) => ({ ...label, first: context }));
  }

  protected setSecond(context: LabelContext): void {
    this.state.label.update((label) => ({ ...label, second: context }));
  }
}
