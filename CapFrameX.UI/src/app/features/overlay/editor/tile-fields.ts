import { OverlayEditorTileDto } from '../../../data-access/overlay-editor-client';

/**
 * The fields of a tile as the inspector shows them. Which of them a tile has the service says (`editable`); this is
 * what they are called, what they look like, and what an empty one means.
 */
export interface TileField {
  /** Its name in the design. */
  readonly id: string;
  readonly label: string;
  readonly input: 'text' | 'lines' | 'number' | 'choice' | 'rows' | 'switch' | 'reading' | 'readings' | 'picture';

  /** What is drawn without a value of its own, shown in an empty field. Only such a field can be emptied. */
  readonly empty?: string;
  readonly choices?: readonly { readonly value: string | number; readonly label: string }[];

  /** Whether a switch is off unless somebody turned it on. Others are on. */
  readonly off?: boolean;
  readonly minimum?: number;
  readonly maximum?: number;

  /** Whether two of them share a line. */
  readonly half?: boolean;
}

export interface FieldSection {
  readonly id: string;
  readonly title: string;
  readonly fields: readonly TileField[];
}

const choice = (value: string | number, label: string) => ({ value, label });

/** The icons of 1.x's designer, by the character of the icon font a design stores. */
const ICONS = [
  choice('\uE9D9', 'Performance'),
  choice('\uE950', 'Processor'),
  choice('\uE7F4', 'Graphics, display'),
  choice('\uE964', 'Memory'),
  choice('\uE7E8', 'Power'),
  choice('\uE9CA', 'Temperature'),
  choice('\uE823', 'Clock'),
  choice('\uEDA2', 'Storage'),
  choice('\uE968', 'Network'),
  choice('\uE7FC', 'Game'),
  choice('\uE9D2', 'Chart'),
  choice('\uE946', 'Info'),
];

const CONTENT: FieldSection = {
  id: 'content',
  title: '',
  fields: [
    {
      id: 'kind',
      label: 'Shown as',
      input: 'choice',
      choices: [
        choice('metric', 'Reading'),
        choice('bar', 'Bar'),
        choice('gauge', 'Gauge'),
        choice('chart', 'Chart'),
        choice('text', 'Text'),
        choice('icon', 'Icon'),
        choice('runHistory', 'Run history'),
      ],
    },
    { id: 'groupKey', label: 'Reads', input: 'readings' },
    { id: 'groupDisplay', label: 'Shown as', input: 'choice', choices: [choice('metric', 'Numbers'), choice('bar', 'Bars'), choice('heatmap', 'Heatmap')] },
    { id: 'key', label: 'Reads', input: 'reading' },
    { id: 'text', label: 'Text', input: 'lines' },
    { id: 'glyph', label: 'Icon', input: 'choice', choices: ICONS },
    { id: 'dataUri', label: 'Picture', input: 'picture' },
    { id: 'label', label: 'Label', input: 'text' },
    {
      id: 'labelPosition',
      label: 'Label stands',
      input: 'choice',
      half: true,
      choices: [choice('top', 'Above'), choice('left', 'Left'), choice('bottom', 'Below'), choice('none', 'Not shown')],
    },
    { id: 'valueSize', label: 'Size', input: 'number', half: true, minimum: 10, maximum: 128 },
    { id: 'unit', label: 'Unit', input: 'text', half: true },
    { id: 'digits', label: 'Decimals', input: 'choice', half: true, choices: [0, 1, 2, 3].map((digits) => choice(digits, String(digits))) },
    { id: 'valueLines', label: 'Lines', input: 'number', half: true, minimum: 1, maximum: 16 },
    { id: 'minimum', label: 'From', input: 'number', half: true },
    { id: 'maximum', label: 'To', input: 'number', half: true },
    {
      id: 'fit',
      label: 'Fills the tile',
      input: 'choice',
      half: true,
      choices: [choice('contain', 'Whole picture'), choice('cover', 'Cut to fit'), choice('stretch', 'Stretched')],
    },
    { id: 'opacity', label: 'Opacity, 0 to 1', input: 'number', half: true, minimum: 0, maximum: 1 },
  ],
};

/** What a bar, a gauge and a group look like; the first two have fields of one name. */
const SHAPE: Readonly<Record<string, FieldSection>> = {
  bar: {
    id: 'shape',
    title: 'Shape of the bar',
    fields: [
      { id: 'orientation', label: 'Direction', input: 'choice', half: true, choices: [choice('', 'Horizontal'), choice('vertical', 'Vertical')] },
      { id: 'thickness', label: 'Thickness', input: 'number', half: true, empty: '8', minimum: 1, maximum: 128 },
      { id: 'showValue', label: 'Show the number', input: 'switch' },
    ],
  },
  gauge: {
    id: 'shape',
    title: 'Shape of the gauge',
    fields: [
      { id: 'startAngle', label: 'Begins at, degrees', input: 'number', half: true, empty: '135' },
      { id: 'sweepAngle', label: 'Reaches, degrees', input: 'number', half: true, empty: '270', minimum: 1, maximum: 360 },
      { id: 'thickness', label: 'Thickness', input: 'number', half: true, empty: '7', minimum: 1, maximum: 128 },
      { id: 'gaugeValueSize', label: 'Size of the number', input: 'number', half: true, empty: '14', minimum: 10, maximum: 128 },
      { id: 'showValue', label: 'Show the number', input: 'switch' },
    ],
  },
  group: {
    id: 'shape',
    title: 'Arrangement',
    fields: [
      { id: 'groupBarOrientation', label: 'Direction', input: 'choice', half: true, choices: [choice('', 'Horizontal'), choice('vertical', 'Vertical')] },
      { id: 'groupRows', label: 'Rows', input: 'rows', half: true },
      { id: 'groupBarWidth', label: 'Width of a bar', input: 'number', half: true, minimum: 1, maximum: 1600 },
      { id: 'groupBarHeight', label: 'Height of a bar', input: 'number', half: true, minimum: 1, maximum: 4096 },
      { id: 'groupColumns', label: 'Columns', input: 'choice', half: true, choices: Array.from({ length: 32 }, (_, index) => choice(index + 1, String(index + 1))) },
      { id: 'groupWindowSeconds', label: 'Mean of the last, s', input: 'number', half: true, minimum: 1, maximum: 600 },
      { id: 'groupByCoreType', label: 'A row for each sort of core', input: 'switch', off: true },
      { id: 'groupShowValues', label: 'Show the numbers', input: 'switch' },
      { id: 'groupShowLabels', label: 'Show the labels', input: 'switch' },
    ],
  },
};

const MORE: readonly FieldSection[] = [
  {
    id: 'typography',
    title: 'Text',
    fields: [
      { id: 'align', label: 'Aligned', input: 'choice', empty: 'left', choices: [choice('left', 'Left'), choice('center', 'Centred'), choice('right', 'Right')] },
      { id: 'labelSize', label: 'Size of the label', input: 'number', half: true, empty: '13', minimum: 6, maximum: 72 },
      { id: 'unitSize', label: 'Size of the unit', input: 'number', half: true, empty: '13', minimum: 6, maximum: 72 },
    ],
  },
  {
    id: 'number',
    title: 'Number and second reading',
    fields: [
      { id: 'valueScale', label: 'Multiplied by', input: 'number', half: true, empty: '1' },
      { id: 'valueFormat', label: 'Written as', input: 'choice', half: true, empty: 'number', choices: [choice('number', 'Number'), choice('duration', 'Duration')] },
      { id: 'secondaryKey', label: 'Reads as well', input: 'reading' },
      { id: 'separator', label: 'Between both', input: 'text', half: true, empty: ' / ' },
      { id: 'secondaryUnit', label: 'Second unit', input: 'text', half: true, empty: '' },
      { id: 'secondaryDigits', label: 'Second decimals', input: 'number', half: true, empty: 'as the first', minimum: 0, maximum: 6 },
      { id: 'secondaryScale', label: 'Multiplied by', input: 'number', half: true, empty: '1' },
    ],
  },
  {
    id: 'frame',
    title: 'Spacing',
    fields: [
      { id: 'padding', label: 'Padding', input: 'number', half: true, empty: "the design's", minimum: 0, maximum: 40 },
      { id: 'borderWidth', label: 'Border', input: 'number', half: true, empty: '0', minimum: 0, maximum: 32 },
    ],
  },
];

/** The kinds that do not draw their label: it only names them in the list. */
const NAMED = ['container', 'icon', 'image'];

/**
 * What a field of a tile holds. How the bars of a group lie follows from several fields and the width of the tile, so the
 * service says it as it is drawn.
 */
export function valueOf({ fields, group }: Pick<OverlayEditorTileDto, 'fields' | 'group'>, id: string): unknown {
  switch (id) {
    case 'groupKey':
      return group?.readings.key;
    case 'groupRows':
      return group?.bars?.rows;
    case 'groupBarWidth':
      return group?.bars?.width;
    case 'groupBarHeight':
      return group?.bars?.height;
    case 'groupWindowSeconds':
      return fields[id] ?? 10;
    case 'groupColumns':
      return fields[id] ?? 2;
    default:
      return fields[id];
  }
}

/** The sections a tile has something in, each with the fields it has. */
export function sectionsOf(kind: string, editable: readonly string[], which: 'first' | 'more'): readonly FieldSection[] {
  const sections = which === 'first' ? [CONTENT, ...(SHAPE[kind] ? [SHAPE[kind]] : [])] : MORE;

  return sections
    .map((section) => ({
      ...section,
      fields: section.fields
        // The list calls a text by what it says.
        .filter(({ id }) => editable.includes(id) && !(id === 'label' && kind === 'text'))
        .map((field) => (field.id === 'label' && NAMED.includes(kind) ? { ...field, label: 'Name' } : field)),
    }))
    .filter(({ fields }) => fields.length > 0);
}
