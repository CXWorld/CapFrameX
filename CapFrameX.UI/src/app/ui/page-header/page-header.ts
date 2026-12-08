import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * The title row every workspace starts with. Actions for the view go into its content.
 *
 * A subheading with controls in it - a link that opens a menu - goes into the content as an
 * element marked `cxSubheading`, which takes the place of the plain `subheading` text.
 */
@Component({
  selector: 'cx-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-page-header' },
  template: `
    <div class="titles">
      <h1>{{ heading() }}</h1>
      @if (subheading()) {
        <p>{{ subheading() }}</p>
      }
      <ng-content select="[cxSubheading]" />
    </div>
    <ng-content />
  `,
  styles: `
    :host {
      display: flex;
      flex: none;
      align-items: center;
      justify-content: space-between;
      gap: var(--cx-space-5);
    }

    .titles {
      min-width: 0;
    }

    h1 {
      font-family: var(--cx-font-display);
      font-size: var(--cx-title-size);
      font-weight: var(--cx-title-weight);
      letter-spacing: -0.012em;
      line-height: 1.25;
    }

    p {
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }
  `,
})
export class PageHeader {
  readonly heading = input.required<string>();
  readonly subheading = input<string>();
}
