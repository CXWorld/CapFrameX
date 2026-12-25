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

  /** How it gets into the game: `vulkanLayer`, `hook` with Direct3D on Windows, or `hookFree`, a window above the game; null while it does not. */
  deliveryPath: string | null;
  targetProcessId: number | null;
  targetProcessName: string | null;

  /** The picture it is drawn into; null while unknown. */
  width: number | null;
  height: number | null;

  /** Keys of the active design nothing on this machine reads. */
  unboundKeys: readonly string[];

  /** What the overlay costs the game by the way it takes, where that is out of the ordinary. */
  warning?: string | null;
}

/** A picture of a design with sample readings or those of this PC. A design that does not fit is drawn smaller, never larger. */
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

  /** What this PC reads now, with the frames of the game that runs, in place of the sample. */
  live?: boolean;

  /** The design as the rows of text RTSS gets of it. */
  rows?: boolean;
}

/** A picture of a design. */
export interface OverlayPicture {
  readonly png: Blob;

  /** The game whose frames a live preview shows; null while none runs, and for a preview with sample readings. */
  readonly game: string | null;
}

/** What fitting a design to this PC comes to, before it is imported. */
export interface OverlayImportDto {
  name: string;

  /** Whether the fitted design is another one than the file's. */
  changed: boolean;

  /** The devices of another PC it reads. */
  devices: { name: string; target: string | null; reason: string | null }[];

  /** What nothing here reads. */
  missing: { tile: string; reading: string; reason: string }[];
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

/** The ways of the overlay to the screen: drawn in the game, a window above it, rows of text by RTSS, or none at all. */
export type OverlayDeliveryName = 'inGame' | 'hookFree' | 'rtss' | 'off';

/** Size and place of the overlay, whichever design it shows, and its way: the overlay section of the settings. */
export interface OverlaySettingsDto {
  zoomPercent: number;

  /** Whether size and margins follow the height of the game's picture, 1080 lines being 100 %. */
  scaleWithResolution: boolean;
  anchor: OverlayAnchorName;
  marginX: number;
  marginY: number;
  delivery: OverlayDeliveryName;

  /** The display for a window above the game; null for the one the game is on. */
  display: string | null;
}

/** A display of this PC. */
export interface OverlayDisplayDto {
  id: string;
  name: string;
  width: number;
  height: number;
  primary: boolean;
}

/** What there is to choose from on this PC. */
export interface OverlayWaysResponse {
  /** `off` with them; empty without an overlay. */
  deliveries: readonly OverlayDeliveryName[];

  /** Where a window can be put; empty where there is no such window. */
  displays: readonly OverlayDisplayDto[];
}

/** The display is an empty text for the one the game is on. */
export type OverlaySettingsPatch = Partial<OverlaySettingsDto>;

/** What the service accepts for them. */
export const OVERLAY_LIMITS = { minimumZoom: 50, maximumZoom: 200, maximumMargin: 2000 } as const;

/** The longest name a profile may have. */
export const OVERLAY_NAME_LENGTH = 100;
