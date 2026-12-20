/** The files a picture can come from. */
export const PICTURE_TYPES = '.png,.jpg,.jpeg,.svg,image/png,image/jpeg,image/svg+xml';

// The limits of CapFrameX 1.x's designer. A design is a file of at most 1 MB, pictures included.
const LARGEST_FILE = 16 * 1024 * 1024;
const LARGEST_PICTURE = 128 * 1024;
const LONGEST_SIDE = 1024;

/** How often a picture is made smaller until it fits, and by how much. */
const ATTEMPTS = 6;
const STEP = 0.7;

/** Why a file is no picture for a design, in a sentence. */
export class PictureError extends Error {}

/** The size a picture is drawn at first: no side longer than a design takes. */
export function sizeFor(width: number, height: number, grow: boolean): { readonly width: number; readonly height: number } {
  const factor = LONGEST_SIDE / Math.max(width, height);
  const scale = grow ? factor : Math.min(1, factor);

  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
}

/** Width and height of a drawing: what it says, else its view box. */
export function drawingSize(root: Element): { readonly width: number; readonly height: number } | null {
  const length = (name: string) => {
    const value = root.getAttribute(name) ?? '';

    return /%\s*$/.test(value) ? NaN : parseFloat(value);
  };
  const box = (root.getAttribute('viewBox') ?? '').trim().split(/[\s,]+/).map(Number);
  const [width, height] = [length('width'), length('height')];

  return width > 0 && height > 0 ? { width, height } : box.length === 4 && box[2] > 0 && box[3] > 0 ? { width: box[2], height: box[3] } : null;
}

/**
 * Reads a picture for a design: a PNG or JPEG of at most 128 KB, as a data URI.
 *
 * A larger one is drawn smaller until it fits, and a drawing (SVG) becomes a PNG: the overlay's renderer takes no
 * other. The browser draws it as it draws any picture of a page, without running a script in it or loading anything.
 */
export async function readPicture(file: File): Promise<string> {
  const type = /\.svg$/i.test(file.name) ? 'image/svg+xml' : /\.jpe?g$/i.test(file.name) ? 'image/jpeg' : /\.png$/i.test(file.name) ? 'image/png' : file.type;

  if (!['image/svg+xml', 'image/jpeg', 'image/png'].includes(type)) {
    throw new PictureError(`${file.name} is no PNG, JPEG or SVG file.`);
  }

  if (file.size > LARGEST_FILE) {
    throw new PictureError(`${file.name} is larger than 16 MB.`);
  }

  const vector = type === 'image/svg+xml';
  const source = vector ? await scaled(file) : file;
  const url = URL.createObjectURL(source);

  try {
    const image = new Image();

    image.src = url;
    await image.decode().catch(() => {
      throw new PictureError(`${file.name} cannot be read as a picture.`);
    });

    // A small PNG stays as it is: somebody may have made it small with care.
    if (type === 'image/png' && file.size <= LARGEST_PICTURE && Math.max(image.naturalWidth, image.naturalHeight) <= LONGEST_SIDE) {
      return await dataUri(file, type);
    }

    let { width, height } = sizeFor(image.naturalWidth, image.naturalHeight, vector);

    for (let attempt = 0; attempt < ATTEMPTS; attempt++) {
      const picture = await draw(image, width, height, vector ? 'image/png' : type);

      if (picture.size <= LARGEST_PICTURE) {
        return await dataUri(picture, picture.type);
      }

      width = Math.max(1, Math.round(width * STEP));
      height = Math.max(1, Math.round(height * STEP));
    }

    throw new PictureError(`${file.name} cannot be made small enough for a design.`);
  } finally {
    URL.revokeObjectURL(url);
  }
}

/** A drawing that says how large it wants to be drawn. Without, every browser has an idea of its own. */
async function scaled(file: File): Promise<Blob> {
  const drawing = new DOMParser().parseFromString(await file.text(), 'image/svg+xml');
  const root = drawing.documentElement;
  const size = root.localName === 'svg' ? drawingSize(root) : null;

  if (!size) {
    throw new PictureError(`${file.name} is no drawing with a size.`);
  }

  const { width, height } = sizeFor(size.width, size.height, true);

  if (!root.hasAttribute('viewBox')) {
    root.setAttribute('viewBox', `0 0 ${size.width} ${size.height}`);
  }

  root.setAttribute('width', String(width));
  root.setAttribute('height', String(height));

  return new Blob([new XMLSerializer().serializeToString(drawing)], { type: 'image/svg+xml' });
}

async function draw(image: HTMLImageElement, width: number, height: number, type: string): Promise<Blob> {
  const canvas = document.createElement('canvas');

  canvas.width = width;
  canvas.height = height;

  const context = canvas.getContext('2d')!;

  context.imageSmoothingQuality = 'high';
  context.drawImage(image, 0, 0, width, height);

  return new Promise((done, failed) =>
    canvas.toBlob((blob) => (blob ? done(blob) : failed(new PictureError('The picture could not be drawn.'))), type, 0.85),
  );
}

function dataUri(blob: Blob, type: string): Promise<string> {
  return new Promise((done, failed) => {
    const reader = new FileReader();

    reader.onload = () => done(String(reader.result).replace(/^data:[^,]*,/, `data:${type};base64,`));
    reader.onerror = () => failed(new PictureError('The file could not be read.'));
    reader.readAsDataURL(blob);
  });
}
