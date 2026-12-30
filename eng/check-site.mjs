// A static deployment must contain only assets deliberately used by the site.
import { readFileSync, readdirSync, lstatSync, existsSync } from 'node:fs';
import { resolve, dirname, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';

const repo = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const root = resolve(repo, 'site');
const html = readFileSync(resolve(root, 'index.html'), 'utf8');
const base = 'https://ningbainb.github.io/baicut/';
const files = new Set(['index.html']);
const ids = [...html.matchAll(/\bid="([^"]+)"/g)].map(m => m[1]);
assert.equal(ids.length, new Set(ids).size, 'Repeated id');
for (const [, attribute, value] of html.matchAll(/\b(href|src|poster|data-image|content)="([^"]+)"/g)) {
  if (attribute === 'href' && value.startsWith('#')) {
    assert(ids.includes(value.slice(1)), value);
  } else if (attribute === 'data-image') {
    files.add('assets/' + value + '.webp');
  } else if (value.startsWith(base)) {
    if (value !== base) files.add(value.slice(base.length));
  } else if (attribute !== 'content' && !value.startsWith('https://')) {
    files.add(value);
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
console.log('Verified site assets, local links, anchors and deployment boundaries.');
