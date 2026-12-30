/**
 * What `/api/comparisons` sends and accepts: the comparisons the user saved under a name.
 *
 * Kept apart from `contracts.ts`, as the analysis contracts are, so this track's branch does not
 * touch the shared file; WP-B4 replaces both with generated types. In step with
 * `CapFrameX.Service.Contracts/Comparison/ComparisonSetDtos.cs`.
 */

import { RecordSummaryDto } from './contracts';

/** How the comparison view showed a set. Every field may be missing; the view then uses its default. */
export interface ComparisonOptionsDto {
  metrics?: string[] | null;
  labelFirst?: string | null;
  labelSecond?: string | null;
  sort?: string | null;
  descending?: boolean | null;
  grouped?: boolean | null;
  baseline?: string | null;
  tab?: string | null;
  rangeStart?: number | null;
  rangeEnd?: number | null;
  curve?: string | null;
  samples?: string | null;
}

/** A set as the list of sets shows it. */
export interface ComparisonSetSummaryDto {
  id: string;
  name: string;
  description?: string | null;
  recordCount: number;

  /** How many of its records the library no longer has. */
  missingCount: number;
  revision: number;
  createdAt: string;
  updatedAt: string;
}

/** One record of a set. */
export interface ComparisonSetItemDto {
  recordId: string;
  position: number;

  /** What the user named it in this set. */
  label?: string | null;

  /** What it was called when the set was saved, to name it once it is gone. */
  caption?: string | null;

  /** The record as the library has it now; null where its capture was deleted. */
  record?: RecordSummaryDto | null;
}

/** A set with its records resolved. */
export interface ComparisonSetDto {
  id: string;
  name: string;
  description?: string | null;
  revision: number;
  createdAt: string;
  updatedAt: string;
  options: ComparisonOptionsDto;
  items: ComparisonSetItemDto[];
}

/** One record of a set, as a save names it. */
export interface ComparisonSetItemRequest {
  recordId: string;
  label?: string | null;
  caption?: string | null;
}

export interface CreateComparisonSetRequest {
  name: string;
  items: ComparisonSetItemRequest[];
  description?: string | null;
  options?: ComparisonOptionsDto;
}

/** A field left out is left alone. */
export interface UpdateComparisonSetRequest {
  name?: string;
  description?: string;
  items?: ComparisonSetItemRequest[];
  options?: ComparisonOptionsDto;

  /** The revision the change was made against; a newer one on the service refuses it (409). */
  expectedRevision?: number;
}

/** The comparison section of the settings: what the service remembers about the view. */
export interface ComparisonSettingsDto {
  /** The saved set that was open last, or nothing where none was. */
  lastSetId?: string | null;
}

/** Changes to it. A field left out is left alone, so letting go of the set has a word of its own. */
export interface ComparisonSettingsPatch {
  lastSetId?: string;
  forgetLastSet?: boolean;
}

/** What `comparisons.changed` says. */
export interface ComparisonsChangedDto {
  id: string;
  change: 'created' | 'updated' | 'deleted' | string;
}
