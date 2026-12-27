import { HttpClient, HttpEvent } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { ShareRequest, SharedFileDto, SharedImportDto } from './share-contracts';

/**
 * Captures from one user to another in a file (`/api/share`).
 *
 * The service gets the content of a file and never a path: what it reads, the user has handed to this page.
 *
 * Silent, because whoever shares or opens says in place what came of it.
 */
@Injectable({ providedIn: 'root' })
export class ShareClient {
  private readonly http = inject(HttpClient);

  /** With how much has come so far, as an export has it. */
  make(request: ShareRequest): Observable<HttpEvent<Blob>> {
    return this.http.post('/api/share', request, { context: silently(), responseType: 'blob', observe: 'events', reportProgress: true });
  }

  look(file: Blob): Observable<SharedFileDto> {
    return this.http.post<SharedFileDto>('/api/share/look', bytes(file), { context: silently() });
  }

  take(file: Blob, captures: readonly number[], comparison: boolean): Observable<SharedImportDto> {
    return this.http.post<SharedImportDto>('/api/share/import', bytes(file), { context: silently(), params: { captures: [...captures], comparison } });
  }
}

/** The file without a type of its own: a browser takes a capture for a form or a text otherwise, and says so to the service. */
function bytes(file: Blob): Blob {
  return new Blob([file], { type: 'application/octet-stream' });
}
