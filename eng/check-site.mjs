// A static deployment must contain only assets deliberately used by the site.
import { readFileSync, readdirSync, lstatSync, existsSync } from 'node:fs';
import { resolve, dirname, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';

const repo = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const root = resolve(repo, 'site');
const html = readFileSync(resolve(root, 'index.html'), 'utf8');
const base = 'https://baicut.1521003.xyz/';
assert.match(html, /<video [^>]*preload="none"/);
assert(!/<video [^>]*poster=/.test(html), 'Load the poster only after opening the film');
assert(!/<script[^>]*src="https?:/i.test(html), 'No third-party script on initial load');
const files = new Set(['index.html']);
const ids = [...html.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);
assert.equal(ids.length, new Set(ids).size, 'Repeated id');
for (const [, attribute, value] of html.matchAll(/\b(href|src|poster|data-image|content)="([^"]+)"/g)) {
  if (attribute === 'href' && value.startsWith('#')) {
    assert(ids.includes(value.slice(1)), value);
  } else if (attribute === 'data-image') {
    files.add('assets/' + value + '.webp');
  } else if (value.startsWith(base) && !value.startsWith(base + 'releases/')) {
    if (value !== base) files.add(value.slice(base.length));
  } else if (attribute !== 'content' && !value.startsWith('https://')) {
    files.add(value.split('?')[0]);
  } else if (attribute === 'href') {
    const prefix = 'https://github.com/ningbainb/baicut/blob/main/';
    if (value.startsWith(prefix)) assert(existsSync(resolve(repo,value.slice(prefix.length))), value);
  }
}
function inventory(directory) {
  for (const name of readdirSync(directory)) {
    const path = resolve(directory, name);
    const key = relative(root, path).split(sep).join('/');
    const stat = lstatSync(path);
    assert(!stat.isSymbolicLink(), 'No symlinks in site');
    if (stat.isDirectory()) {
      assert.equal(key,'assets');
      inventory(path);
      continue;
    }
    assert(stat.isFile() && stat.size > 0 && files.delete(key), 'Unexpected or empty file ' + key);
    assert(/^(index\.html|style\.css|site\.js|assets\/[\w-]+\.(webp|svg|jpg)|assets\/flight\.mp4)$/.test(key), key);
  }
}
inventory(root);
assert.equal(files.size, 0, 'Missing files ' + Array.from(files).join(', '));
// Every download button, checksum and release note must refer to the same
// immutable-by-version installer. Never resolve an arbitrary "latest" asset.
const downloads = [...html.matchAll(/<a class="button solid download" href="([^"]+)"/g)].map(m => m[1]);
assert.equal(downloads.length, 2);
assert.equal(downloads[0], downloads[1]);
const direct = [...html.matchAll(/<a class="direct" href="([^"]+)"/g)].map(m => m[1]);
assert.equal(direct.length, 2);
assert.equal(direct[0], direct[1]);
const url = new URL(direct[0]);
assert.equal(downloads[0], direct[0].replace('https://github.com/ningbainb/baicut/', base));
assert(html.includes('<link rel="canonical" href="' + base + '">'));
assert(html.includes('href="https://ningbainb.github.io/baicut/">备用官网'));
assert(readFileSync(resolve(repo,'README.md'),'utf8').includes(downloads[0]), 'Outdated accelerated URL');
assert.equal(url.origin, 'https://github.com');
const [, owner, project, releases, download, tag, installer] = url.pathname.split('/');
assert.deepEqual([owner, project, releases, download], ['ningbainb', 'baicut', 'releases', 'download']);
assert.match(tag, /^v\d+\.\d+\.\d+(?:-[a-z]+\.\d+)?$/);
assert.equal(installer, 'BaiCut-' + tag.slice(1) + '-Setup-win-x64.exe');
assert(html.includes('href="' + url.href + '.sha256"'));
assert(html.includes('href="https://github.com/ningbainb/baicut/releases/tag/' + tag + '"'));
const hash = html.match(/<code class="checksum">([0-9a-f]{64})<\/code>/)?.[1];
assert(hash && readFileSync(resolve(repo, 'docs/release-check.md'), 'utf8').split('\n')
  .some(line => line.includes(url.href) && line.includes(hash)), 'Unverified installer');
const guide = readFileSync(resolve(repo, 'docs/guide.md'), 'utf8');
const report = readFileSync(resolve(repo, 'docs/release-check.md'), 'utf8');
const readme = readFileSync(resolve(repo, 'README.md'), 'utf8');
const version = tag.slice(1);
assert(readme.includes(url.href) && guide.includes(url.href), 'Outdated installer link');
assert(guide.includes(hash) && guide.includes(installer), 'Outdated installation guide');
const folder = new URL('./', url);
for (const [suffix, label] of [
  ['portable-win-x64.zip', 'portable'],
  ['Check-win-x64.zip', 'device check'],
  ['avc-source.zip', 'decoder source'],
]) {
  const name = 'BaiCut-' + version + '-' + suffix;
  const link = new URL(name, folder).href;
  assert(html.includes('href="' + link + '"'), 'Missing ' + label);
  assert(readme.includes(link) && guide.includes(link), 'Missing guide or README link for ' + name);
  assert(report.split('\n').some(line => line.includes(link) && /[a-f0-9]{64}/.test(line)),
    'Missing digest for ' + name);
  if (suffix !== 'avc-source.zip') assert(html.includes('href="' + link + '.sha256"'), 'Missing checksum for ' + name);
}
for (const link of html.matchAll(/href="(https:\/\/[^"]+\/releases\/(?:download|tag)\/[^"]+)"/g)) {
  const parts = new URL(link[1]).pathname.split('/');
  assert.equal(parts[parts.indexOf('releases') + 2], tag, 'Mixed release versions in the website');
}
assert(existsSync(resolve(repo, '.github/ISSUE_TEMPLATE/hardware.yml')));
assert(html.includes('href="https://github.com/ningbainb/baicut/issues/new?template=hardware.yml"'));
console.log('Verified site assets, links, deployment boundaries and versioned installer.');
