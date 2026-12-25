import { HttpClient, HttpErrorResponse, HttpEvent, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { silently } from '../core/http/silent';

/**
 * Captures as files of CapFrameX 1.x: one by its record, several or all of them as a ZIP archive.
 *
 * Silent, because whoever exports says in place what came of it.
 */
@Injectable({ providedIn: 'root' })
export class RecordFilesClient {
  private readonly http = inject(HttpClient);

  one(id: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`/api/records/${id}/file`, { context: silently(), responseType: 'blob', observe: 'response' });
  }

  /** With how much has come so far: the service makes the archive while it sends it, and nobody knows its size before the end. */
  archive(ids: readonly string[] | null): Observable<HttpEvent<Blob>> {
    return this.http.post('/api/records/export', ids === null ? {} : { ids }, {
      context: silently(),
      responseType: 'blob',
      observe: 'events',
      reportProgress: true,
    });
  }
}

/** What the service calls the file of an answer; nothing where it does not say. */
export function fileNameOf(answer: HttpResponse<unknown>): string | null {
  const said = answer.headers.get('Content-Disposition') ?? '';
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(said)?.[1];

  if (encoded) {
    try {
      return decodeURIComponent(encoded);
    } catch {
      // The plain one is there as well.
    }
  }

  return /filename="?([^";]+)"?/i.exec(said)?.[1] ?? null;
}

/** A refusal of a route that answers with a file: its words come as a file too. */
export async function readRefusal(failure: HttpErrorResponse): Promise<HttpErrorResponse> {
  if (!(failure.error instanceof Blob)) {
    return failure;
  }

  let error: unknown = null;

  try {
    error = JSON.parse(await failure.error.text());
  } catch {
    // No words, then. The status says something too.
  }

  return new HttpErrorResponse({ error, headers: failure.headers, status: failure.status, statusText: failure.statusText, url: failure.url ?? undefined });
}
