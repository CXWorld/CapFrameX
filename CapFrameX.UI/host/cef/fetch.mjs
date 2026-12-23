/**
 * Fetches the CEF package the host is built with, and nothing else.
 *
 *   node CapFrameX.UI/host/cef/fetch.mjs
 *
 * Which one is in pin.json, beside this file. There is no parameter for another version, file or address on purpose: what is
 * unpacked here becomes part of a program that talks to a service with administrator rights. Nothing is unpacked before size and
 * both hashes are right, and nothing of it is committed (`package/` is ignored by git).
 */
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, renameSync, rmSync } from 'node:fs';
import { open } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const SOURCE = 'https://cef-builds.spotifycdn.com/';

/** More than any package of CEF's minimal kind has. */
const LARGEST = 400 * 1024 * 1024;

/** The program for archives that Windows and Linux bring along. On Windows by its full path: Git has another `tar`, without xz. */
const TAR = process.platform === 'win32' ? join(process.env.SystemRoot ?? 'C:\\Windows', 'System32', 'tar.exe') : 'tar';

/** Fetches `pin.file` into `folder` and answers with its path; throws, and leaves nothing behind, where it is not the pinned one. */
export async function fetchPinned(pin, folder, source = SOURCE) {
  if (!/^[A-Za-z0-9_.+-]+\.tar\.xz$/.test(pin.file) || !/^[0-9a-f]{40}$/.test(pin.sha1)) {
    throw new Error('The pin names no package.');
  }

  const path = join(folder, pin.file);
  const part = `${path}.part`;
  const response = await fetch(new URL(encodeURIComponent(pin.file), source), { redirect: 'error' });

  if (response.status !== 200 || !response.body) {
    throw new Error(`${source} answered with ${response.status}.`);
  }

  const sha1 = createHash('sha1');
  const sha256 = createHash('sha256');
  const limit = pin.size ?? LARGEST;
  let size = 0;

  mkdirSync(folder, { recursive: true });
  const file = await open(part, 'wx');

  try {
    for await (const chunk of response.body) {
      size += chunk.length;

      if (size > limit) {
        throw new Error(`The file is larger than the ${limit} bytes of the pin.`);
      }

      sha1.update(chunk);
      sha256.update(chunk);
      await file.writeFile(chunk);
    }

    const found = { size, sha1: sha1.digest('hex'), sha256: sha256.digest('hex') };

    for (const name of ['size', 'sha1', 'sha256']) {
      if (pin[name] !== undefined && pin[name] !== found[name]) {
        throw new Error(`Not the pinned file: its ${name} is ${found[name]}, the pin has ${pin[name]}.`);
      }
    }

    await file.close();
    renameSync(part, path);

    return { path, ...found };
  } catch (error) {
    await file.close().catch(() => undefined);
    rmSync(part, { force: true });
    throw error;
  }
}

/** Unpacks it into a folder that must not be there yet, whose one entry is the package's own folder. */
export function unpack(path, into) {
  mkdirSync(into);

  const done = spawnSync(TAR, ['-xf', path, '-C', into, '--strip-components=1'], { stdio: ['ignore', 'inherit', 'inherit'] });

  if (done.status !== 0 || !existsSync(join(into, 'include', 'cef_version.h'))) {
    rmSync(into, { recursive: true, force: true });
    throw new Error('The package could not be unpacked, or is no CEF.');
  }
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const pins = JSON.parse(readFileSync(join(here, 'pin.json'), 'utf8'));
  const pin = pins[`${process.platform}-${process.arch}`];
  const packages = join(here, 'package');
  const into = join(packages, pins.version);

  if (process.argv.length > 2) {
    console.error('It takes no parameters. What it fetches is in pin.json.');
    process.exitCode = 2;
  } else if (!pin) {
    console.error(`There is no pinned CEF for ${process.platform}-${process.arch}.`);
    process.exitCode = 1;
  } else if (existsSync(into) && readdirSync(into).length > 0) {
    console.log(`CEF ${pins.version} is there.`);
  } else {
    console.log(`Fetching ${pin.file}`);
    const file = await fetchPinned(pin, packages);
    console.log(`size ${file.size}, sha1 ${file.sha1}, sha256 ${file.sha256}`);
    unpack(file.path, into);
    rmSync(file.path);
    console.log(`Unpacked into ${into}`);
  }
}
