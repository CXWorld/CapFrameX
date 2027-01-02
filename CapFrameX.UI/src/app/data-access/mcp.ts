/** The MCP server, over which an AI assistant can use CapFrameX. */
export interface McpSettingsDto {
  /** Whether it answers. */
  enabled: boolean;

  /** What a client has to send; nothing until it was switched on for the first time. */
  accessToken: string | null;
}

/** What to change about it. */
export interface McpSettingsPatch {
  enabled?: boolean;

  /** Makes a new access token. Clients with the old one are then refused. */
  renewToken?: boolean;
}
