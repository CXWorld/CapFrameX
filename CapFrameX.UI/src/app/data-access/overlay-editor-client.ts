import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';

/** A rectangle in units of a design. */
export interface Frame {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

/** A design that is being edited, as the service has it (`OverlayEditorDto`). */
export interface OverlayEditorDto {
  readonly id: string;
  readonly profileId: string;

  /** Grows with every change; an edit names the one it was made on. */
  readonly revision: number;
  readonly dirty: boolean;
  readonly canUndo: boolean;
  readonly canRedo: boolean;
  readonly document: OverlayEditorDocumentDto;

  /** The first one is drawn first. */
  readonly tiles: readonly OverlayEditorTileDto[];

  /** The paths of the tiles the last edit leaves selected, the one whose fields are shown last. */
  readonly selection: readonly string[];
}

export interface OverlayEditorDocumentDto {
  /** `canvas`: every tile has a place. `grid`: they follow each other in columns, until one is moved. */
  readonly layout: 'canvas' | 'grid';
  readonly width: number;
  readonly canvasHeight: number;

  /** The width it was given; one that arranges its tiles itself is wider where they need more. */
  readonly ownWidth: number;

  /** In how many columns such a design arranges them. */
  readonly columns: number;

  /** How large a unit is drawn at 100 %. */
  readonly scale: number;

  /** How far apart tiles are put. */
  readonly gap: number;

  /** How far from its edge a tile's content begins, where the tile has no padding of its own. */
  readonly padding: number;

  /** How round the corners of the tiles are. */
  readonly radius: number;
  readonly gridSize: number;
  readonly showGrid: boolean;
  readonly snapToGrid: boolean;

  /** Whether it spans the game's picture, and where it lies then. */
  readonly fullWidth: boolean;
  readonly edge: 'anchor' | 'top' | 'bottom';

  /** Whether it asks to be moved by a pixel every so many seconds, and how many pixels away at most. */
  readonly pixelShiftEnabled: boolean;
  readonly pixelShiftInterval: number;
  readonly pixelShiftRadius: number;
  readonly fontFamily: string;

  /** How opaque the backgrounds of the tiles are, 0 to 1, on top of their own. */
  readonly tileOpacity: number;

  /** The colours the design has, the most frequent one first. */
  readonly palette: readonly string[];
}

export interface OverlayEditorTileDto {
  /** `2` is the third tile, `2/0` the first one in that container. */
  readonly path: string;
  readonly kind: string;

  /** Where it lies within its container. */
  readonly frame: Frame;

  /** Where it lies in the design. */
  readonly bounds: Frame;
  readonly locked: boolean;

  /** Whether its height follows from its content. */
  readonly fixedHeight: boolean;

  /** Its fields under the names of CapFrameX 1.x. */
  readonly fields: Readonly<Record<string, unknown>>;

  /** The names of those that mean something for it as it is set up, and can be changed. */
  readonly editable: readonly string[];
  readonly reading: OverlayReadingDto | null;
  readonly secondReading: OverlayReadingDto | null;

  /** The colours it draws. */
  readonly colors: readonly OverlayColorDto[];

  /** What is known of the picture it shows. */
  readonly picture: OverlayPictureDto | null;

  /** The readings of a group tile and how it arranges them. */
  readonly group: OverlayGroupDto | null;

  /** The lines of a chart. */
  readonly chart: OverlayChartDto | null;
  readonly children: readonly OverlayEditorTileDto[];
}

/** The lines of a chart (`OverlayEditorChartDto`). */
export interface OverlayChartDto {
  /** None for a chart of a single line, which has it in its own fields. */
  readonly lines: readonly OverlayChartLineDto[];
  readonly canAddLine: boolean;
  readonly canAddThreshold: boolean;
}

export interface OverlayChartLineDto {
  readonly series: string;

  /** `value`, or `stutter` for the limit above which a frame counts as a stutter. */
  readonly kind: string;

  /** How many times the moving average that limit is. */
  readonly factor: number | null;

  /** Its name in the legend. */
  readonly label: string;

  /** Its own colour; null for the default. */
  readonly color: string | null;
  readonly effective: string;

  /** What it can be beside the other lines. */
  readonly seriesChoices: readonly string[];
  readonly kindChoices: readonly string[];
}

/** What a group tile shows (`OverlayEditorGroupDto`). */
export interface OverlayGroupDto {
  /** Where its readings come from; the key of one of this PC's groups, or of another PC's. */
  readonly readings: OverlayReadingDto;

  /** Its readings, also those it does not show. */
  readonly members: readonly OverlayGroupMemberDto[];

  /** How its bars are laid out; null unless it shows bars. */
  readonly bars: OverlayGroupBarsDto | null;

  /** Whether its height can be fitted to what it shows. */
  readonly canFit: boolean;
}

export interface OverlayGroupMemberDto {
  readonly key: string;
  readonly name: string;

  /** What the tile writes beside it. */
  readonly label: string;
  readonly shown: boolean;
}

/** The bars of a group tile, in units of the design. */
export interface OverlayGroupBarsDto {
  readonly width: number;

  /** No wider than the tile. */
  readonly drawnWidth: number;
  readonly height: number;
  readonly columns: number;
  readonly rows: number;

  /** The numbers of rows the tile has the width for. */
  readonly rowChoices: readonly number[];
}

/** The tiles of a saved design (`OverlayContentsDto`). */
export interface OverlayContentsDto {
  readonly document: OverlayEditorDocumentDto;
  readonly tiles: readonly OverlayEditorTileDto[];
}

export interface OverlayPictureDto {
  /** In pixels. */
  readonly width: number;
  readonly height: number;
  readonly bytes: number;
}

/** A tile that is not there yet (`OverlayNewTileDto`). */
export interface OverlayNewTileDto {
  /** What it is, or a ready-made one: `stutterCharts`, `cfxLogo`. */
  readonly kind: string;

  /** What it reads; of a group the group. */
  readonly key?: string;

  /** A PNG or JPEG. */
  readonly dataUri?: string;
}

/** Readings of one sort for every core of the processor (`OverlaySourceGroupDto`). */
export interface OverlaySourceGroupDto {
  readonly key: string;
  readonly name: string;
  readonly unit: string;
  readonly members: readonly { readonly key: string; readonly name: string }[];
}

/** What a tile can read (`OverlaySourcesResponse`). */
export interface OverlaySources {
  readonly sources: readonly OverlaySourceDto[];
  readonly groups: readonly OverlaySourceGroupDto[];
}

/** A font the overlay draws on this PC (`OverlayFontDto`). */
export interface OverlayFontDto {
  readonly name: string;

  /** Whether the overlay looks the same with it on Windows and on Linux. */
  readonly everywhere: boolean;
}

/** What a new design can begin with (`OverlayTemplateDto`). */
export interface OverlayTemplateDto {
  readonly id: string;
  readonly name: string;
  readonly category: string;
  readonly description: string;
}

/** What a tile reads, and what that is called on any PC. */
export interface OverlayReadingDto {
  readonly key: string;
  readonly name: string;
}

export interface OverlayColorDto {
  readonly field: string;

  /** What it colours. */
  readonly caption: string;

  /** The tile's own colour; null for the default. */
  readonly value: string | null;
  readonly effective: string;
}

/** Something a tile can read (`OverlaySourceDto`). */
export interface OverlaySourceDto {
  readonly key: string;
  readonly name: string;
  readonly unit: string;
  readonly category: string;

  /** The hardware of a single sensor; null for a reading every PC has by its meaning. */
  readonly device: string | null;
  readonly isText: boolean;

  /** Whether this PC has it. */
  readonly available: boolean;

  /** The reading by its meaning that a tile gets when this sensor is chosen; nothing for one that is written by its name. */
  readonly meaning?: string | null;
}

export interface OverlayEditorSummaryDto {
  readonly id: string;
  readonly profileId: string;
  readonly dirty: boolean;
}

/** One operation of an edit (`OverlayEditOperations`). */
export type OverlayEditOperation =
  | { readonly op: 'placeTile'; readonly path?: string; readonly paths?: readonly string[]; readonly frame: Frame; readonly copy?: boolean; readonly keepContents?: boolean }
  | { readonly op: 'nudge'; readonly paths: readonly string[]; readonly x: number; readonly y: number }
  | { readonly op: 'updateTile'; readonly path: string; readonly values: Readonly<Record<string, unknown>>; readonly keepContents?: boolean }
  | { readonly op: 'duplicateTile'; readonly path: string }
  | { readonly op: 'removeTile'; readonly paths: readonly string[] }
  | { readonly op: 'addTile'; readonly path: string; readonly tile: OverlayNewTileDto; readonly frame?: Frame }
  | { readonly op: 'bindTile'; readonly path: string; readonly tile: OverlayNewTileDto }
  | { readonly op: 'moveTile'; readonly path: string; readonly index: number }
  /** Into another container, or out of theirs with an empty `parent`. */
  | { readonly op: 'moveTile'; readonly paths: readonly string[]; readonly parent: string; readonly frame?: Frame; readonly copy?: boolean }
  | { readonly op: 'placeIntoContainer'; readonly paths: readonly string[] }
  | { readonly op: 'resetColors' | 'copyStyle' | 'trimContainer' | GroupCommand; readonly path: string }
  | { readonly op: 'updateGroupMembers'; readonly path: string; readonly members: readonly { readonly index: number; readonly shown?: boolean; readonly label?: string }[] }
  /** Adds tiles of another design; without `parts` all. */
  | { readonly op: 'mergeProfile'; readonly profile: string; readonly parts?: readonly number[] }
  | { readonly op: 'addChartLine'; readonly path: string; readonly values?: { readonly kind: 'stutter' } }
  | { readonly op: 'updateChartLine'; readonly path: string; readonly index: number; readonly values: Readonly<Record<string, unknown>> }
  | { readonly op: 'removeChartLine'; readonly path: string; readonly index: number }
  | { readonly op: 'setDocument'; readonly values: Readonly<Record<string, unknown>> }
  | { readonly op: 'enableCanvas' | 'fitCanvas' };

/** What is done to all readings of a group at once. */
export type GroupCommand = 'showGroupMembers' | 'refreshGroupMembers' | 'numberGroupMembers' | 'resetGroupMemberLabels' | 'fitGroupToContent';

/** What the pointer does to a tile. */
export type OverlayGesture = 'move' | 'width' | 'height' | 'add';

export interface OverlaySnapRequest {
  readonly path: string;
  readonly gesture: OverlayGesture;

  /** Where the pointer has the tile. */
  readonly frame: Frame;

  /** From how far away another tile catches it, in units of the design. */
  readonly tolerance: number;

  /** Whether other tiles do not catch it. */
  readonly free: boolean;
  readonly copy: boolean;

  /** The new tile; `path` is then the container that gets it. */
  readonly tile?: OverlayNewTileDto;

  /** Several tiles that are moved as one; the frame is the box around them. */
  readonly paths?: readonly string[];

  /** The container they are over and would go into; the frame is then in its units. */
  readonly parent?: string;

  /** Whether a container that is resized does not scale what it holds. */
  readonly keepContents?: boolean;
}

/** A line that shows what a tile aligns with, in units of its level. */
export interface OverlayGuideDto {
  readonly distance: boolean;
  readonly x1: number;
  readonly y1: number;
  readonly x2: number;
  readonly y2: number;
}

export interface OverlaySnapDto {
  readonly frame: Frame;
  readonly guides: readonly OverlayGuideDto[];
}

/** An editing session changed, or ended (`overlay.editorChanged`). */
export interface OverlayEditorChangedDto {
  readonly id: string;
  readonly revision: number | null;
}

const ROUTE = '/api/overlay/editor';

/**
 * The `/api/overlay/editor` endpoints: the service edits the design, by the rules of CapFrameX 1.x's designer.
 *
 * Silent like the overlay's other endpoints: why an edit was refused is said in the editor.
 */
@Injectable({ providedIn: 'root' })
export class OverlayEditorClient {
  private readonly http = inject(HttpClient);

  /** The designs being edited, in whichever window. */
  sessions(): Observable<{ readonly sessions: readonly OverlayEditorSummaryDto[] }> {
    return this.http.get<{ readonly sessions: readonly OverlayEditorSummaryDto[] }>(ROUTE, { context: silently() });
  }

  /** What a tile can read. The first answer may take seconds: the service looks for the hardware. */
  sources(): Observable<OverlaySources> {
    return this.http.get<OverlaySources>('/api/overlay/sources', { context: silently() });
  }

  /** The fonts a design can name. */
  fonts(): Observable<{ readonly fonts: readonly OverlayFontDto[] }> {
    return this.http.get<{ readonly fonts: readonly OverlayFontDto[] }>('/api/overlay/fonts', { context: silently() });
  }

  /** What a new design can begin with, the empty one first. */
  templates(): Observable<{ readonly templates: readonly OverlayTemplateDto[] }> {
    return this.http.get<{ readonly templates: readonly OverlayTemplateDto[] }>(`${ROUTE}/templates`, { context: silently() });
  }

  /** The tiles of a saved design, of the user's or a shipped one. */
  contents(overlayId: string): Observable<OverlayContentsDto> {
    return this.http.get<OverlayContentsDto>(`${ROUTE}/contents/${encodeURIComponent(overlayId)}`, { context: silently() });
  }

  /** Opens a profile, or joins the session that has it open. */
  open(profileId: string): Observable<OverlayEditorDto> {
    return this.http.post<OverlayEditorDto>(ROUTE, { profileId }, { context: silently() });
  }

  read(id: string): Observable<OverlayEditorDto> {
    return this.http.get<OverlayEditorDto>(`${ROUTE}/${id}`, { context: silently() });
  }

  /** Does all of the operations or none, as one step to take back; `continues` makes it one with the step before. */
  edit(id: string, revision: number, operations: readonly OverlayEditOperation[], continues: boolean): Observable<OverlayEditorDto> {
    return this.http.post<OverlayEditorDto>(`${ROUTE}/${id}/edit`, { revision, operations, continues }, { context: silently() });
  }

  undo(id: string, revision: number): Observable<OverlayEditorDto> {
    return this.http.post<OverlayEditorDto>(`${ROUTE}/${id}/undo`, { revision }, { context: silently() });
  }

  redo(id: string, revision: number): Observable<OverlayEditorDto> {
    return this.http.post<OverlayEditorDto>(`${ROUTE}/${id}/redo`, { revision }, { context: silently() });
  }

  /** Where a tile lands that is being moved or resized. */
  snap(id: string, request: OverlaySnapRequest): Observable<OverlaySnapDto> {
    return this.http.post<OverlaySnapDto>(`${ROUTE}/${id}/snap`, request, { context: silently() });
  }

  save(id: string, revision: number, overwrite: boolean): Observable<OverlayEditorDto> {
    return this.http.post<OverlayEditorDto>(`${ROUTE}/${id}/save`, { revision, overwrite }, { context: silently() });
  }

  /** Ends the session; what was not saved is lost. */
  close(id: string): Observable<void> {
    return this.http.delete<void>(`${ROUTE}/${id}`, { context: silently() });
  }
}
