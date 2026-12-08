import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { RecordDetailDto, RecordEdit } from './contracts';

/**
 * Reading, changing and deleting one record from a dialog.
 *
 * The same endpoints as `RecordsClient`, but silent: a dialog says in place what went wrong, next
 * to the field or the button that caused it, and the same failure in the status bar as well would
 * say it twice.
 */
@Injectable({ providedIn: 'root' })
export class RecordChangesClient {
  private readonly http = inject(HttpClient);

  detail(id: string): Observable<RecordDetailDto> {
    return this.http.get<RecordDetailDto>(`/api/records/${id}`, { context: silently() });
  }

  edit(id: string, patch: RecordEdit): Observable<RecordDetailDto> {
    return this.http.patch<RecordDetailDto>(`/api/records/${id}`, patch, { context: silently() });
  }

  /** Moves the capture to the platform's trash and drops the record. */
  remove(id: string): Observable<void> {
    return this.http.delete<void>(`/api/records/${id}`, { context: silently() });
  }
}
