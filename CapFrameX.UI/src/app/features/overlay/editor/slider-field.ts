import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';

/**
 * A number that is set with a slider, and says itself while it is dragged. It is sent when the slider is let go; what is
 * not taken goes back.
 */
@Component({
  selector: 'cx-slider-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <label class="cx-field">
      <span>{{ label() }}: {{ told() }}</span>
      <!-- The value behind its limits: before them it would be kept within those of a slider without any. -->
      <input
        #slider
        type="range"
        [min]="minimum()"
        [max]="maximum()"
        [step]="step()"
        [value]="held() ?? value()"
        [disabled]="disabled()"
        (input)="held.set(slider.valueAsNumber)"
        (change)="release(slider.valueAsNumber)"
      />
    </label>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }

    span {
      font-variant-numeric: tabular-nums;
    }

    input {
      width: 100%;
      min-width: 0;
      box-sizing: border-box;
      padding: 0;
      accent-color: var(--cx-text-accent);
    }

    input:disabled {
      opacity: 0.55;
    }
  `,
})
export class SliderField {
  readonly label = input.required<string>();
  readonly value = input.required<number>();
  readonly minimum = input.required<number>();
  readonly maximum = input.required<number>();
  readonly step = input(1);

  /** What stands behind the number. */
  readonly unit = input('');
  readonly disabled = input(false);

  /** Takes another number; says whether it was taken. */
  readonly save = input.required<(value: number) => Promise<boolean>>();

  /** Where the slider is while it is held, and until its number was taken. */
  protected readonly held = signal<number | null>(null);
  protected readonly told = computed(() => `${Number((this.held() ?? this.value()).toFixed(2))}${this.unit()}`);

  protected async release(value: number): Promise<void> {
    await this.save()(value);
    this.held.set(null);
  }
}
