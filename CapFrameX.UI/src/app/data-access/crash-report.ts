/** What the service has kept of an end with an error, in step with `CapFrameX.Service.Contracts/Crashes` by hand. All of it would be sent, and nothing else. */
export interface CrashReportDto {
  readonly reportId: string;
  readonly createdUtc: string;
  readonly appVersion: string;

  /** What ended: `service`, or `desktop` for the program with the window. */
  readonly component: string;
  readonly os: string;

  /** The error with its stack. */
  readonly error: string;

  /** The end of the log before it. */
  readonly log: string;
}
