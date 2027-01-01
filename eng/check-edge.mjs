import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import worker, { route } from '../edge/worker.mjs';

const host = 'https://baicut.1521003.xyz';
const origin = 'https://ningbainb.github.io/baicut';
const page = readFileSync(new URL('../site/index.html', import.meta.url), 'utf8');
const path = new URL(page.match(/<a class="button solid download" href="([^"]+)"/)[1]).pathname;
assert(route('/releases/download/v0.1.0-alpha.19/BaiCut-0.1.0-alpha.19-Setup-win-x64.exe')?.download);
assert(!route(path.replace('-Setup-win-x64.exe', '-Check-win-x64.zip')));
const url = host + path;
assert.equal(route('/')?.url, origin + '/');
for (const name of readdirSync(new URL('../site/assets/', import.meta.url))) {
  assert.equal(route('/assets/' + name)?.url, origin + '/assets/' + name);
}
assert.equal(route(path + '.sha256')?.url, 'https://github.com/ningbainb/baicut' + path + '.sha256');
for (const bad of ['/releases/latest', path.replace('/v', '/v9'), path + '.zip',
  '/assets/a.js', '/assets/%2E%2E/a.webp', '/assets//a.svg', '//example.org', '/robots/abc']) {
  assert(!route(bad), bad);
}
assert.equal(JSON.parse(readFileSync(new URL('../edge/wrangler.jsonc', import.meta.url))).routes[0].pattern, new URL(host).hostname);
let puts = 0;
let calls = 0;
const ctx = { waitUntil(promise) { this.promise = promise; } };
globalThis.caches = { default: {
  async match() {},
  async put(key, res) {
    assert.equal(key.url, url);
    assert.equal(res.status, 200);
    puts++;
  }
}};
const req = (headers = {}) => worker.fetch(new Request(url + '?user=abc', { headers }), {}, ctx);
globalThis.fetch = async (input, init) => {
  calls++;
  const headers = new Headers(init.headers);
  assert.equal(headers.get('Authorization'), null);
  assert.equal(headers.get('Cookie'), null);
  assert.equal(init.redirect, 'manual');
  assert.equal(input.toString(), 'https://github.com/ningbainb/baicut' + path);
  if (headers.has('Range')) return new Response('A', { status: 206, headers: {
    'Content-Range': 'bytes 0-0/2', 'Content-Length': '1'
  }});
  return new Response('AB', { headers: { 'Content-Length': '2', 'Set-Cookie': 'test=1' } });
};
assert.equal((await worker.fetch(new Request(url, {method:'POST'}), {}, ctx)).status, 405);
assert.equal((await worker.fetch(new Request('https://other.invalid/'), {}, ctx)).status, 404);
assert.equal((await req({Range:'bytes=1-2,3-7'})).status, 416);
assert.equal(calls, 0);
const part = await req({ Range:'bytes=0-0' });
assert.equal(part.status, 206);
assert.equal(part.headers.get('Content-Range'), 'bytes 0-0/2');
assert.equal(puts, 0);
const full = await req({ Cookie: 'x=1', Authorization:'abc' });
await ctx.promise;
assert.equal(full.headers.get('Set-Cookie'), null);
assert.equal(await full.text(), 'AB');
assert.equal(puts, 1);
globalThis.fetch = async () => Response.redirect('https://evil.invalid/unsafe');
assert.equal((await req()).status, 502);
assert.equal(puts, 1);
// A proxied HTML document must not pick up third-party scripts, even on a cache hit.
for (const cached of [true, false]) {
  globalThis.caches.default.match = async () => cached ? new Response('<html/>') : undefined;
  globalThis.caches.default.put = async () => {};
  globalThis.fetch = async () => new Response('<html/>', { headers: { 'Content-Type': 'text/html' } });
  const page = await worker.fetch(new Request(host), {}, ctx);
  assert.match(page.headers.get('Cache-Control') || '', /no-transform/);
  assert.equal(await page.text(), '<html/>');
}
console.log('Verified edge routes, credentials, redirects, unmodified HTML and range caching.');
