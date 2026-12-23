import { OverlayAnchorName, OverlayPreviewLayoutDto, OverlaySettingsDto } from '../../data-access/overlay-contracts';

/** A size in pixels. */
export interface Size {
  readonly width: number;
  readonly height: number;
}

/** The pictures of a game the placement is shown on. */
export const SCREENS: readonly (Size & { readonly id: string; readonly label: string })[] = [
  { id: '1080p', label: '1080p', width: 1920, height: 1080 },
  { id: '1440p', label: '1440p', width: 2560, height: 1440 },
  { id: '2160p', label: '4K', width: 3840, height: 2160 },
];

/** The places an overlay can sit at, as a screen has them: the top row, then the bottom one. */
export const ANCHORS: readonly { readonly id: OverlayAnchorName; readonly label: string }[] = [
  { id: 'topLeft', label: 'Top left' },
  { id: 'topCenter', label: 'Top centre' },
  { id: 'topRight', label: 'Top right' },
  { id: 'bottomLeft', label: 'Bottom left' },
  { id: 'bottomRight', label: 'Bottom right' },
];

/** What the overlay starts with; the service's defaults, which are those of CapFrameX 1.x. */
export const PLACEMENT_DEFAULTS: OverlaySettingsDto = {
  zoomPercent: 100,
  scaleWithResolution: false,
  anchor: 'topLeft',
  marginX: 30,
  marginY: 30,
  delivery: 'inGame',
  display: null,
};

/** The sizes the renderer builds an overlay at (`LayoutScale.h` of the OSD). */
const MINIMUM_SCALE = 0.5;
const MAXIMUM_SCALE = 3;

/** The smallest one it makes a full-width design fit at. */
const MINIMUM_FULL_WIDTH_SCALE = 0.25;

/** The most pixels the service draws, and the longest side (`OverlayPreviewScene`). */
const MAXIMUM_PIXELS = 4 * 1024 * 1024;
const MAXIMUM_SIDE = 4096;
const MINIMUM_SIDE = 16;

/** How much larger size and margins are on that picture: its height against 1080 lines, where the user wants that. */
export function resolutionScale(settings: OverlaySettingsDto, screen: Size): number {
  return settings.scaleWithResolution
    ? clamp(Math.round((100 * screen.height) / 1080) / 100, MINIMUM_SCALE, MAXIMUM_SCALE)
    : 1;
}

/** The size the overlay is built at on that picture, in percent. */
export function zoomOn(settings: OverlaySettingsDto, screen: Size): number {
  const scale = (settings.zoomPercent / 100) * resolutionScale(settings, screen);

  return Math.round(100 * clamp(scale, MINIMUM_SCALE, MAXIMUM_SCALE));
}

/** The margins on that picture, in its pixels. */
export function marginsOn(settings: OverlaySettingsDto, screen: Size): { x: number; y: number } {
  const scale = resolutionScale(settings, screen);

  return { x: Math.round(settings.marginX * scale), y: Math.round(settings.marginY * scale) };
}

/**
 * The size the overlay has on that picture, in its pixels.
 *
 * Its own, but for a full-width design: that one is as wide as the picture is between the margins.
 * A wider picture stretches it and leaves its height; on a narrower one it is built smaller as a
 * whole, in whole percent, and stretched by the rest (`FullWidthFitScale` of the OSD).
 *
 * @param own The size at the zoom of that picture, which is how the service draws a preview.
 */
export function sizeOn(layout: Pick<OverlayPreviewLayoutDto, 'fullWidth'>, own: Size, settings: OverlaySettingsDto, screen: Size): Size {
  const span = screen.width - 2 * marginsOn(settings, screen).x;

  if (!layout.fullWidth || span <= 0) {
    return own;
  }

  if (own.width <= span) {
    return { width: span, height: own.height };
  }

  const built = zoomOn(settings, screen) / 100;
  const fitting = Math.max(MINIMUM_FULL_WIDTH_SCALE, Math.floor((100 * span * built) / own.width) / 100);

  return { width: span, height: (own.height * fitting) / built };
}

/** Where the overlay's top left corner lies on that picture, as the renderer in the game places it. */
export function placeOn(
  layout: Pick<OverlayPreviewLayoutDto, 'fullWidth' | 'edge'>,
  panel: Size,
  settings: OverlaySettingsDto,
  screen: Size,
): { x: number; y: number } {
  const margin = marginsOn(settings, screen);
  const ownEdge = layout.fullWidth ? layout.edge : null;
  const anchor = ownEdge ? (ownEdge === 'bottom' ? 'bottomLeft' : 'topLeft') : settings.anchor;
  const bottom = anchor === 'bottomLeft' || anchor === 'bottomRight';
  const right = anchor === 'topRight' || anchor === 'bottomRight';

  return {
    x:
      anchor === 'topCenter'
        ? Math.trunc((screen.width - panel.width) / 2)
        : right
          ? screen.width - panel.width - margin.x
          : margin.x,
    y: bottom ? screen.height - panel.height - margin.y : margin.y,
  };
}

/** The picture to ask for so that it fills a box of that size at the density of the display: within what the service draws. */
export function pictureFor(box: Size, density: number): Size {
  const width = box.width * density;
  const height = box.height * density;
  const shrink = Math.min(1, Math.sqrt(MAXIMUM_PIXELS / Math.max(1, width * height)), MAXIMUM_SIDE / width, MAXIMUM_SIDE / height);

  return {
    width: Math.max(MINIMUM_SIDE, Math.floor(width * shrink)),
    height: Math.max(MINIMUM_SIDE, Math.floor(height * shrink)),
  };
}

function clamp(value: number, minimum: number, maximum: number): number {
  return Math.min(maximum, Math.max(minimum, value));
}
