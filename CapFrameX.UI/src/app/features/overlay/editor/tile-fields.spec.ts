import { OverlayGroupDto } from '../../../data-access/overlay-editor-client';
import { sectionsOf, valueOf } from './tile-fields';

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

  it('say of a group what is drawn, which is more than the design holds', () => {
    const bars = { width: 40, drawnWidth: 32, height: 8, columns: 4, rows: 2, rowChoices: [1, 2, 4] };
    const group = { readings: { key: 'role:cpu-loads', name: 'Loads' }, members: [], bars, canFit: false } satisfies OverlayGroupDto;
    const tile = { fields: { groupDisplay: 'bar' }, group };

    expect(['groupKey', 'groupRows', 'groupBarWidth', 'groupBarHeight', 'groupWindowSeconds', 'groupDisplay'].map((id) => valueOf(tile, id))).toEqual(['role:cpu-loads', 2, 40, 8, 10, 'bar']);
    expect(valueOf({ fields: { groupColumns: 3 }, group: null }, 'groupColumns')).toBe(3);
    expect(fields('group', ['label', 'groupKey', 'groupDisplay', 'groupRows', 'groupShowLabels'])).toEqual([
      ['content', 'Reads', 'Shown as', 'Label'],
      ['shape', 'Rows', 'Show the labels'],
    ]);
  });

  it('has what a chart follows among its own fields, not among the readings', () => {
    const sections = sectionsOf('chart', ['kind', 'label', 'key', 'showBorder'], 'first');

    expect(sections.map(({ title, fields }) => [title, ...fields.map(({ id, input }) => `${id}:${input}`)])).toEqual([
      ['', 'kind:choice', 'label:text'],
      ['Look of the chart', 'key:choice', 'showBorder:switch'],
    ]);
  });

  it('has the room a tile takes where the design arranges its tiles itself', () => {
    expect(sectionsOf('metric', ['label', 'columnSpan'], 'first').at(-1)?.fields.map(({ id }) => id)).toEqual(['columnSpan']);
    expect(sectionsOf('metric', ['label'], 'first')).toHaveLength(1);
  });
});
