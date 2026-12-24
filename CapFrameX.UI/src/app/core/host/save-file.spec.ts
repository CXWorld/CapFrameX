import { saveFile, wordsFor } from './save-file';

describe('saveFile', () => {
  const file = new Blob(['x']);

  let clicked: string[];

  beforeEach(() => {
    clicked = [];
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push(this.download);
    });
  });

  afterEach(() => {
    delete window.cxHost;
    vi.restoreAllMocks();
  });

  it('is a download in a browser, which says no more', async () => {
    expect(await saveFile(file, 'a.csv')).toEqual({ outcome: 'saved', name: 'a.csv' });
    expect(clicked).toEqual(['a.csv']);
  });

  it('waits for what the desktop host says came of it', async () => {
    const asked: string[] = [];
    let tell: (answer: string | null) => void = () => undefined;

    window.cxHost = {
      files: {
        saved: (name) => {
          // Before the download, or the host would not know whom to tell.
          asked.push(`${name} after ${clicked.length}`);

          return new Promise((done) => (tell = done));
        },
      },
    };

    const said: string[] = [];

    for (const [answer, words] of [
      ['saved:mine.csv', 'Saved mine.csv'],
      ['cancelled', ''],
      ['failed', 'a.csv was not saved'],
      [null, 'a.csv was not saved'],
    ] as const) {
      const waiting = saveFile(file, 'a.csv').then((saved) => said.push(wordsFor(saved)));

      await Promise.resolve();
      const before = said.length;

      tell(answer);
      await waiting;
      expect(said.length).toBe(before + 1);
      expect(said.at(-1)).toBe(words);
    }

    expect(asked).toEqual(['a.csv after 0', 'a.csv after 1', 'a.csv after 2', 'a.csv after 3']);
  });
});
