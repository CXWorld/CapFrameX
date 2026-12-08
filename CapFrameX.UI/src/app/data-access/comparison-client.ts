import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { AnalysisDetailsDto, AnalysisSeriesDto, MetricInfoDto } from './analysis-contracts';
import { RecordDetailDto } from './contracts';

/**
 * What the comparison view reads about its records.
 *
 * The records' own endpoints, asked once per chosen record and side by side: the service has no
 * endpoint that answers for several records at once, and needs none - eight analyses in parallel
 * arrive as fast as one.
 *
 * Silent, because a comparison says in the row of the record what went wrong with that record - a
 * capture whose file is gone - and the status bar would say it again for every one of them.
 */
@Injectable({ providedIn: 'root' })
export class ComparisonClient {
  private readonly http = inject(HttpClient);

  /** Anything under `/api/records/...`, by the address the view built. */
  detail(address: string): Observable<RecordDetailDto> {
    return this.http.get<RecordDetailDto>(address, { context: silently() });
  }

  analysis(address: string): Observable<AnalysisDetailsDto> {
    return this.http.get<AnalysisDetailsDto>(address, { context: silently() });
  }

  series(address: string): Observable<AnalysisSeriesDto> {
    return this.http.get<AnalysisSeriesDto>(address, { context: silently() });
  }

  /** The metrics the service computes, as a picker offers them. */
  metrics(): Observable<MetricInfoDto[]> {
    return this.http.get<MetricInfoDto[]>('/api/analysis/metrics');
  }
}
