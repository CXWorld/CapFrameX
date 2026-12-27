import { CreateComparisonSetRequest } from './comparison-contracts';

/** What to put into a file for somebody else. */
export interface ShareRequest {
  ids?: readonly string[];
  title?: string;
  note?: string;
  comparison?: CreateComparisonSetRequest;
}

/** A capture in such a file. */
export interface SharedCaptureDto {
  /** Its place in the file, by which an import names it. */
  index: number;
  file: string;
  gameName?: string | null;
  processName?: string | null;
  capturedAt?: string | null;
  durationSeconds: number;
  runCount: number;
  frameCount: number;
  processor?: string | null;
  gpu?: string | null;
  comment?: string | null;
  averageFps?: number | null;
  p1Fps?: number | null;
  sparkline?: number[] | null;

  /** The record that has this capture already. */
  recordId?: string | null;

  /** Why it cannot be taken over. */
  problem?: string | null;
}

/** What is in such a file. */
export interface SharedFileDto {
  title?: string | null;
  note?: string | null;
  createdAt?: string | null;
  createdBy?: string | null;
  captures: SharedCaptureDto[];
  comparison?: { name: string; description?: string | null; captureCount: number } | null;
}

/** What was taken over from it. */
export interface SharedImportDto {
  imported: number;
  alreadyKnown: number;
  failed: number;
  errors: string[];

  /** The records of all that are there now, in the file's order. */
  recordIds: string[];
  comparisonId?: string | null;
  comparisonName?: string | null;
}
