import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import {
  SensorHistoryDto,
  SensorLeaseDto,
  SensorLeaseRequest,
  SensorSettingsPatch,
  SensorsResponse,
} from './sensor-contracts';

/** The sensor endpoints. */
@Injectable({ providedIn: 'root' })
export class SensorsClient {
  private readonly http = inject(HttpClient);

  catalog(): Observable<SensorsResponse> {
    return this.http.get<SensorsResponse>('/api/sensors');
  }

  change(patch: SensorSettingsPatch): Observable<SensorsResponse> {
    return this.http.patch<SensorsResponse>('/api/sensors', patch);
  }

  refresh(): Observable<SensorsResponse> {
    return this.http.post<SensorsResponse>('/api/sensors/refresh', {});
  }

  /**
   * Silent: a machine without sensors answers 409, which the view already says in its own words,
   * and the renewals of a lease that ran out answer 404, which the store handles by taking a new one.
   */
  acquire(request: SensorLeaseRequest): Observable<SensorLeaseDto> {
    return this.http.post<SensorLeaseDto>('/api/sensors/leases', request, { context: silently() });
  }

  renew(id: string, request: SensorLeaseRequest = {}): Observable<SensorLeaseDto> {
    return this.http.put<SensorLeaseDto>(`/api/sensors/leases/${encodeURIComponent(id)}`, request, {
      context: silently(),
    });
  }

  release(id: string): Observable<void> {
    return this.http.delete<void>(`/api/sensors/leases/${encodeURIComponent(id)}`, { context: silently() });
  }

  history(seconds: number, ids: readonly string[] = []): Observable<SensorHistoryDto> {
    let params = new HttpParams().set('seconds', seconds);

    for (const id of ids) {
      params = params.append('ids', id);
    }

    return this.http.get<SensorHistoryDto>('/api/sensors/history', { params, context: silently() });
  }
}
