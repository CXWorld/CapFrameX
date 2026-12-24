/** node --test CapFrameX.UI/host/cef/fetch.test.mjs - against a server of its own; nothing is fetched from anywhere else. */
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';

import { fetchPinned, unpack } from './fetch.mjs';

const body = Buffer.from('not a package, but a file'.repeat(5000));
const hash = (name) => createHash(name).update(body).digest('hex');
const good = { file: 'cef_binary_1.0+g1+chromium-1.tar.xz', size: body.length, sha1: hash('sha1'), sha256: hash('sha256') };
const asked = [];
let server;
let source;
let folder;

before(async () => {
  folder = mkdtempSync(join(tmpdir(), 'cx-cef-fetch-'));
  server = createServer((request, response) => {
    asked.push(request.url);
    if (request.url.startsWith('/moved')) response.writeHead(302, { location: '/cef_binary_1.0%2Bg1%2Bchromium-1.tar.xz' }).end();
    else if (request.url.startsWith('/none')) response.writeHead(404).end(body);
    else response.end(body);
  });
  await new Promise((done) => server.listen(0, '127.0.0.1', done));
  source = `http://127.0.0.1:${server.address().port}/`;
});

after(() => {
  server.close();
  rmSync(folder, { recursive: true, force: true });
});

test('fetches the pinned file, with the plus of its name written as an address has it', async () => {
  const file = await fetchPinned(good, folder, source);

  assert.deepEqual(readFileSync(file.path), body);
  assert.equal(asked.at(-1), '/cef_binary_1.0%2Bg1%2Bchromium-1.tar.xz');
  rmSync(file.path);
});

for (const [what, change] of [
  ['another sha1', { sha1: '0'.repeat(40) }],
  ['another sha256', { sha256: '0'.repeat(64) }],
  ['a smaller size', { size: body.length - 1 }],
  ['a larger size', { size: body.length + 1 }],
  ['a name that is a path', { file: '../x.tar.xz' }],
  ['no hash', { sha1: '' }],
]) {
  test(`refuses ${what} and leaves nothing behind`, async () => {
    await assert.rejects(fetchPinned({ ...good, ...change }, folder, source));
    assert.deepEqual(readdirSync(folder), []);
  });
}

test('follows no redirect and takes no error for a file', async () => {
  await assert.rejects(fetchPinned(good, folder, `${source}moved/`));
  await assert.rejects(fetchPinned(good, folder, `${source}none/`));
  assert.deepEqual(readdirSync(folder), []);
});

test('unpacks nothing that is no CEF', async () => {
  const file = await fetchPinned(good, folder, source);

  assert.throws(() => unpack(file.path, join(folder, 'into')));
  assert.equal(existsSync(join(folder, 'into')), false);
});
