import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { ImportRunDto } from './import-contracts';

/**
 * The import of captures into the database, which runs in the service.
 *
 * Silent, because whoever starts one says in place what came of it.
 */
@Injectable({ providedIn: 'root' })
export class ImportClient {
  private readonly http = inject(HttpClient);

  /** How far it is, or what came of the last one. */
  run(): Observable<ImportRunDto> {
    return this.http.get<ImportRunDto>('/api/records/import/run', { context: silently() });
  }

  /** Starts one: of a folder the user named, or of everything the service suggests, which the page then does not name. */
  start(path?: string): Observable<ImportRunDto> {
    return this.http.post<ImportRunDto>('/api/records/import/run', path === undefined ? {} : { path }, { context: silently() });
  }

  /** Stops it. What was imported stays. */
  cancel(): Observable<ImportRunDto> {
    return this.http.post<ImportRunDto>('/api/records/import/run/cancel', {}, { context: silently() });
  }

  /** Forgets what came of it. */
  dismiss(): Observable<ImportRunDto> {
    return this.http.delete<ImportRunDto>('/api/records/import/run', { context: silently() });
  }
}
