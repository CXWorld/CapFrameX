import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  signal,
  viewChild,
} from '@angular/core';

/** The space kept between the last tab and the tools, in pixels. */
const GAP = 16;

/**
 * Whether the tools no longer fit beside the tabs.
 *
 * @param tabsEnd Where the last tab ends, from the row's left edge.
 * @param toolsWidth How wide the tools are; none are never in the way.
 * @param rowWidth How wide the row is.
 */
export function toolsCrowdTabs(tabsEnd: number, toolsWidth: number, rowWidth: number, gap = GAP): boolean {
  return toolsWidth > 0 && tabsEnd + gap + toolsWidth > rowWidth;
}

/**
 * A row of tabs with the tools of the open tab at its end.
 *
 * The tools sit over the line under the tabs, as the mockup draws them: `<cx-tabs>` as the content,
 * the tools in an element marked `cxTools`. Where the row is too narrow for both - a narrow window,
 * a wide list, a longer translation - the tools take a line of their own under the tabs instead of
 * lying over them, where a tab under a tool could not be clicked.
 *
 * Measured rather than set at a window width: what fits depends on the tabs, on the tools of the
 * tab that is open, on the skin's font and on how wide the user dragged the list.
 */
@Component({
  selector: 'cx-tab-row',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'cx-tab-row', '[class.stacked]': 'stacked()' },
  template: `
    <ng-content />
    <div class="tools">
      <div #fit class="fit"><ng-content select="[cxTools]" /></div>
    </div>
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      flex: none;
    }

    .tools {
      position: absolute;
      right: 0;
      bottom: 5px;
    }

    /* GNOME's tabs are pills without a line under them; the tools stand level with the pills. */
    :host-context([data-cx-skin='gnome']) .tools {
      bottom: 2px;
    }

    /* As wide as what it holds, whichever way the tools are placed: this is what is measured. */
    .fit {
      display: flex;
      align-items: center;
      width: max-content;
    }

    :host(.stacked) .tools {
      display: flex;
      position: static;
      justify-content: flex-end;
      margin-top: var(--cx-space-3);
    }
  `,
})
export class TabRow {
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly fit = viewChild.required<ElementRef<HTMLElement>>('fit');

  /** Whether the tools stand under the tabs. */
  protected readonly stacked = signal(false);

  constructor() {
    const destroyRef = inject(DestroyRef);

    afterNextRender(() => {
      // Without it - a test's document - the row stays as the mockup draws it.
      if (typeof ResizeObserver === 'undefined') {
        return;
      }

      let alive = true;

      // The row's width changes with the window and the list; the tools change with the open tab.
      const observer = new ResizeObserver(() => this.measure());

      observer.observe(this.element.nativeElement);
      observer.observe(this.fit().nativeElement);

      destroyRef.onDestroy(() => {
        alive = false;
        observer.disconnect();
      });

      // A font that arrives later makes the tabs wider without resizing the row.
      void document.fonts?.ready.then(() => {
        if (alive) {
          this.measure();
        }
      });
    });
  }

  private measure(): void {
    const row = this.element.nativeElement;
    const tabs = row.querySelectorAll<HTMLElement>('[role="tab"]');
    const last = tabs[tabs.length - 1];
    const tabsEnd = last ? last.getBoundingClientRect().right - row.getBoundingClientRect().left : 0;

    this.stacked.set(toolsCrowdTabs(tabsEnd, this.fit().nativeElement.offsetWidth, row.clientWidth));
  }
}
