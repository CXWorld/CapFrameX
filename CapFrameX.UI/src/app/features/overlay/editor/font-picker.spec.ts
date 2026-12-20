import { fontsFor } from './font-picker';

const FONTS = [
  { name: 'Arial', everywhere: false },
  { name: 'Arial Black', everywhere: false },
  { name: 'Bahnschrift', everywhere: true },
  { name: 'Segoe UI', everywhere: true },
];

const found = (search: string) => fontsFor(FONTS, search).map(({ title, choices }) => [title, ...choices.map(({ name }) => name)]);

describe('the fonts for a design', () => {
  it('are offered with those first that look alike on both systems', () => {
    expect(found('')).toEqual([
      ['Alike on Windows and Linux', 'Bahnschrift', 'Segoe UI'],
      ['Others of this PC', 'Arial', 'Arial Black'],
    ]);
  });

  it('are found by every word, and a name nothing has can be taken as it is', () => {
    expect(found('bla ari')).toEqual([
      ['Others of this PC', 'Arial Black'],
      ['Not on this PC', 'bla ari'],
    ]);
    expect(found(' Comic Neue ')).toEqual([['Not on this PC', 'Comic Neue']]);
  });

  it('are not offered twice when somebody types one that is there', () => {
    expect(found('segoe ui')).toEqual([['Alike on Windows and Linux', 'Segoe UI']]);
  });

  it('are written in themselves, with the font of the page for one it does not have', () => {
    expect(fontsFor([{ name: 'A "B"', everywhere: false }], '')[0].choices[0].font).toBe('"A B", var(--cx-font)');
  });
});
