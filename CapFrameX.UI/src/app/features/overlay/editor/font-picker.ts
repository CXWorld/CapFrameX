import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { OverlayFontDto } from '../../../data-access/overlay-editor-client';
import { ChoiceGroup, ListPicker } from './list-picker';

/** A font as the page writes with it. Linux draws the overlay's from its own files, which the page does not have. */
const styled = (name: string) => `"${name.replace(/["\\]/g, '')}", var(--cx-font)`;

/**
 * What is offered for a search: first the fonts that look alike on Windows and Linux, then the others of this PC. A name
 * nothing has can be taken all the same, for a design that is meant for another PC.
 */
export function fontsFor(fonts: readonly OverlayFontDto[], search: string): readonly ChoiceGroup[] {
  const text = search.trim();
  const words = text.toLowerCase().split(/\s+/);
  const found = fonts.filter(({ name }) => words.every((word) => name.toLowerCase().includes(word)));
  const choices = (some: readonly OverlayFontDto[]) => some.map(({ name }) => ({ key: name, name, font: styled(name) }));

  return [
    { title: 'Alike on Windows and Linux', choices: choices(found.filter(({ everywhere }) => everywhere)) },
    { title: 'Others of this PC', choices: choices(found.filter(({ everywhere }) => !everywhere)) },
    { title: 'Not on this PC', choices: text === '' || fonts.some(({ name }) => name.toLowerCase() === text.toLowerCase()) ? [] : [{ key: text, name: text }] },
  ].filter((group) => group.choices.length > 0);
}

/** Chooses the font of a design, from those the overlay draws on this PC. */
@Component({
  selector: 'cx-font-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ListPicker],
  template: `
    <cx-list-picker
      placeholder="Search fonts"
      label="Font"
      [current]="current()"
      [offer]="offer()"
      [waiting]="fonts() === null ? 'Asking for the fonts…' : null"
      (picked)="picked.emit($event!.name)"
    />
    @if (note(); as note) {
      <span class="note">{{ note }}</span>
    }
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }

    .note {
      display: block;
      margin-top: 3px;
      color: var(--cx-text-muted);
      font-size: 11px;
      line-height: 1.4;
    }
  `,
})
export class FontPicker {
  readonly font = input.required<string>();

  /** What there is; null while nobody has asked yet. */
  readonly fonts = input.required<readonly OverlayFontDto[] | null>();

  readonly picked = output<string>();

  protected readonly current = computed(() => ({ key: this.known()?.name ?? this.font(), name: this.font(), font: styled(this.font()) }));
  protected readonly offer = computed(() => {
    const fonts = this.fonts() ?? [];

    return (search: string) => (this.fonts() === null ? [] : fontsFor(fonts, search));
  });

  /** The renderer does not mind the case of a name. */
  private readonly known = computed(() => this.fonts()?.find(({ name }) => name.toLowerCase() === this.font().toLowerCase()));

  protected readonly note = computed(() =>
    this.fonts() === null || this.known()?.everywhere ? null : this.known() ? 'Where a PC does not have it, another font takes its place.' : 'This PC does not have it: another font takes its place.',
  );
}
