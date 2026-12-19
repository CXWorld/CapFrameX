/** What `/api/overlay` sends and takes, as `CapFrameX.Service.Contracts/Overlay` declares it. */

/** A shipped design. */
export interface OverlayPresetDto {
  id: string;
  name: string;
}

export interface OverlayPresetsResponse {
  presets: readonly OverlayPresetDto[];
}

/** An overlay profile: a design of the user's. */
export interface OverlayProfileSummaryDto {
  /** It stays when the profile is renamed. */
  id: string;
  name: string;
  modifiedUtc: string;

  /** Another one after every change. */
  revision: string;
}

export interface OverlayProfilesResponse {
  profiles: readonly OverlayProfileSummaryDto[];
}

export interface OverlayProfileDto extends OverlayProfileSummaryDto {
  /** The design in the format CapFrameX 1.x's designer exports. */
  design: unknown;
}

/** What became of the overlay; `OverlayStates` of the service. */
export type OverlayStateName = 'off' | 'waiting' | 'unreachable' | 'drawing' | 'hidden' | 'rejected' | 'failed';

/** The overlay as it stands. */
export interface OverlayStateDto {
  /** Whether this machine can show an overlay. */
  available: boolean;
  unavailableReason: string | null;

  /** The active design; null without one. */
  profileId: string | null;
  profileName: string | null;

  /** Whether the user wants it shown. */
  visible: boolean;
  state: OverlayStateName;

  /** Why, in words, when there is something to say. */
  detail: string | null;

  /** How it gets into the game: `vulkanLayer`; null while it does not. */
  deliveryPath: string | null;
  targetProcessId: number | null;
  targetProcessName: string | null;

  /** The picture it is drawn into; null while unknown. */
  width: number | null;
  height: number | null;

  /** Keys of the active design nothing on this machine reads. */
  unboundKeys: readonly string[];
}

/** A picture of a design with sample readings. A design that does not fit is drawn smaller, never larger. */
export interface OverlayPreviewRequest {
  /** A saved design or a shipped one. This or `editorId`. */
  profileId?: string;

  /** The design of an editing session, as it stands. */
  editorId?: string;

  /** What a new design begins with. */
  templateId?: string;

  /** 50 to 300. */
  zoomPercent?: number;

  /** The picture's size; a side that is left out is what the design needs. */
  width?: number;
  height?: number;

  /** Readings of a PC that overheats and stutters. */
  stress?: boolean;

  /** The moment of the sample readings in seconds; growing ones make a moving preview. */
  time?: number;
}

export interface OverlayPreviewBoundsDto {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** Where a design lies on its picture. */
export interface OverlayPreviewLayoutDto {
  width: number;
  height: number;

  /** How much smaller than at its zoom the design is drawn to fit; 1 where it fits. */
  scale: number;
  panel: OverlayPreviewBoundsDto;
  tiles: readonly OverlayPreviewBoundsDto[];

  /** Something of the design that is not shown, in words. */
  problem: string | null;

  /** Whether the design spans the game's picture between the left and the right margin. */
  fullWidth: boolean;

  /** The edge such a design sits at whatever the user's corner; null where it follows the corner. */
  edge: 'top' | 'bottom' | null;
}

/** Where the overlay sits. */
export type OverlayAnchorName = 'topLeft' | 'topRight' | 'bottomLeft' | 'bottomRight' | 'topCenter';

/** Size and place of the overlay, whichever design it shows: the overlay section of the settings. */
export interface OverlaySettingsDto {
  zoomPercent: number;

  /** Whether size and margins follow the height of the game's picture, 1080 lines being 100 %. */
  scaleWithResolution: boolean;
  anchor: OverlayAnchorName;
  marginX: number;
  marginY: number;
}

export type OverlaySettingsPatch = Partial<OverlaySettingsDto>;

/** What the service accepts for them. */
export const OVERLAY_LIMITS = { minimumZoom: 50, maximumZoom: 200, maximumMargin: 2000 } as const;

/** The longest name a profile may have. */
export const OVERLAY_NAME_LENGTH = 100;
