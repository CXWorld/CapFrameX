import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';

import { silently } from '../core/http/silent';
import {
  OverlayImportDto,
  OverlayPicture,
  OverlayPresetsResponse,
  OverlayPreviewLayoutDto,
  OverlayPreviewRequest,
  OverlayProfileDto,
  OverlayProfilesResponse,
  OverlayStateDto,
  OverlayWaysResponse,
} from './overlay-contracts';

/**
 * The `/api/overlay` endpoints.
 *
 * All of them silent: what the service refuses is said where it was asked for - under the name in
 * a dialog, above the preview, in the picture's place - and a service that went away is the status
 * bar's news.
 */
@Injectable({ providedIn: 'root' })
export class OverlayClient {
  private readonly http = inject(HttpClient);

  presets(): Observable<OverlayPresetsResponse> {
    return this.http.get<OverlayPresetsResponse>('/api/overlay/presets', { context: silently() });
  }

  /** The ways of the overlay to the screen, and the displays, there are on this PC. */
  ways(): Observable<OverlayWaysResponse> {
    return this.http.get<OverlayWaysResponse>('/api/overlay/ways', { context: silently() });
  }

  profiles(): Observable<OverlayProfilesResponse> {
    return this.http.get<OverlayProfilesResponse>('/api/overlay/profiles', { context: silently() });
  }

  profile(id: string): Observable<OverlayProfileDto> {
    return this.http.get<OverlayProfileDto>(route(id), { context: silently() });
  }

  /** Makes a profile of a copy: of another profile, or of a shipped design. */
  copy(id: string, name: string): Observable<OverlayProfileDto> {
    return this.http.post<OverlayProfileDto>('/api/overlay/profiles', { copyOf: id, name }, { context: silently() });
  }

  /** Makes a profile that begins with a template. */
  begin(template: string, name: string): Observable<OverlayProfileDto> {
    return this.http.post<OverlayProfileDto>('/api/overlay/profiles', { template, name }, { context: silently() });
  }

  /**
   * Makes a profile of a design file, under the design's own name.
   *
   * The file's text goes out as it is: read and written again, a number could lose its digits.
   *
   * @param design The text of the file, which has to be JSON.
   * @param fit Whether a design of another PC reads this one afterwards.
   */
  create(design: string, fit = false): Observable<OverlayProfileDto> {
    return this.http.post<OverlayProfileDto>('/api/overlay/profiles', `{"design":${design},"fit":${fit}}`, {
      context: silently(),
      headers: { 'Content-Type': 'application/json' },
    });
  }

  /** Says what importing a design file here comes to. Nothing is saved. */
  lookAt(design: string): Observable<OverlayImportDto> {
    return this.http.post<OverlayImportDto>('/api/overlay/import', `{"design":${design}}`, {
      context: silently(),
      headers: { 'Content-Type': 'application/json' },
    });
  }

  rename(id: string, name: string): Observable<OverlayProfileDto> {
    return this.http.patch<OverlayProfileDto>(route(id), { name }, { context: silently() });
  }

  remove(id: string): Observable<void> {
    return this.http.delete<void>(route(id), { context: silently() });
  }

  state(): Observable<OverlayStateDto> {
    return this.http.get<OverlayStateDto>('/api/overlay/state', { context: silently() });
  }

  /** Applies a design, shows or hides it; an empty id ends the overlay. */
  setActive(request: { profileId?: string; visible?: boolean }): Observable<OverlayStateDto> {
    return this.http.post<OverlayStateDto>('/api/overlay/active', request, { context: silently() });
  }

  preview(request: OverlayPreviewRequest): Observable<Blob> {
    return this.http.post('/api/overlay/preview', request, { context: silently(), responseType: 'blob' });
  }

  /** The same picture, with the game a live one shows. */
  picture(request: OverlayPreviewRequest): Observable<OverlayPicture> {
    return this.http.post('/api/overlay/preview', request, { context: silently(), responseType: 'blob', observe: 'response' }).pipe(
      map(({ body, headers }) => ({ png: body!, game: decodeURIComponent(headers.get('CapFrameX-Preview-Game') ?? '') || null })),
    );
  }

  layout(request: OverlayPreviewRequest): Observable<OverlayPreviewLayoutDto> {
    return this.http.post<OverlayPreviewLayoutDto>('/api/overlay/preview/layout', request, { context: silently() });
  }
}

function route(id: string): string {
  return `/api/overlay/profiles/${encodeURIComponent(id)}`;
}
