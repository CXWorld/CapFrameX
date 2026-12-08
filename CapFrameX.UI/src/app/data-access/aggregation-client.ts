import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { AggregationOptions, AggregationPreviewDto, AggregationRequest, AggregationSavedDto } from './aggregation-contracts';

/** The `/api/aggregation` endpoints, and the aggregation section of the settings. */
@Injectable({ providedIn: 'root' })
export class AggregationClient {
  private readonly http = inject(HttpClient);

  // Both report their own failure, in the view beside what caused it: "this capture is of another
  // game" belongs next to the table, not in the status bar.
  preview(request: AggregationRequest): Observable<AggregationPreviewDto> {
    return this.http.post<AggregationPreviewDto>('/api/aggregation/preview', request, { context: silently() });
  }

  save(request: AggregationRequest): Observable<AggregationSavedDto> {
    return this.http.post<AggregationSavedDto>('/api/aggregation', request, { context: silently() });
  }

  /** Keeps a changed option, as 1.x keeps the aggregation settings. */
  remember(options: Partial<AggregationOptions>): Observable<unknown> {
    return this.http.patch('/api/settings', { aggregation: options });
  }
}
