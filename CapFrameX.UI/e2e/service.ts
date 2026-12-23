import { existsSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';

/** Where the running service publishes its port and token. */
function runtimeDirectory(): string {
  if (process.platform === 'win32') {
    return join(process.env.LOCALAPPDATA ?? join(homedir(), 'AppData', 'Local'), 'CapFrameX', 'run');
  }

  const runtime = process.env.XDG_RUNTIME_DIR;

  return runtime ? join(runtime, 'capframex') : join(homedir(), '.local', 'state', 'capframex');
}

function read(name: string): string {
  const path = join(runtimeDirectory(), name);

  return existsSync(path) ? readFileSync(path, 'utf8').trim() : '';
}

/**
 * Whether a service is running for these tests to talk to.
 *
 * Only a run on the default port can: the service's guard accepts the origin of port 4200 and no
 * other, so a run that serves the build elsewhere (`CX_E2E_PORT`) would find the token and then be
 * refused with every request. Such a run answers the API itself and leaves the service alone.
 */
export function serviceIsRunning(): boolean {
  const ownPort = Number(process.env['CX_E2E_PORT']) || 0;

  return (ownPort === 0 || ownPort === 4200) && read('service.token') !== '';
}

/** Where the running service answers. */
export function serviceAddress(): string {
  return `http://127.0.0.1:${read('service.port') || '17337'}`;
}

/** Asks the running service something, the way the frontend would. */
export async function api<T>(path: string): Promise<T> {
  const port = read('service.port') || '17337';
  const response = await fetch(`http://127.0.0.1:${port}${path}`, {
    headers: { 'X-CapFrameX-Token': read('service.token') },
  });

  if (!response.ok) {
    throw new Error(`${path} answered ${response.status}`);
  }

  return (await response.json()) as T;
}

/** Changes a setting in the running service, the way the frontend would. */
export async function patch<T>(path: string, body: unknown): Promise<T> {
  const port = read('service.port') || '17337';
  const response = await fetch(`http://127.0.0.1:${port}${path}`, {
    method: 'PATCH',
    headers: { 'X-CapFrameX-Token': read('service.token'), 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });

  if (!response.ok) {
    throw new Error(`${path} answered ${response.status}`);
  }

  return (await response.json()) as T;
}
