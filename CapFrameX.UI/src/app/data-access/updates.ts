/** What the service says about updates of CapFrameX, kept in step with `CapFrameX.Service.Contracts/Updates` by hand. */

/** What the updates are at. */
export type UpdateState = 'unavailable' | 'unknown' | 'checking' | 'current' | 'available' | 'downloading' | 'ready' | 'installing' | 'failed';

export interface UpdateReleaseDto {
  version: string;
  beta: boolean;
  releasedAt: string | null;
  summary: string | null;
  highlights: string[];

  /** How much there is to download, in bytes. */
  size: number;

  /** Whether it is older than the version that runs. */
  older: boolean;
}

export interface UpdatesDto {
  state: UpdateState;

  /** The version that runs. */
  installed: string;

  /** Why, in a sentence, where the state does not say it all. */
  detail: string | null;

  /** The release the state is about. */
  release: UpdateReleaseDto | null;

  /** While it is downloaded: how much of it is here. */
  percent: number | null;
  checkedAt: string | null;

  /** Every other version that can be installed, the newest first. */
  releases: UpdateReleaseDto[] | null;

  /** Whether the update server answered the last look: nothing before the first one has ended, and unchanged while the next one runs. */
  serverReachable: boolean | null;
}

/** Whether the service looks for updates by itself, and for which. */
export interface UpdateSettingsDto {
  automatic: boolean;
  betas: boolean;
}
