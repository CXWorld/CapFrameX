import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { ImportResultDto } from './contracts';

/**
 * Importing captures that exist elsewhere into the library.
 *
 * Silent, because the record list's offer says in place what an import did and what failed.
 * The suggestions themselves are read as a resource where they are shown.
 */
@Injectable({ providedIn: 'root' })
export class ImportClient {
  private readonly http = inject(HttpClient);

  /** Imports every capture in a folder and the folders below it. */
  importFolder(path: string): Observable<ImportResultDto> {
    return this.http.post<ImportResultDto>('/api/records/import', { path, recursive: true }, { context: silently() });
  }
}
