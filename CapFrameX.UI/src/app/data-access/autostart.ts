/**
 * Whether the service starts with the system (`GET` and `PUT /api/app/autostart`).
 *
 * Kept by the system and not among the settings: Windows' Task Scheduler has it, so there is one place that knows.
 */
export interface AutostartDto {
  enabled: boolean;

  /** Whether this installation can be started with the system. */
  available: boolean;

  /** Why it cannot, in words to show. */
  reason: string | null;
}
