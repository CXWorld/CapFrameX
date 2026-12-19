import { Dialog } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, untracked, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';

import { AppMode } from '../../../core/shell/app-mode';
import { confirm } from '../../../ui/dialog/dialog';
import { Icon } from '../../../ui/icon/icon';
import { PageHeader } from '../../../ui/page-header/page-header';
import { Workspace } from '../../../ui/workspace/workspace';
import { OverlayStage } from '../overlay-stage';
import { OverlayEntry, OverlayStore } from '../overlay-store';
import { EditorInspector } from './editor-inspector';
import { OverlayEditorStore } from './editor-store';
import { PictureError, readPicture } from './picture';
import { Guest, TileLayer } from './tile-layer';
import { Carried } from './tile-palette';
import { TileSidebar } from './tile-sidebar';

/** A file that is brought, before anybody knows what is in it. */
const PICTURE: Guest = { tile: { kind: 'image' }, replaces: 'picture' };

/**
 * Edits one design of the user's: its tiles on the left, the design in the middle, the selected tile on the right.
 *
 * The picture is the overlay's own renderer's, so what is arranged here is what the game shows. Nothing reaches the
 * profile or the game before "Save". Leaving the page keeps the edits: the service holds them until they are saved or
 * discarded, and the overlay view says that there are some.
 */
@Component({
  selector: 'cx-overlay-editor-view',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EditorInspector, Icon, OverlayStage, PageHeader, RouterLink, TileLayer, TileSidebar, Workspace],
  providers: [OverlayEditorStore],
  host: {
    class: 'cx-overlay-editor-view',
    '(document:keydown)': 'key($event)',
    '(dragover)': 'over($event)',
    '(dragleave)': 'left($event)',
    '(drop)': 'dropped($event)',
  },
  template: `
    @if (editor.session() && !mode.compact()) {
      <cx-tile-sidebar (carried)="layer()?.carry(guest($event), $event.at)" (released)="layer()?.release(guest($event))" (abandoned)="layer()?.cancel()" />
    }

    <cx-workspace>
      <cx-page-header [heading]="entry().name">
        <p cxSubheading class="sub">
          <a routerLink="/overlay">Overlays</a>
          <span aria-hidden="true"> · </span>
          <span aria-live="polite">{{ editor.session()?.dirty ? 'Edits not saved yet' : 'No unsaved edits' }}</span>
        </p>
        @if (editor.session(); as session) {
          <div class="actions">
            <button type="button" class="cx-icon-button" aria-label="Undo" title="Undo (Ctrl+Z)" [disabled]="!session.canUndo" (click)="editor.undo()">
              <cx-icon name="arrow-back-up" [size]="17" />
            </button>
            <button type="button" class="cx-icon-button" aria-label="Redo" title="Redo (Ctrl+Y)" [disabled]="!session.canRedo" (click)="editor.redo()">
              <cx-icon name="arrow-forward-up" [size]="17" />
            </button>
            <button #closing type="button" class="cx-button" (click)="close(closing)">{{ session.dirty ? 'Discard…' : 'Close' }}</button>
            <button #saving type="button" class="cx-button primary" title="Save (Ctrl+S)" [disabled]="!session.dirty || editor.busy()" (click)="save(saving)">
              <cx-icon name="device-floppy" [size]="15" />
              Save
            </button>
          </div>
        }
      </cx-page-header>

      @if (editor.problem(); as problem) {
        <p class="problem" role="alert">{{ problem }}</p>
      }

      @if (mode.compact()) {
        <p class="note">This window is too small to edit a design. Switch to the full mode.</p>
      } @else if (editor.session(); as session) {
        <div class="grid">
          <cx-overlay-stage #stage [entry]="entry()" [zoomPercent]="100" [edited]="edited()">
            @if (stage.geometry(); as geometry) {
              <cx-tile-layer cxStageLayer [geometry]="geometry" />
            }
          </cx-overlay-stage>
          <cx-editor-inspector />
        </div>
      } @else if (editor.failure(); as failure) {
        <div class="note" role="alert">
          <p>{{ failure }}</p>
          <a class="cx-button" routerLink="/overlay">Back to the overlays</a>
        </div>
      } @else {
        <p class="note">Asking the service…</p>
      }
    </cx-workspace>
  `,
  styles: `
    :host {
      display: flex;
      flex: 1;
      min-width: 0;
    }

    .sub {
      margin-top: 1px;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
    }

    .sub a {
      color: var(--cx-text-accent);
    }

    .actions {
      display: flex;
      flex: none;
      align-items: center;
      gap: var(--cx-space-3);
    }

    .cx-icon-button:disabled {
      opacity: 0.4;
      cursor: default;
    }

    .problem {
      flex: none;
      padding: var(--cx-space-3) var(--cx-space-5);
      border-radius: var(--cx-radius);
      background: var(--cx-alert-bg);
      color: var(--cx-alert-text);
      font-size: var(--cx-text-12);
      line-height: 1.45;
    }

    .grid {
      display: grid;
      flex: 1 0 380px;
      grid-template-columns: minmax(0, 1fr) 276px;
      grid-template-rows: minmax(0, 1fr);
      gap: var(--cx-space-5);
      height: 0;
    }

    @container cx-workspace (max-width: 600px) {
      .grid {
        flex: none;
        grid-template-columns: minmax(0, 1fr);
        grid-template-rows: 420px auto;
        height: auto;
      }
    }

    .note {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: var(--cx-space-5);
      max-width: 460px;
      margin: auto;
      color: var(--cx-text-muted);
      font-size: var(--cx-text-12);
      line-height: 1.5;
      text-align: center;
    }

    .note a {
      text-decoration: none;
    }
  `,
})
export class OverlayEditorView {
  protected readonly editor = inject(OverlayEditorStore);
  protected readonly mode = inject(AppMode);
  private readonly overlays = inject(OverlayStore);
  private readonly dialog = inject(Dialog);
  private readonly router = inject(Router);

  protected readonly layer = viewChild(TileLayer);

  /** The profile, from the address. */
  readonly profileId = input.required<string>();

  /** The design in the list, which knows its name; until the list is there, only its id. */
  protected readonly entry = computed<OverlayEntry>(
    () => this.overlays.find(this.profileId()) ?? { id: this.profileId(), name: 'Overlay', shipped: false, revision: '', modifiedUtc: null },
  );

  protected readonly edited = computed(
    () => {
      const session = this.editor.session();

      return session && { id: session.id, revision: session.revision };
    },
    { equal: (a, b) => a?.id === b?.id && a?.revision === b?.revision },
  );

  constructor() {
    inject(DestroyRef).onDestroy(this.overlays.acquire());

    effect(() => {
      const profileId = this.profileId();

      untracked(() => void this.editor.open(profileId));
    });
  }

  protected async save(button?: HTMLElement): Promise<void> {
    if (await this.editor.save()) {
      return;
    }

    if (
      this.editor.conflict() &&
      (await confirm(this.dialog, {
        title: 'Write over the other change?',
        message: `"${this.entry().name}" was changed elsewhere since you opened it. Saving replaces it with the design you see here.`,
        confirm: 'Save anyway',
        danger: true,
        returnFocusTo: button,
      }))
    ) {
      await this.editor.save(true);
    }
  }

  protected guest({ item }: Carried): Guest {
    return { tile: item.tile, replaces: item.reading };
  }

  /** A file from another window is over the page. The browser would leave the page for it. */
  protected over(event: DragEvent): void {
    if (event.dataTransfer?.types.includes('Files')) {
      event.preventDefault();
      event.dataTransfer.dropEffect = this.layer()?.carry(PICTURE, event) ? 'copy' : 'none';
    }
  }

  protected left(event: DragEvent): void {
    if (event.relatedTarget === null) {
      this.layer()?.cancel();
    }
  }

  protected async dropped(event: DragEvent): Promise<void> {
    const files = event.dataTransfer?.files;

    if (!files?.length) {
      return;
    }

    event.preventDefault();

    if (files.length > 1) {
      this.layer()?.cancel();
      this.editor.problem.set('One picture at a time.');

      return;
    }

    try {
      await this.layer()?.release(
        PICTURE,
        readPicture(files[0]).then((dataUri) => ({ ...PICTURE.tile, dataUri })),
      );
    } catch (failure) {
      if (!(failure instanceof PictureError)) {
        throw failure;
      }

      this.editor.problem.set(failure.message);
    }
  }

  /** Leaves the editor for good; with unsaved edits it asks first. */
  protected async close(button: HTMLElement): Promise<void> {
    const sure =
      !this.editor.session()?.dirty ||
      (await confirm(this.dialog, {
        title: 'Discard the edits?',
        message: `"${this.entry().name}" goes back to what was saved last.`,
        confirm: 'Discard',
        danger: true,
        returnFocusTo: button,
      }));

    if (sure) {
      this.overlays.choose(this.profileId());
      await this.editor.discard();
      await this.router.navigateByUrl('/overlay');
    }
  }

  protected key(event: KeyboardEvent): void {
    // A dialog has the keys to itself, and a field its own undo.
    if (event.defaultPrevented || this.dialog.openDialogs.length > 0) {
      return;
    }

    const typing = (event.target as HTMLElement | null)?.matches?.('input[type=text], input[type=number], input[type=search], textarea, select') === true;

    if (event.key === 'Escape') {
      if (!this.layer()?.cancel() && !typing) {
        this.editor.leave();
      }
    } else if (event.ctrlKey && !event.altKey) {
      const command = { z: () => (event.shiftKey ? this.editor.redo() : this.editor.undo()), y: () => this.editor.redo(), s: () => this.save() }[event.key.toLowerCase()];

      if (command && (!typing || event.key.toLowerCase() === 's')) {
        event.preventDefault();
        void command();
      }
    }
  }
}
