import { readDesktop } from './desktop';

const WINDOWS = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36';
const LINUX = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36';

describe('readDesktop', () => {
  it('takes the desktop the host reports', () => {
    const desktop = readDesktop({ desktop: 'kde', titleBar: 'system' }, { userAgent: LINUX, search: '' });

    expect(desktop.desktop).toBe('kde');
    expect(desktop.titleBar).toBe('system');
  });

  it('recognises Windows from the browser alone', () => {
    expect(readDesktop(undefined, { userAgent: WINDOWS, search: '' }).desktop).toBe('windows');
  });

  it('does not guess between the Linux desktops', () => {
    // A browser says "Linux" and nothing more. Guessing GNOME would dress a Plasma user's window
    // in the wrong look, which is worse than the uniform one.
    expect(readDesktop(undefined, { userAgent: LINUX, search: '' }).desktop).toBe('unknown');
  });

  it('lets the address name a desktop where there is no host', () => {
    const desktop = readDesktop(undefined, { userAgent: LINUX, search: '?cx-desktop=gnome&cx-titlebar=custom' });

    expect(desktop.desktop).toBe('gnome');
    expect(desktop.titleBar).toBe('custom');
  });

  it('believes the host over the address', () => {
    const desktop = readDesktop({ desktop: 'gnome' }, { userAgent: LINUX, search: '?cx-desktop=kde' });

    expect(desktop.desktop).toBe('gnome');
  });

  it('ignores a desktop it has no look for', () => {
    expect(readDesktop({ desktop: 'cosmic' }, { userAgent: LINUX, search: '' }).desktop).toBe('unknown');
  });

  it('leaves the title bar to the system unless told that the page draws it', () => {
    // A browser tab has a frame of its own; window buttons inside it would close nothing.
    expect(readDesktop(undefined, { userAgent: WINDOWS, search: '' }).titleBar).toBe('system');
    expect(readDesktop({ titleBar: 'nonsense' }, { userAgent: WINDOWS, search: '' }).titleBar).toBe('system');
  });

  it('keeps an accent colour only if it is one', () => {
    const read = (accentColor: string) => readDesktop({ accentColor }, { userAgent: LINUX, search: '' }).accentColor;

    expect(read('#3584E4')).toBe('#3584e4');
    expect(read('26a269')).toBe('#26a269');
    expect(read('url(javascript:alert(1))')).toBeNull();
    expect(read('#fff')).toBeNull();
  });

  it('shows the window buttons the desktop shows, in its order', () => {
    const desktop = readDesktop(
      { windowButtons: ['close', 'shade', 'minimize'], windowButtonsSide: 'left' },
      { userAgent: LINUX, search: '' },
    );

    expect(desktop.windowButtons).toEqual(['close', 'minimize']);
    expect(desktop.windowButtonsSide).toBe('left');
  });

  it('never leaves a window without a way to close it', () => {
    const desktop = readDesktop({ windowButtons: [] }, { userAgent: LINUX, search: '' });

    expect(desktop.windowButtons).toEqual(['minimize', 'maximize', 'close']);
    expect(desktop.windowButtonsSide).toBe('right');
  });
});
