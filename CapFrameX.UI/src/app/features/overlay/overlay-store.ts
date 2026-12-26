import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, Subscription, firstValueFrom } from 'rxjs';

import { BridgeConnection, BridgeEvents } from '../../core/bridge/bridge-events';
import { saveFile, wordsFor } from '../../core/host/save-file';
import { describeError } from '../../core/http/problem-details';
import { hasWords } from '../../core/search';
import { Capabilities } from '../../core/service/capabilities';
import { AppSettings } from '../../core/settings/app-settings';
import { OverlayClient } from '../../data-access/overlay-client';
import { OverlayEditorClient } from '../../data-access/overlay-editor-client';
import {
  OVERLAY_NAME_LENGTH,
  OverlayImportDto,
  OverlayPresetDto,
  OverlayProfileSummaryDto,
  OverlaySettingsPatch,
  OverlayStateDto,
  OverlayWaysResponse,
} from '../../data-access/overlay-contracts';
import { confirm } from '../../ui/dialog/dialog';
import { askImport } from './import-dialog';
import { askTemplate } from './new-overlay-dialog';
import { askName } from '../../ui/dialog/name-dialog';
import { PLACEMENT_DEFAULTS } from './overlay-geometry';

/** An overlay design in the list: the user's, or a shipped one. */
export interface OverlayEntry {
  readonly id: string;
  readonly name: string;

  /** Whether CapFrameX ships it; such a design cannot be changed, only copied. */
  readonly shipped: boolean;

  /** Another one after every change, so a picture of the old design is not taken for the new one. */
  readonly revision: string;

  /** When the user saved it. */
  readonly modifiedUtc: string | null;

  /** Whether it is none yet: what a new one can begin with. */
  readonly template?: boolean;
}

/** The overlay of a service that knows none. */
const NO_OVERLAY: OverlayStateDto = {
  available: false,
  unavailableReason: 'This service has no overlay.',
  profileId: null,
  profileName: null,
  visible: false,
  state: 'off',
  detail: null,
  deliveryPath: null,
  targetProcessId: null,
  targetProcessName: null,
  width: null,
  height: null,
  unboundKeys: [],
};

/**
 * The overlay view's knowledge of the overlay: the designs there are, the one looked at, and what
 * became of the one that is active.
 *
 * Two designs matter and they need not be the same: the one *chosen* in the list, whose preview is
 * shown, and the one *active*, which the service shows in the game. Choosing changes nothing in
 * the game; "Show in game" does.
 *
 * Works while somebody holds it ({@link acquire}): it reads the lists and the state once, follows
 * the service's events - a game that starts, a capture that hides the overlay, a profile saved in
 * another window - and reads everything again when the event stream comes back, for what was missed.
 */
@Injectable({ providedIn: 'root' })
export class OverlayStore {
  private readonly client = inject(OverlayClient);
  private readonly bridge = inject(BridgeEvents);
  private readonly settings = inject(AppSettings);
  private readonly dialog = inject(Dialog);
  private readonly editors = inject(OverlayEditorClient);
  private readonly capabilities = inject(Capabilities);
  private readonly router = inject(Router);

  private holders = 0;
  private events: Subscription | null = null;
  private readonly held = signal(false);
  private connection: BridgeConnection | null = null;

  private readonly presets = signal<readonly OverlayPresetDto[] | null>(null);
  private readonly profiles = signal<readonly OverlayProfileSummaryDto[] | null>(null);

  /** The overlay as the service last described it. */
  readonly state = signal<OverlayStateDto | null>(null);

  /** The ways to the screen there are on this PC; null until the service has said, and with one that does not. */
  readonly ways = signal<OverlayWaysResponse | null>(null);

  /** The design the user chose to look at. */
  private readonly chosenId = signal<string | null>(null);

  /** What the user typed into the search field. */
  readonly filter = signal('');

  /** Whether a command is on its way. */
  readonly busy = signal(false);

  /** Why the last command was refused, until the next one. */
  readonly problem = signal<string | null>(null);

  /** Whether that was a service that did not answer, which is over once it does. */
  private unanswered = false;

  /** The profiles with edits nobody saved yet, in this window or another. */
  readonly unsaved = signal<ReadonlySet<string>>(new Set());

  /** Whether this service edits designs. */
  readonly canEdit = computed(() => this.capabilities.available('overlay.editor'));
  readonly whyNoEditor = computed(() => (this.canEdit() ? null : this.capabilities.reason('overlay.editor')));

  /** The user's designs, A to Z. */
  readonly own = computed<readonly OverlayEntry[]>(() =>
    (this.profiles() ?? []).map((profile) => ({ ...profile, shipped: false })),
  );

  /** The shipped designs, A to Z. One that has the id of a profile cannot be asked for: the profile comes first. */
  readonly shipped = computed<readonly OverlayEntry[]>(() => {
    const own = new Set((this.profiles() ?? []).map((profile) => profile.id));

    return (this.presets() ?? [])
      .filter((preset) => !own.has(preset.id))
      .map((preset) => ({ ...preset, shipped: true, revision: '', modifiedUtc: null }));
  });

  /** Whether both lists and the state are there. */
  readonly loaded = computed(() => this.presets() !== null && this.profiles() !== null && this.state() !== null);

  readonly matchingOwn = computed(() => this.matching(this.own()));
  readonly matchingShipped = computed(() => this.matching(this.shipped()));

  /** The active design's id. */
  readonly activeId = computed(() => this.state()?.profileId ?? null);

  /** The design looked at: the chosen one, else the active one, else the first there is. */
  readonly selected = computed<OverlayEntry | null>(() => {
    if (!this.loaded()) {
      return null;
    }

    return this.find(this.chosenId()) ?? this.find(this.activeId()) ?? this.own()[0] ?? this.shipped()[0] ?? null;
  });

  /** Whether the design looked at is the active one. */
  readonly selectedIsActive = computed(() => {
    const selected = this.selected();

    return selected !== null && selected.id === this.activeId();
  });

  /** Size and place of the overlay. */
  readonly placement = computed(() => this.settings.settings()?.overlay ?? PLACEMENT_DEFAULTS);

  /** Whether the service has settings for them. */
  readonly hasPlacement = computed(() => !!this.settings.settings()?.overlay);

  /** The way of the overlay to the screen. One this PC does not have, from settings of another, is the usual one. */
  readonly delivery = computed(() => {
    const { delivery } = this.placement();

    return (this.ways()?.deliveries.includes(delivery) ?? true) ? delivery : 'inGame';
  });

  /** Whether a design is shown as rows of text: RTSS draws no tiles. */
  readonly asRows = computed(() => this.delivery() === 'rtss');

  /** Whether showing or hiding it does anything now. */
  readonly canShow = computed(() => this.state()?.available === true && this.delivery() !== 'off');

  /** Whether a capture hides the overlay; null where the service does not capture. */
  readonly hideWhileCapturing = computed(() => this.settings.settings()?.capture?.hideOverlayWhileCapturing ?? null);

  constructor() {
    // Events sent while the stream was down are lost; what they said is asked for instead.
    effect(() => {
      const connection = this.bridge.connection();
      const held = this.held();

      untracked(() => {
        const returned = connection === 'open' && this.connection !== null && this.connection !== 'open';

        this.connection = connection;

        if (returned && held) {
          if (this.unanswered) {
            this.unanswered = false;
            this.problem.set(null);
          }

          this.load();
        }
      });
    });
  }

  /** Starts working for a view; the returned function lets go. */
  acquire(): () => void {
    if (++this.holders === 1) {
      this.held.set(true);
      this.connect();
    }

    let released = false;

    return () => {
      if (!released) {
        released = true;

        if (--this.holders === 0) {
          this.held.set(false);
          this.events?.unsubscribe();
          this.events = null;
        }
      }
    };
  }

  /** A design by its id. */
  find(id: string | null): OverlayEntry | null {
    return id === null ? null : (this.own().find((entry) => entry.id === id) ?? this.shipped().find((entry) => entry.id === id) ?? null);
  }

  /** Looks at a design. */
  choose(id: string): void {
    this.chosenId.set(id);
    this.problem.set(null);
  }

  /** Opens the editor of a design of the user's. */
  async edit(id: string): Promise<void> {
    this.choose(id);
    await this.router.navigate(['/overlay/edit', id]);
  }

  /** Makes a design the active one and shows it. */
  show(id: string): Promise<void> {
    return this.activate({ profileId: id, visible: true });
  }

  /** Shows or hides the active design. */
  setVisible(visible: boolean): Promise<void> {
    return this.activate({ visible });
  }

  /** Ends the overlay: no design is active any more. */
  end(): Promise<void> {
    return this.activate({ profileId: '' });
  }

  /** Asks what a new design begins with and what it is called, makes it, and opens it in the editor. */
  async begin(button?: HTMLElement): Promise<void> {
    const made: { id?: string } = {};

    await askTemplate(this.dialog, {
      returnFocusTo: button,
      submit: (template, name) =>
        this.attempt(this.client.begin(template, name), ({ id }) => {
          made.id = id;
          this.adopt(id);
        }),
    });

    if (made.id) {
      await this.edit(made.id);
    }
  }

  /** Copies a design into the user's, under a name the user gives, and looks at the copy. */
  async copy(entry: OverlayEntry, button?: HTMLElement): Promise<void> {
    await askName(this.dialog, {
      title: entry.shipped ? 'Copy to my overlays' : 'Duplicate the overlay',
      subtitle: entry.name,
      field: 'Name of the copy',
      value: entry.shipped ? entry.name : `${entry.name.slice(0, OVERLAY_NAME_LENGTH - 7)} (copy)`,
      confirm: entry.shipped ? 'Copy' : 'Duplicate',
      maxLength: OVERLAY_NAME_LENGTH,
      returnFocusTo: button,
      submit: (name) => this.attempt(this.client.copy(entry.id, name), (copy) => this.adopt(copy.id)),
    });
  }

  /** Renames a design of the user's. */
  async rename(entry: OverlayEntry, button?: HTMLElement): Promise<void> {
    await askName(this.dialog, {
      title: 'Rename the overlay',
      subtitle: entry.name,
      field: 'Name of the overlay',
      value: entry.name,
      confirm: 'Rename',
      maxLength: OVERLAY_NAME_LENGTH,
      returnFocusTo: button,
      submit: (name) => this.attempt(this.client.rename(entry.id, name), () => this.loadProfiles()),
    });
  }

  /** Asks, then deletes a design of the user's. The overlay in the game ends with the design it shows. */
  async remove(entry: OverlayEntry, button?: HTMLElement): Promise<void> {
    const sure = await confirm(this.dialog, {
      title: 'Delete this overlay?',
      message:
        entry.id === this.activeId()
          ? `"${entry.name}" is deleted, and the overlay in the game ends with it.`
          : `"${entry.name}" is deleted.`,
      confirm: 'Delete',
      danger: true,
      returnFocusTo: button,
    });

    if (sure) {
      await this.command(this.client.remove(entry.id), () => {
        // Off the list at once, so nobody asks for its preview any more.
        this.profiles.update((profiles) => profiles?.filter((profile) => profile.id !== entry.id) ?? null);
        this.loadProfiles();
      });
    }
  }

  /** Saves a design of the user's to a file CapFrameX 1.x's designer imports. */
  async export(entry: OverlayEntry): Promise<void> {
    let file: Blob | null = null;

    await this.command(this.client.profile(entry.id), (profile) => {
      file = new Blob([JSON.stringify(profile.design, null, 2)], { type: 'application/json' });
    });

    if (file) {
      const saved = await saveFile(file, `${fileName(entry.name)}.json`);

      if (saved.outcome === 'failed') {
        this.problem.set(`${wordsFor(saved)}.`);
      }
    }
  }

  /**
   * Takes a design file into the user's designs and looks at it. One made on another PC is shown first with what it reads
   * here, and what stays empty.
   */
  async import(file: File, button?: HTMLElement): Promise<void> {
    const text = await file.text();

    try {
      JSON.parse(text);
    } catch {
      this.problem.set(`${file.name} is not an overlay design.`);

      return;
    }

    let found: OverlayImportDto | null = null;

    await this.command(this.client.lookAt(text), (answer) => (found = answer));

    // The service has said why it is no design.
    if (this.problem() !== null || found === null) {
      return;
    }

    const { devices, missing } = found as OverlayImportDto;

    if (devices.length === 0 && missing.length === 0) {
      await this.command(this.client.create(text, true), (profile) => this.adopt(profile.id));
    } else {
      await askImport(this.dialog, {
        found,
        returnFocusTo: button,
        submit: (fit) => this.attempt(this.client.create(text, fit), (profile) => this.adopt(profile.id)),
      });
    }
  }

  /** Changes size, place or way of the overlay. Rejects where the service refuses, which the error surface has said. */
  place(patch: OverlaySettingsPatch): Promise<void> {
    return this.settings.save({ overlay: patch });
  }

  /** Sets whether a capture hides the overlay. */
  setHideWhileCapturing(hide: boolean): Promise<void> {
    return this.settings.save({ capture: { hideOverlayWhileCapturing: hide } });
  }

  private matching(entries: readonly OverlayEntry[]): readonly OverlayEntry[] {
    return entries.filter((entry) => hasWords(entry.name, this.filter()));
  }

  private connect(): void {
    this.bridge.connect();
    this.events = this.bridge.events.subscribe((event) => {
      if (event.type === 'overlay.stateChanged') {
        this.state.set(event.payload as OverlayStateDto);
      } else if (event.type === 'overlay.profilesChanged') {
        this.loadProfiles();
      } else if (event.type === 'overlay.editorChanged') {
        this.loadEditors();
      }
    });
    this.load();
  }

  private load(): void {
    this.client.presets().subscribe({
      next: (answer) => this.presets.set(answer.presets),
      error: (failure) => this.without(failure, () => this.presets.set([])),
    });
    this.client.ways().subscribe({
      next: (ways) => this.ways.set(ways),
      error: (failure) => this.without(failure, () => this.ways.set(null)),
    });
    this.client.state().subscribe({
      next: (state) => this.state.set(state),
      error: (failure) => this.without(failure, () => this.state.set(NO_OVERLAY)),
    });
    this.loadProfiles();
    this.loadEditors();
  }

  private loadEditors(): void {
    this.editors.sessions().subscribe({
      next: ({ sessions }) => this.unsaved.set(new Set(sessions.filter(({ dirty }) => dirty).map(({ profileId }) => profileId))),
      error: (failure) => this.without(failure, () => this.unsaved.set(new Set())),
    });
  }

  private loadProfiles(): void {
    this.client.profiles().subscribe({
      next: (answer) => this.profiles.set(answer.profiles),
      error: (failure) => this.without(failure, () => this.profiles.set([])),
    });
  }

  /** A service that refuses has nothing to show; one that does not answer is asked again when it is back. */
  private without(failure: unknown, settle: () => void): void {
    if (failure instanceof HttpErrorResponse && failure.status !== 0) {
      settle();
    }
  }

  /** Looks at a profile just made, which the list does not have yet. */
  private adopt(id: string): void {
    this.chosenId.set(id);
    this.filter.set('');
    this.loadProfiles();
  }

  private activate(request: { profileId?: string; visible?: boolean }): Promise<void> {
    return this.command(this.client.setActive(request), (state) => this.state.set(state));
  }

  private async command<T>(request: Observable<T>, keep: (answer: T) => void): Promise<void> {
    this.busy.set(true);
    this.problem.set(null);

    try {
      this.problem.set(await this.attempt(request, keep));
    } finally {
      this.busy.set(false);
    }
  }

  /** Asks, and keeps the answer; where there is none, the reason in a sentence. */
  private async attempt<T>(request: Observable<T>, keep: (answer: T) => void): Promise<string | null> {
    try {
      keep(await firstValueFrom(request, { defaultValue: undefined as T }));

      return null;
    } catch (failure) {
      if (failure instanceof HttpErrorResponse) {
        this.unanswered = failure.status === 0;

        return reasonOf(failure);
      }

      throw failure;
    }
  }
}

/** Why a request failed, in a sentence: the service's own, or that it does not answer. */
export function reasonOf(failure: HttpErrorResponse): string {
  const { title, detail, status } = describeError(failure);

  return status === 0 ? title : (detail ?? title);
}

/** A name without the characters Windows and Linux refuse in a file's. */
export function fileName(name: string): string {
  // eslint-disable-next-line no-control-regex
  return name.replace(/[<>:"/\\|?*\u0000-\u001f]/g, '-').replace(/[. ]+$/, '') || 'Overlay';
}
