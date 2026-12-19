import { OverlaySettingsDto } from '../../data-access/overlay-contracts';
import { ANCHORS, PLACEMENT_DEFAULTS, SCREENS, marginsOn, pictureFor, placeOn, sizeOn, zoomOn } from './overlay-geometry';

const [FULL_HD, , UHD] = SCREENS;
const OWN = { fullWidth: false, edge: null };

function settings(changes: Partial<OverlaySettingsDto> = {}): OverlaySettingsDto {
  return { ...PLACEMENT_DEFAULTS, ...changes };
}

describe('the overlay on a screen', () => {
  it('keeps its pixels on every resolution unless it is to scale with it', () => {
    expect(zoomOn(settings({ zoomPercent: 120 }), UHD)).toBe(120);
    expect(marginsOn(settings(), UHD)).toEqual({ x: 30, y: 30 });

    const scaled = settings({ zoomPercent: 120, scaleWithResolution: true });
    expect(zoomOn(scaled, FULL_HD)).toBe(120);
    expect(zoomOn(scaled, UHD)).toBe(240);
    expect(marginsOn(scaled, UHD)).toEqual({ x: 60, y: 60 });

    // 1440 lines are 133 % of 1080, in whole percent as the renderer takes them.
    expect(zoomOn(settings({ scaleWithResolution: true }), { width: 2560, height: 1440 })).toBe(133);
  });

  it('is never built smaller than half its size or larger than three times it', () => {
    expect(zoomOn(settings({ zoomPercent: 200, scaleWithResolution: true }), UHD)).toBe(300);
    expect(zoomOn(settings({ zoomPercent: 50, scaleWithResolution: true }), { width: 640, height: 480 })).toBe(50);
  });

  it('sits at its corner at the margins', () => {
    const panel = { width: 360, height: 680 };
    const at = Object.fromEntries(
      ANCHORS.map(({ id }) => [id, placeOn(OWN, panel, settings({ anchor: id, marginX: 40, marginY: 10 }), FULL_HD)]),
    );

    expect(at).toEqual({
      topLeft: { x: 40, y: 10 },
      // The middle has no margin to a side.
      topCenter: { x: 780, y: 10 },
      topRight: { x: 1520, y: 10 },
      bottomLeft: { x: 40, y: 390 },
      bottomRight: { x: 1520, y: 390 },
    });
  });

  it('spans the screen between the margins where the design does', () => {
    const strip = { fullWidth: true, edge: 'bottom' } as const;
    const own = { width: 1920, height: 330 };
    const right = settings({ anchor: 'topRight', marginX: 40, marginY: 20 });

    // Wider than the design: longer, and no higher.
    const wide = sizeOn(strip, own, right, UHD);
    expect(wide).toEqual({ width: 3760, height: 330 });

    // The design names its own edge, whatever corner the user chose.
    expect(placeOn(strip, wide, right, UHD)).toEqual({ x: 40, y: 2160 - 330 - 20 });
    expect(placeOn({ fullWidth: true, edge: null }, wide, right, UHD)).toEqual({ x: 40, y: 20 });

    // Narrower: built smaller as a whole, in whole percent.
    expect(sizeOn(strip, own, right, FULL_HD)).toEqual({ width: 1840, height: 330 * 0.95 });

    // At half the size it fits again.
    expect(sizeOn(strip, { width: 960, height: 165 }, settings({ zoomPercent: 50 }), FULL_HD)).toEqual({ width: 1860, height: 165 });

    expect(sizeOn(OWN, own, right, UHD)).toBe(own);
  });

  it('asks for a picture as dense as the display, within what the service draws', () => {
    expect(pictureFor({ width: 600, height: 400 }, 1.5)).toEqual({ width: 900, height: 600 });

    const large = pictureFor({ width: 2000, height: 1500 }, 2);
    expect(large.width * large.height).toBeLessThanOrEqual(4 * 1024 * 1024);
    expect(large.width / large.height).toBeCloseTo(4 / 3, 2);

    expect(pictureFor({ width: 6000, height: 100 }, 1).width).toBe(4096);
    expect(pictureFor({ width: 4, height: 4 }, 1)).toEqual({ width: 16, height: 16 });
  });
});
