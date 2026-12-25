/** What an import offers, and the one that runs in the service (`RecordImportDto.cs`). */

export interface ImportSourceDto {
  path: string;
  origin: string;

  /** Captures in it that are not in the database yet, and how large their files are together. */
  captureCount: number;
  bytes: number;

  /** About how much they take in the database, where they are packed. */
  databaseBytes: number;

  /** Whether they are in the list already, because the service watches the folder. */
  listed: boolean;
}

export interface ImportSourcesResponse {
  sources: ImportSourceDto[];

  /** Whether the user was asked already. */
  offered: boolean;

  /** What is free on the drive of the database, where that is known. */
  freeBytes?: number | null;
}

export type ImportRunState = 'none' | 'running' | 'finished' | 'cancelled' | 'failed';

export interface ImportFailureDto {
  file: string;

  /** A sentence for the user. */
  reason: string;
}

export interface ImportRunDto {
  state: ImportRunState;

  /** Files it reads; 0 while it looks for them. */
  total: number;
  done: number;
  imported: number;
  alreadyKnown: number;
  failed: number;
  totalBytes: number;
  doneBytes: number;

  /** Whether it waits for a capture that runs. */
  waiting: boolean;

  /** The files it could not use; the first few hundred, and none in the events while it runs. */
  failures: ImportFailureDto[];

  /** Why it ended before its time. */
  error?: string | null;
}
