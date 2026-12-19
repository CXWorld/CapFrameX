import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';

import { GroupCommand, OverlayEditorTileDto, OverlaySourceDto, OverlaySourceGroupDto } from '../../../data-access/overlay-editor-client';
import { OverlayEditorStore } from './editor-store';
import { TypedValue } from '../typed-value';

/** A reading of a group as the list shows it. */
export interface MemberRow {
  readonly index: number;
  readonly label: string;
  readonly shown: boolean;

  /** What it is called on this PC, or what the design calls it. */
  readonly name: string;

  /** Whether this PC has it; not known yet counts as yes. */
  readonly available: boolean;
}

/** The readings of a group tile with what this PC knows of them. */
export function rowsOf(tile: OverlayEditorTileDto | null, sources: readonly OverlaySourceDto[] | null, groups: readonly OverlaySourceGroupDto[]): readonly MemberRow[] {
  const known = new Map([
    ...(sources ?? []).filter(({ available }) => available).map(({ key, name }) => [key, name] as const),
    ...groups.flatMap(({ members }) => members.map(({ key, name }) => [key, name] as const)),
  ]);

  return (tile?.group?.members ?? []).map(({ key, name, label, shown }, index) => ({
    index,
    label,
    shown,
    name: known.get(key) ?? name,
    available: sources === null || known.has(key),
  }));
}

/**
 * Which readings a group tile shows, and what it writes beside them.
 *
 * A shipped design has as many as the processor it was drawn for. The ones this PC has beyond them come in with "Add
 * missing ones"; those it does not have stay in the list, greyed.
 */
@Component({
  selector: 'cx-group-members',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TypedValue],
  host: { class: 'cx-group-members' },
  template: `
    <div class="buttons">
      <button type="button" class="cx-button" [disabled]="!store.canEdit() || all()" (click)="run('showGroupMembers')">Show all</button>
      <button type="button" class="cx-button" [disabled]="!store.canEdit()" title="Adds what this PC has of them and the tile not" (click)="refresh()">Add missing ones</button>
    </div>
    @if (note(); as note) {
      <p class="note" role="status">{{ note }}</p>
    }

    <ul aria-label="Readings of the tile">
      @for (row of rows(); track row.index) {
        <li [class.missing]="!row.available">
          <input
            type="checkbox"
            [checked]="row.shown"
            [disabled]="!store.canEdit()"
            [attr.aria-label]="'Show ' + row.name"
            [title]="row.available ? row.name : row.name + ': nothing on this PC reads it'"
            (change)="show(row, $any($event.target))"
          />
          <input
            #typed="cxTypedValue"
            type="text"
            maxlength="120"
            [cxTypedValue]="row.label"
            [placeholder]="row.name"
            [disabled]="!store.canEdit()"
            [attr.aria-label]="'Label of ' + row.name"
            [title]="row.name"
            (change)="write(row, $any($event.target).value, typed)"
            (keydown.enter)="$any($event.target).blur()"
          />
        </li>
      }
    </ul>

    <div class="buttons">
      <button type="button" class="cx-button" [disabled]="!store.canEdit()" title="Labels those that are shown 1, 2, 3" (click)="run('numberGroupMembers')">Number them</button>
      <button type="button" class="cx-button" [disabled]="!store.canEdit()" (click)="run('resetGroupMemberLabels')">Default labels</button>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: var(--cx-space-4);
    }

    ul {
      display: flex;
      flex-direction: column;
      gap: 3px;
      max-height: 260px;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      list-style: none;
      scrollbar-width: thin;
    }

    li {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-4);
    }

    input[type='checkbox'] {
      flex: none;
      width: 15px;
      height: 15px;
      margin: 0 0 0 2px;
      accent-color: var(--cx-text-accent);
    }

    input[type='text'] {
      flex: 1;
      min-width: 0;
      height: 26px;
      padding: 0 var(--cx-space-3);
      border: 1px solid var(--cx-field-border);
      border-bottom-color: var(--cx-field-edge);
      border-radius: var(--cx-field-radius);
      background: var(--cx-field-bg);
      color: var(--cx-text);
      font: inherit;
      font-size: var(--cx-text-12);
    }

    .missing input[type='text'] {
      color: var(--cx-text-faint);
    }

    input:disabled {
      opacity: 0.55;
    }

    .buttons {
      display: flex;
      gap: var(--cx-space-3);
    }

    .buttons .cx-button {
      flex: 1;
      justify-content: center;
      padding: 0 var(--cx-space-3);
      white-space: nowrap;
    }

    .note {
      color: var(--cx-text-muted);
      font-size: 11.5px;
      line-height: 1.45;
    }
  `,
})
export class GroupMembers {
  protected readonly store = inject(OverlayEditorStore);

  protected readonly rows = computed(() => rowsOf(this.store.selected(), this.store.sources(), this.store.groups()));
  protected readonly all = computed(() => this.rows().every(({ shown }) => shown));

  /** What came of looking for further readings, for the tile it was about. */
  private readonly looked = signal<{ readonly path: string; readonly text: string } | null>(null);
  protected readonly note = computed(() => (this.looked()?.path === this.store.selected()?.path ? this.looked()?.text : null));

  protected run(op: GroupCommand): Promise<boolean> {
    this.looked.set(null);

    return this.store.edit([{ op, path: this.store.selected()!.path }]);
  }

  protected async refresh(): Promise<void> {
    const before = this.rows().length;

    if (await this.run('refreshGroupMembers')) {
      const added = this.rows().length - before;

      this.looked.set({ path: this.store.selected()!.path, text: added === 0 ? 'It has all that this PC has of them.' : added === 1 ? 'One reading was added.' : `${added} readings were added.` });
    }
  }

  protected async show(row: MemberRow, box: HTMLInputElement): Promise<void> {
    if (!(await this.change({ index: row.index, shown: box.checked }))) {
      box.checked = this.rows()[row.index]?.shown ?? false;
    }
  }

  protected async write(row: MemberRow, label: string, typed: TypedValue): Promise<void> {
    if (!(await this.change({ index: row.index, label }))) {
      typed.again();
    }
  }

  private change(member: { readonly index: number; readonly shown?: boolean; readonly label?: string }): Promise<boolean> {
    return this.store.edit([{ op: 'updateGroupMembers', path: this.store.selected()!.path, members: [member] }]);
  }
}
