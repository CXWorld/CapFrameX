import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';
import {
  CaptureHistoryDto,
  CaptureLogEntryDto,
  CaptureProcessesDto,
  CaptureSettingsDto,
  CaptureSettingsPatch,
  CaptureStatusDto,
} from './capture-contracts';

/** The `/api/capture` endpoints. */
@Injectable({ providedIn: 'root' })
export class CaptureClient {
  private readonly http = inject(HttpClient);

  state(): Observable<CaptureStatusDto> {
    return this.http.get<CaptureStatusDto>('/api/capture/state', { context: silently() });
  }

  /** The process list. Reading it keeps the service's frame source running for half a minute. */
  processes(): Observable<CaptureProcessesDto> {
    // Silent: it is asked once a second, and a service that went away is the status bar's news.
    return this.http.get<CaptureProcessesDto>('/api/capture/processes', { context: silently() });
  }

  pin(processId: number): Observable<CaptureProcessesDto> {
    return this.http.put<CaptureProcessesDto>('/api/capture/target', { processId });
  }

  unpin(): Observable<CaptureProcessesDto> {
    return this.http.delete<CaptureProcessesDto>('/api/capture/target');
  }

  ignore(name: string): Observable<CaptureProcessesDto> {
    return this.http.post<CaptureProcessesDto>('/api/capture/ignore', { name });
  }

  unignore(name: string): Observable<CaptureProcessesDto> {
    return this.http.delete<CaptureProcessesDto>(`/api/capture/ignore/${encodeURIComponent(name)}`);
  }

  // Start and stop report their own refusal: "a capture is already running" belongs in the
  // capture's banner, beside the button that was pressed, not in a toast.
  start(): Observable<CaptureStatusDto> {
    return this.http.post<CaptureStatusDto>('/api/capture/start', null, { context: silently() });
  }

  stop(): Observable<CaptureStatusDto> {
    return this.http.post<CaptureStatusDto>('/api/capture/stop', null, { context: silently() });
  }

  history(): Observable<CaptureHistoryDto> {
    return this.http.get<CaptureHistoryDto>('/api/capture/history', { context: silently() });
  }

  resetHistory(): Observable<CaptureHistoryDto> {
    return this.http.delete<CaptureHistoryDto>('/api/capture/history');
  }

  log(): Observable<readonly CaptureLogEntryDto[]> {
    return this.http.get<readonly CaptureLogEntryDto[]>('/api/capture/log', { context: silently() });
  }

  settings(): Observable<CaptureSettingsDto> {
    return this.http.get<CaptureSettingsDto>('/api/capture/settings', { context: silently() });
  }

  patchSettings(patch: CaptureSettingsPatch): Observable<CaptureSettingsDto> {
    return this.http.patch<CaptureSettingsDto>('/api/capture/settings', patch);
  }
}
