import { Injectable, Signal, WritableSignal, inject, signal } from '@angular/core';

import { Capabilities } from '../../core/service/capabilities';
import { OverlayClient } from '../../data-access/overlay-client';
import { OverlayEntry } from './overlay-store';

/** How wide the pictures of the list are asked for: twice what the list shows, for a dense display. */
const PICTURE_WIDTH = 136;

/** Those of the templates are looked at to choose one. */
const TEMPLATE_WIDTH = 360;

/** How many are asked for at a time: each is drawn by the service, which has other things to do. */
const AT_A_TIME = 2;

interface Picture {
  readonly revision: string;
  readonly url: WritableSignal<string | null>;
  asked: boolean;
}

/**
 * The small pictures of the designs in the list, kept for the life of the window.
 *
 * One per design and revision, asked for when the list shows the row ({@link want}): a list of
 * thirty designs costs the service what can be seen of it. A changed design gets another picture.
 */
@Injectable({ providedIn: 'root' })
export class OverlayPictures {
  private readonly client = inject(OverlayClient);
  private readonly capabilities = inject(Capabilities);

  private readonly pictures = new Map<string, Picture>();
  private readonly queue: { entry: OverlayEntry; picture: Picture }[] = [];
  private running = 0;

  /** The address of a design's picture; nothing while there is none. */
  of(entry: OverlayEntry): Signal<string | null> {
    return this.picture(entry).url;
  }

  /** Asks for a design's picture, unless it is there or asked for already. */
  want(entry: OverlayEntry): void {
    const picture = this.picture(entry);

    if (!picture.asked && this.capabilities.available('overlay.preview')) {
      picture.asked = true;
      this.queue.push({ entry, picture });
      this.next();
    }
  }

  private picture(entry: OverlayEntry): Picture {
    const known = this.pictures.get(keyOf(entry));

    if (known?.revision === entry.revision) {
      return known;
    }

    const picture: Picture = { revision: entry.revision, url: signal<string | null>(null), asked: false };

    this.pictures.set(keyOf(entry), picture);
    release(known);

    return picture;
  }

  private next(): void {
    while (this.running < AT_A_TIME && this.queue.length > 0) {
      const { entry, picture } = this.queue.shift()!;
      const id = keyOf(entry);

      // The design was changed or deleted while its picture waited.
      if (this.pictures.get(id) !== picture) {
        continue;
      }

      this.running++;
      this.client.preview(entry.template ? { templateId: entry.id, width: TEMPLATE_WIDTH } : { profileId: entry.id, width: PICTURE_WIDTH }).subscribe({
        next: (blob) => {
          if (this.pictures.get(id) === picture) {
            picture.url.set(URL.createObjectURL(blob));
          }
        },
        error: () => {
          // Asked again when the row comes into view the next time.
          picture.asked = false;
          this.done();
        },
        complete: () => this.done(),
      });
    }
  }

  private done(): void {
    this.running--;
    this.next();
  }
}

/** A template may have the id of a design. */
function keyOf(entry: OverlayEntry): string {
  return entry.template ? `template/${entry.id}` : entry.id;
}

/** Gives back a picture nobody shows any more. */
function release(picture: Picture | undefined): void {
  const url = picture?.url();

  if (url) {
    // The row still shows it until the view was drawn again.
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
}
