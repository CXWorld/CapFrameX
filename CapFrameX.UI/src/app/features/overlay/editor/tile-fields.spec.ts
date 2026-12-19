import { sectionsOf } from './tile-fields';

const fields = (kind: string, editable: string[], which: 'first' | 'more' = 'first') =>
  sectionsOf(kind, editable, which).map(({ id, fields: list }) => [id, ...list.map(({ label }) => label)]);

describe('the fields of a tile', () => {
  it('are those the service says it has', () => {
    expect(fields('gauge', ['kind', 'label', 'key', 'thickness', 'padding'])).toEqual([
      ['content', 'Shown as', 'Reads', 'Label'],
      ['shape', 'Thickness'],
    ]);
    expect(fields('gauge', ['kind', 'padding'], 'more')).toEqual([['frame', 'Padding']]);
    expect(fields('container', [])).toEqual([]);
  });

  it('call a label what it is for', () => {
    expect(fields('image', ['label', 'opacity'])).toEqual([['content', 'Name', 'Opacity, 0 to 1']]);
    expect(fields('text', ['label', 'text'])).toEqual([['content', 'Text']]);
  });
});
