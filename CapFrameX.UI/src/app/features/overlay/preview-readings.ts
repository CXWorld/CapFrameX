import { Injectable, signal } from '@angular/core';

/** What the preview of a design shows: a PC that does well, one that overheats, or this one. */
export type ReadingsKind = 'sample' | 'stress' | 'live';

/** The choice of the readings, one for the overlay view and the editor: who looks at his own PC goes on doing so there. */
@Injectable({ providedIn: 'root' })
export class PreviewReadings {
  private readonly kind = signal<ReadingsKind>('sample');
  readonly chosen = this.kind.asReadonly();

  choose(kind: string): void {
    this.kind.set(kind as ReadingsKind);
  }
}
