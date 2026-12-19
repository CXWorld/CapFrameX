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

  /** The paths of the tiles the last edit leaves selected. */
  readonly selection: readonly string[];
}

export interface OverlayEditorDocumentDto {
  /** `canvas`: every tile has a place. `grid`: they follow each other in columns, until one is moved. */
  readonly layout: 'canvas' | 'grid';
  readonly width: number;
  readonly canvasHeight: number;

  /** How large a unit is drawn at 100 %. */
  readonly scale: number;

  /** How far from its edge a tile's content begins, where the tile has no padding of its own. */
  readonly padding: number;
  readonly gridSize: number;
  readonly showGrid: boolean;
  readonly snapToGrid: boolean;
  readonly fullWidth: boolean;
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
  readonly children: readonly OverlayEditorTileDto[];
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
}

export interface OverlayEditorSummaryDto {
  readonly id: string;
  readonly profileId: string;
  readonly dirty: boolean;
}

/** One operation of an edit (`OverlayEditOperations`). */
export type OverlayEditOperation =
  | { readonly op: 'placeTile'; readonly path: string; readonly frame: Frame; readonly copy?: boolean }
  | { readonly op: 'nudge'; readonly paths: readonly string[]; readonly x: number; readonly y: number }
  | { readonly op: 'updateTile'; readonly path: string; readonly values: Readonly<Record<string, unknown>> }
  | { readonly op: 'duplicateTile'; readonly path: string }
  | { readonly op: 'removeTile'; readonly paths: readonly string[] }
  | { readonly op: 'addTile'; readonly path: string; readonly tile: OverlayNewTileDto; readonly frame?: Frame }
  | { readonly op: 'bindTile'; readonly path: string; readonly tile: OverlayNewTileDto }
  | { readonly op: 'moveTile'; readonly path: string; readonly index: number }
  | { readonly op: 'resetColors' | 'copyStyle'; readonly path: string }
  | { readonly op: 'setDocument'; readonly values: Readonly<Record<string, unknown>> };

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

  /** What a new design can begin with, the empty one first. */
  templates(): Observable<{ readonly templates: readonly OverlayTemplateDto[] }> {
    return this.http.get<{ readonly templates: readonly OverlayTemplateDto[] }>(`${ROUTE}/templates`, { context: silently() });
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
