import { TestBed } from '@angular/core/testing';

import { DESKTOP, DesktopInfo, DesktopKind } from './desktop';
import { Skin, skinFor } from './skin';

function desktop(kind: DesktopKind, accentColor: string | null = null): DesktopInfo {
  return {
    desktop: kind,
    titleBar: 'system',
    accentColor,
    windowButtons: ['minimize', 'maximize', 'close'],
    windowButtonsSide: 'right',
  };
}

describe('Skin', () => {
  const root = document.documentElement;

  function create(info: DesktopInfo): Skin {
    TestBed.configureTestingModule({ providers: [{ provide: DESKTOP, useValue: info }] });

    const skin = TestBed.inject(Skin);
    TestBed.tick();

    return skin;
  }

  beforeEach(() => {
    localStorage.clear();
    root.removeAttribute(Skin.Attribute);
    root.style.removeProperty('--cx-accent');
  });

  it('gives every desktop it knows a look of its own, and the others the uniform one', () => {
    expect(skinFor('windows')).toBe('windows');
    expect(skinFor('gnome')).toBe('gnome');
    expect(skinFor('kde')).toBe('kde');
    expect(skinFor('unknown')).toBe('cx');
  });

  it('adapts to the desktop unless told otherwise, and tells the stylesheet', () => {
    const skin = create(desktop('gnome'));

    expect(skin.name()).toBe('gnome');
    expect(root.getAttribute(Skin.Attribute)).toBe('gnome');
  });

  it('wears the uniform look once adapting is turned off', () => {
    const skin = create(desktop('kde'));

    skin.setAdapt(false);
    TestBed.tick();

    expect(skin.name()).toBe('cx');
    expect(root.getAttribute(Skin.Attribute)).toBe('cx');
  });

  it('starts the next time with what it was last told', () => {
    // The setting is the service's and arrives after the first paint. Without this the window
    // would open adapted and change its look a moment later, at every start.
    localStorage.setItem(Skin.StorageKey, 'false');

    expect(create(desktop('gnome')).name()).toBe('cx');
  });

  it('takes the accent the user chose for a Linux desktop', () => {
    create(desktop('gnome', '#26a269'));

    expect(root.style.getPropertyValue('--cx-accent')).toBe('#26a269');
  });

  it('keeps its own accent on Windows and in the uniform look', () => {
    // Their accent tints are fixed values, not mixed from the accent: a foreign fill colour under
    // them would not match the text and lines drawn beside it.
    create(desktop('windows', '#e81123'));

    expect(root.style.getPropertyValue('--cx-accent')).toBe('');
  });

  it('drops the desktop accent again when adapting is turned off', () => {
    const skin = create(desktop('kde', '#f67400'));

    skin.setAdapt(false);
    TestBed.tick();

    expect(root.style.getPropertyValue('--cx-accent')).toBe('');
  });
});
