import { ChangeDetectionStrategy, Component, input, model } from '@angular/core';

/**
 * An on/off switch.
 *
 * A button with the switch role, so it is reachable and announced like one. The label is the
 * caller's: the text beside it names the setting, and `label` repeats that for a screen reader.
 *
 * The four looks differ in proportion and in what "off" looks like, which is more than a token
 * says: a filled track in the uniform look, Fluent's outlined track with a small knob, libadwaita's
 * wide one, Breeze's outlined track with an outlined knob.
 */
@Component({
  selector: 'cx-switch',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      role="switch"
      [class.on]="checked()"
      [attr.aria-checked]="checked()"
      [attr.aria-label]="label()"
      [disabled]="disabled()"
      (click)="checked.set(!checked())"
    >
      <span class="knob" aria-hidden="true"></span>
    </button>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
    }

    button {
      position: relative;
      width: 30px;
      height: 18px;
      padding: 0;
      border: 0;
      border-radius: var(--cx-radius-pill);
      background: var(--cx-line-strong);
      cursor: pointer;
    }

    button:disabled {
      cursor: default;
      opacity: 0.5;
    }

    .knob {
      position: absolute;
      top: 2px;
      left: 2px;
      width: 14px;
      height: 14px;
      border-radius: 50%;
      background: #ffffff;
      box-shadow: 0 1px 2px rgb(0 0 0 / 0.3);
    }

    button.on {
      background: var(--cx-accent);
    }

    button.on .knob {
      left: 14px;
    }

    /* Windows: an outlined track and a small knob; on, the track fills and the knob inverts. */
    :host-context([data-cx-skin='windows']) button {
      width: 38px;
      height: 20px;
      border: 1px solid var(--cx-text-muted);
      background: transparent;
    }

    :host-context([data-cx-skin='windows']) .knob {
      top: 3px;
      left: 3px;
      width: 12px;
      height: 12px;
      background: var(--cx-text-muted);
      box-shadow: none;
    }

    :host-context([data-cx-skin='windows']) button.on {
      border-color: var(--cx-text-accent);
      background: var(--cx-text-accent);
    }

    :host-context([data-cx-skin='windows']) button.on .knob {
      left: 21px;
      background: var(--cx-bg);
    }

    /* GNOME: libadwaita's wide switch. */
    :host-context([data-cx-skin='gnome']) button {
      width: 40px;
      height: 24px;
    }

    :host-context([data-cx-skin='gnome']) .knob {
      width: 20px;
      height: 20px;
    }

    :host-context([data-cx-skin='gnome']) button.on .knob {
      left: 18px;
    }

    /* KDE Plasma: Breeze - outlined track, outlined knob, both taking the accent when on. */
    :host-context([data-cx-skin='kde']) button {
      width: 34px;
      height: 18px;
      border: 1px solid var(--cx-line-strong);
      background: var(--cx-hover-strong);
    }

    :host-context([data-cx-skin='kde']) .knob {
      top: -1px;
      left: -1px;
      box-sizing: border-box;
      width: 18px;
      height: 18px;
      border: 1px solid var(--cx-text-faint);
      background: var(--cx-bg-raised);
      box-shadow: none;
    }

    :host-context([data-cx-skin='kde']) button.on {
      border-color: var(--cx-line-accent);
      background: var(--cx-bg-accent);
    }

    :host-context([data-cx-skin='kde']) button.on .knob {
      left: 15px;
      border-color: var(--cx-line-accent);
    }
  `,
})
export class Switch {
  /** Whether it is on. Two-way. */
  readonly checked = model(false);

  /** What it switches, for a screen reader. */
  readonly label = input.required<string>();

  readonly disabled = input(false);
}
