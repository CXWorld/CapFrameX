import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, firstValueFrom } from 'rxjs';

import { BridgeConnection, BridgeEvents } from '../../../core/bridge/bridge-events';
import {
  OverlayEditOperation,
  OverlayEditorChangedDto,
  OverlayEditorClient,
  OverlayEditorDto,
  OverlaySnapDto,
  OverlayFontDto,
  OverlayNewTileDto,
  OverlaySnapRequest,
  OverlaySourceDto,
  OverlaySourceGroupDto,
} from '../../../data-access/overlay-editor-client';
import { reasonOf } from '../overlay-store';
import { firstLevel, parentOf, tileAt, tilesOf, wayTo } from './tiles';

/**
 * A design being edited, as the page sees it.
 *
 * The service has the design and the rules; the page has the selection and the level being edited - the design's own
 * tiles, or those of a container that was entered. Edits go out one after the other, each on the revision the one
 * before it left, so a key held down is not a race against itself.
 *
 * Provided by the editor's view. The session outlives it: leaving the view keeps unsaved edits in the service, and
 * coming back finds them.
 */
@Injectable()
export class OverlayEditorStore {
  private readonly client = inject(OverlayEditorClient);
  private readonly bridge = inject(BridgeEvents);

  /** The design; null until it is open. */
  readonly session = signal<OverlayEditorDto | null>(null);

  /** Why there is none. */
  readonly failure = signal<string | null>(null);

  /** Why the last edit was refused, until the next one. */
  readonly problem = signal<string | null>(null);

  /** Whether the service saves or was asked for something that takes the place of an edit. */
  readonly busy = signal(false);

  /** Whether the profile was changed elsewhere, so that saving has to be told to write over it. */
  readonly conflict = signal(false);

  /** What a tile can read; null until the service has found this PC's sensors. */
  readonly sources = signal<readonly OverlaySourceDto[] | null>(null);

  /** The groups of readings this PC has. */
  readonly groups = signal<readonly OverlaySourceGroupDto[]>([]);

  /** The fonts a design can name; null until the service has said so. */
  readonly fonts = signal<readonly OverlayFontDto[] | null>(null);

  /** What the inspector shows: the fields of the selected tile, or those of the design. */
  readonly inspected = signal<'tile' | 'design'>('tile');

  /** The container whose tiles are edited; empty for the design's own. */
  readonly level = signal('');

  /** The tile whose fields are shown. */
  private readonly chosen = signal<string | null>(null);

  /** What was selected beside it, as it was then. */
  private readonly chosenToo = signal<readonly string[]>([]);

  /** Whether a container scales what it holds. Like the next one a choice of the editor and not of the design, as in 1.x. */
  readonly scaleContents = signal(true);

  /** Whether other tiles catch one that is moved. */
  readonly snapToTiles = signal(true);

  readonly document = computed(() => this.session()?.document ?? null);

  /** The tiles of the level being edited, the first one drawn first. */
  readonly tiles = computed(() => tilesOf(this.session()?.tiles ?? [], this.level()));

  readonly selected = computed(() => tileAt(this.session()?.tiles ?? [], this.chosen()));

  /** All selected tiles, in the order they are drawn. */
  readonly selection = computed(() => this.tiles().filter(({ path }) => path === this.chosen() || this.chosenToo().includes(path)));
  readonly several = computed(() => this.selection().length > 1);

  /** Their paths for an edit: the tile whose fields are shown comes last, and stays it. */
  readonly paths = computed(() => {
    const chosen = this.chosen();
    const others = this.selection()
      .map(({ path }) => path)
      .filter((path) => path !== chosen);

    return chosen === null ? others : [...others, chosen];
  });

  /** The level around this one a tile in the hand is over, and would go to; null while it is over none. */
  readonly levelBelow = signal<string | null>(null);

  /** The containers that were entered, the outermost first. */
  readonly way = computed(() => wayTo(this.session()?.tiles ?? [], this.level()));

  /** Whether a container around the level is locked, and its tiles with it. */
  readonly levelLocked = computed(() => this.way().some((container) => container.locked));

  /** Whether the selected tile can be moved and changed. */
  readonly canEdit = computed(() => {
    const tile = this.selected();

    return tile !== null && !tile.locked && !this.levelLocked();
  });

  /** Whether that is so for all that are selected. */
  readonly canEditAll = computed(() => this.canEdit() && this.selection().every(({ locked }) => !locked));

  private profileId: string | null = null;
  private connection: BridgeConnection | null = null;

  /** The last edit on its way; the next one waits for it. */
  private queue: Promise<unknown> = Promise.resolve();

  constructor() {
    this.bridge.connect();
    this.bridge.events.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((event) => {
      if (event.type === 'overlay.editorChanged') {
        this.follow(event.payload as OverlayEditorChangedDto);
      }
    });

    // Events sent while the stream was down are lost, and the service may be another one without the session.
    effect(() => {
      const connection = this.bridge.connection();

      untracked(() => {
        const returned = connection === 'open' && this.connection !== null && this.connection !== 'open';

        this.connection = connection;

        if (returned && this.profileId !== null) {
          void this.rejoin();
        }
      });
    });
  }

  /** Opens a profile, or joins the session that has it open. */
  async open(profileId: string): Promise<void> {
    this.profileId = profileId;
    this.failure.set(null);

    try {
      const session = await firstValueFrom(this.client.open(profileId));

      if (this.profileId === profileId) {
        this.take(session);
        this.enter(firstLevel(session.tiles));
        this.look();
      }
    } catch (failure) {
      this.session.set(null);
      this.failure.set(sentence(failure));
    }
  }

  select(path: string): void {
    if (tileAt(this.session()?.tiles ?? [], path)) {
      this.level.set(parentOf(path));
      this.choose(path);
      this.inspected.set('tile');
    }
  }

  /** Adds a tile of the level to the selection, or takes it out; one stays. */
  toggle(path: string): void {
    const selected = this.paths();

    this.inspected.set('tile');

    if (!selected.includes(path)) {
      if (this.tiles().some((tile) => tile.path === path)) {
        this.choose(path, [...selected, path]);
      }
    } else if (selected.length > 1) {
      const left = selected.filter((other) => other !== path);

      this.choose(left.at(-1)!, left);
    }
  }

  private choose(path: string | null, all: readonly string[] = []): void {
    this.chosen.set(path);
    this.chosenToo.set(all);
  }

  /** Edits the tiles of a container; of the design with an empty path. */
  enter(path: string): void {
    const tiles = this.session()?.tiles ?? [];

    if (path === '' || tileAt(tiles, path)?.kind === 'container') {
      this.level.set(path);
      this.choose(tilesOf(tiles, path)[0]?.path ?? null);
    }
  }

  /** Goes back to the level around, with the container selected that was left. */
  leave(): void {
    const level = this.level();

    if (level !== '') {
      this.select(level);
    }
  }

  /**
   * Edits the design.
   *
   * @param operations All of them are done, or none.
   * @param continues Whether it is one step to take back with the edit before it.
   * @returns Whether the design took it.
   */
  edit(operations: readonly OverlayEditOperation[], continues = false): Promise<boolean> {
    const level = this.level();

    // Who went to another level meanwhile stays there.
    return this.ask(
      (id, revision) => this.client.edit(id, revision, operations, continues),
      (session) => (this.level() === level ? this.adopt(session) : this.take(session)),
    );
  }

  /** What an edit of a tile's size says where a container is not to scale what it holds. */
  keeping(path: string): { readonly keepContents?: true } {
    return !this.scaleContents() && tileAt(this.session()?.tiles ?? [], path)?.kind === 'container' ? { keepContents: true } : {};
  }

  /** Adds a tile to the level being edited, at the first free place. */
  add(tile: OverlayNewTileDto): Promise<boolean> {
    this.inspected.set('tile');

    return this.edit([{ op: 'addTile', path: this.level(), tile }]);
  }

  undo(): Promise<boolean> {
    return this.session()?.canUndo ? this.ask((id, revision) => this.client.undo(id, revision)) : Promise.resolve(false);
  }

  redo(): Promise<boolean> {
    return this.session()?.canRedo ? this.ask((id, revision) => this.client.redo(id, revision)) : Promise.resolve(false);
  }

  /** Where a tile lands that is being moved or resized; null where the service does not say. */
  async snap(request: OverlaySnapRequest): Promise<OverlaySnapDto | null> {
    const id = this.session()?.id;

    if (!id) {
      return null;
    }

    try {
      return await firstValueFrom(this.client.snap(id, request));
    } catch (failure) {
      if (failure instanceof HttpErrorResponse) {
        this.problem.set(reasonOf(failure));

        return null;
      }

      throw failure;
    }
  }

  /** Saves the design to its profile. */
  async save(overwrite = false): Promise<boolean> {
    this.busy.set(true);

    try {
      const saved = await this.ask((id, revision) => this.client.save(id, revision, overwrite));

      this.conflict.set(!saved && this.conflict());

      return saved;
    } finally {
      this.busy.set(false);
    }
  }

  /** Ends the session with what was not saved. */
  async discard(): Promise<void> {
    const id = this.session()?.id;

    this.profileId = null;
    this.session.set(null);

    if (id) {
      try {
        await firstValueFrom(this.client.close(id), { defaultValue: undefined });
      } catch (failure) {
        // Gone already, or with the service: either way it has ended.
        if (!(failure instanceof HttpErrorResponse)) {
          throw failure;
        }
      }
    }
  }

  /** Asks once which fonts there are. */
  lookForFonts(): void {
    if (this.fonts() === null) {
      // Without an answer the font stays what it is.
      this.client.fonts().subscribe({ next: ({ fonts }) => this.fonts.set(fonts), error: () => undefined });
    }
  }

  private look(): void {
    if (this.sources() === null) {
      // Without an answer the design can be edited all the same; only its readings cannot be exchanged.
      this.client.sources().subscribe({
        next: ({ sources, groups }) => {
          this.groups.set(groups);
          this.sources.set(sources);
        },
        error: () => undefined,
      });
    }
  }

  private ask(
    request: (id: string, revision: number) => Observable<OverlayEditorDto>,
    keep: (session: OverlayEditorDto) => void = (session) => this.take(session),
  ): Promise<boolean> {
    const done = this.queue.then(async () => {
      const session = this.session();

      if (!session) {
        return false;
      }

      this.problem.set(null);

      try {
        const answer = await firstValueFrom(request(session.id, session.revision));

        // The view may have been left for another design meanwhile.
        if (this.session()?.id === answer.id) {
          keep(answer);
        }

        return true;
      } catch (failure) {
        if (!(failure instanceof HttpErrorResponse)) {
          throw failure;
        }

        this.problem.set(reasonOf(failure));

        if (failure.status === 409) {
          await this.refresh(session);
        } else if (failure.status === 404) {
          await this.rejoin();
        }

        return false;
      }
    });

    this.queue = done.catch(() => undefined);

    return done;
  }

  /** After a conflict: another window edited the design, or another program changed the profile. */
  private async refresh(session: OverlayEditorDto): Promise<void> {
    const now = await this.read(session.id);

    if (now) {
      this.conflict.set(now.revision === session.revision);
      this.take(now);
    }
  }

  private async rejoin(): Promise<void> {
    const session = this.session();
    const now = session && (await this.read(session.id));

    if (now) {
      this.take(now);
    } else if (this.profileId !== null) {
      const lost = session?.dirty === true;

      await this.open(this.profileId);

      if (lost && this.session()) {
        this.problem.set('The service was started again. The edits that were not saved are lost.');
      }
    }
  }

  private async read(id: string): Promise<OverlayEditorDto | null> {
    try {
      return await firstValueFrom(this.client.read(id));
    } catch (failure) {
      if (failure instanceof HttpErrorResponse) {
        return null;
      }

      throw failure;
    }
  }

  private follow(change: OverlayEditorChangedDto): void {
    const session = this.session();

    if (session?.id !== change.id) {
      return;
    }

    // In the order of the edits, so the answer to one of this window's own is not asked for twice.
    this.queue = this.queue.then(async () => {
      const current = this.session();

      if (current?.id !== change.id) {
        return;
      }

      if (change.revision === null) {
        this.session.set(null);
        this.failure.set('The design was closed in another window.');
      } else if (change.revision > current.revision) {
        const now = await this.read(change.id);

        if (now) {
          this.take(now);
        }
      }
    });
  }

  /** An edit of this window's: the service says what is selected after it. */
  private adopt(session: OverlayEditorDto): void {
    this.session.set(session);

    const path = session.selection.at(-1);

    if (path !== undefined) {
      this.level.set(parentOf(path));
      this.choose(path, session.selection);
    } else {
      this.choose(null);
    }
  }

  /** Any other change: the level and the tile stay, as far as they are still there. */
  private take(session: OverlayEditorDto): void {
    this.session.set(session);

    while (this.level() !== '' && tileAt(session.tiles, this.level())?.kind !== 'container') {
      this.level.set(parentOf(this.level()));
    }

    const tiles = tilesOf(session.tiles, this.level());
    const chosen = this.chosen();

    if (chosen === null || parentOf(chosen) !== this.level() || !tileAt(session.tiles, chosen)) {
      this.choose(tiles.at(-1)?.path ?? null);
    }
  }
}

function sentence(failure: unknown): string {
  if (failure instanceof HttpErrorResponse) {
    return reasonOf(failure);
  }

  throw failure;
}
