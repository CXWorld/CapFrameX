import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { Icon } from '../../ui/icon/icon';
import { PageHeader } from '../../ui/page-header/page-header';
import { findSettingsPage } from './settings-pages';

/**
 * The title of a settings page, and its "Reset this page".
 *
 * Reset puts back what the service says a fresh installation has - it asks for its defaults
 * rather than keeping a copy here that would drift from them - so the button waits until the
 * service has said.
 */
@Component({
  selector: 'cx-settings-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, PageHeader],
  template: `
    <cx-page-header [heading]="page()?.label ?? ''" [subheading]="page()?.description">
      @if (resettable()) {
        <button
          type="button"
          class="cx-button ghost"
          [disabled]="!canReset()"
          [attr.title]="canReset() ? null : 'The service has not said what its defaults are.'"
          (click)="resetPage.emit()"
        >
          <cx-icon name="arrow-back-up" [size]="15" />
          Reset this page
        </button>
      }
    </cx-page-header>
  `,
})
export class SettingsPageHeader {
  /** Which page this is the title of. */
  readonly pageId = input.required<string>();

  /** Whether the page has anything to reset. */
  readonly resettable = input(true);

  /** Whether resetting can be done now. */
  readonly canReset = input(true);

  readonly resetPage = output<void>();

  protected readonly page = computed(() => findSettingsPage(this.pageId()));
}
