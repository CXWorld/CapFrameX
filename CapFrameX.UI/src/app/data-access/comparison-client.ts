import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import { AnalysisDetailsDto, AnalysisSeriesDto, MetricInfoDto } from './analysis-contracts';
import {
  ComparisonSetDto,
  ComparisonSetSummaryDto,
  ComparisonSettingsPatch,
  CreateComparisonSetRequest,
  UpdateComparisonSetRequest,
} from './comparison-contracts';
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

  /* The saved sets. The changes are silent: the dialog that asked for one says why it failed. */

  sets(): Observable<ComparisonSetSummaryDto[]> {
    return this.http.get<ComparisonSetSummaryDto[]>('/api/comparisons');
  }

  set(id: string): Observable<ComparisonSetDto> {
    return this.http.get<ComparisonSetDto>(`/api/comparisons/${encodeURIComponent(id)}`, { context: silently() });
  }

  createSet(request: CreateComparisonSetRequest): Observable<ComparisonSetDto> {
    return this.http.post<ComparisonSetDto>('/api/comparisons', request, { context: silently() });
  }

  updateSet(id: string, request: UpdateComparisonSetRequest): Observable<ComparisonSetDto> {
    return this.http.patch<ComparisonSetDto>(`/api/comparisons/${encodeURIComponent(id)}`, request, { context: silently() });
  }

  duplicateSet(id: string, name: string): Observable<ComparisonSetDto> {
    return this.http.post<ComparisonSetDto>(`/api/comparisons/${encodeURIComponent(id)}/duplicate`, { name }, { context: silently() });
  }

  deleteSet(id: string): Observable<void> {
    return this.http.delete<void>(`/api/comparisons/${encodeURIComponent(id)}`, { context: silently() });
  }

  /**
   * Tells the service which set is open, or that none is, so the view opens it again after a
   * restart. Silent: it is the view's bookkeeping, and a service that cannot keep it costs the
   * user nothing they asked for.
   */
  rememberSet(id: string | null): Observable<unknown> {
    const comparison: ComparisonSettingsPatch = id === null ? { forgetLastSet: true } : { lastSetId: id };

    return this.http.patch('/api/settings', { comparison }, { context: silently() });
  }
}
