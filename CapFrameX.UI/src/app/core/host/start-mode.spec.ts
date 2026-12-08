import { readStartMode } from './start-mode';

describe('readStartMode', () => {
  it('takes the mode the host names', () => {
    expect(readStartMode({ mode: 'capture' }, '')).toBe('capture');
  });

  it('prefers the host over the address', () => {
    expect(readStartMode({ mode: 'overlay' }, '?cx-mode=capture')).toBe('overlay');
  });

  it('lets the address name one where there is no host', () => {
    expect(readStartMode(undefined, '?cx-mode=Capture')).toBe('capture');
  });

  it('names none when nobody did', () => {
    expect(readStartMode(undefined, '')).toBeNull();
    expect(readStartMode({ mode: '  ' }, '')).toBeNull();
  });
});
