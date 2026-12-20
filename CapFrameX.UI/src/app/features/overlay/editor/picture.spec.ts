import { drawingSize, sizeFor } from './picture';

const drawing = (attributes: string) => new DOMParser().parseFromString(`<svg xmlns="http://www.w3.org/2000/svg" ${attributes}/>`, 'image/svg+xml').documentElement;

describe('a picture for a design', () => {
  it('is no larger than 1024 pixels, and a drawing as large as that', () => {
    expect(sizeFor(2048, 512, false)).toEqual({ width: 1024, height: 256 });
    expect(sizeFor(200, 100, false)).toEqual({ width: 200, height: 100 });
    expect(sizeFor(20, 10, true)).toEqual({ width: 1024, height: 512 });
    expect(sizeFor(5000, 1, false)).toEqual({ width: 1024, height: 1 });
  });

  it('has the size a drawing gives itself', () => {
    expect(drawingSize(drawing('width="30mm" height="10mm"'))).toEqual({ width: 30, height: 10 });
    expect(drawingSize(drawing('viewBox="5, 5 60,20"'))).toEqual({ width: 60, height: 20 });
    expect(drawingSize(drawing('width="100%" height="50" viewBox="0 0 6 2"'))).toEqual({ width: 6, height: 2 });
    expect(drawingSize(drawing('width="0" height="5"'))).toBeNull();
    expect(drawingSize(drawing(''))).toBeNull();
  });
});
