// One hostname, two public origins. No user-selected upstream, cookies or API tokens.
const host = 'baicut.1521003.xyz';
const pages = 'https://ningbainb.github.io/baicut';
const releases = 'https://github.com/ningbainb/baicut';
const cdns = new Set(['https://release-assets.githubusercontent.com', 'https://objects.githubusercontent.com']);
const setup = /^\/releases\/download\/v(\d{1,5}\.\d{1,5}\.\d{1,5}(?:-(?:alpha|beta|rc)\.\d{1,6})?)\/BaiCut-\1-Setup-win-x64\.exe(?:\.sha256)?$/;

export function route(path) {
  if (path === '/' || path === '/index.html') return { url: pages + '/', ttl: 90 };
  if (path === '/style.css' || path === '/site.js' ||
      /^\/assets\/(?:[\w-]{1,60}\.(?:svg|jpg|webp)|flight\.mp4)$/.test(path))
    return { url: pages + path, ttl: 3600 };
  if (setup.test(path)) return { url: releases + path, ttl: 86400, download: true };
}

function error(status) {
  return new Response(null, { status, headers: { 'Cache-Control': 'no-store' } });
}

async function upstream(target, method, range, version) {
  const headers = new Headers({ 'User-Agent': 'BaiCut-Site', 'Accept-Encoding': 'identity' });
  if (range) headers.set('Range', range);
  const init = { method, headers, redirect: 'manual' };
  const res = await fetch(target.url + version, init);
  if (res.status < 300 || res.status >= 400) return res;
  if (!target.download || !res.headers.get('Location')) throw new Error('Unexpected redirect');
  const signed = new URL(res.headers.get('Location'));
  if (!cdns.has(signed.origin) || signed.username || signed.password) throw new Error('Unexpected host');
  return fetch(signed.href, init);
}

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    if (url.hostname !== host) return error(404);
    const { method } = request;
    if (method !== 'GET' && method !== 'HEAD') return error(405);
    const target = route(url.pathname);
    if (!target) return error(404);
    if (url.protocol !== 'https:') return Response.redirect('https://' + host + url.pathname, 308);
    const range = request.headers.get('Range');
    if (range && !/^bytes=(?:\d{1,12}-\d{0,12}|-\d{1,12})$/.test(range)) return error(416);
    // Keep campaign parameters out of cache keys and upstream requests.
    const v = url.searchParams.get('v');
    const version = !target.download && target.ttl > 90 && /^\d{1,5}(?:\.\d{1,4})?$/.test(v) ? '?v=' + v : '';
    const key = new Request('https://' + host + url.pathname + version);
    const cache = caches.default;
    const lookup = range ? new Request(key, { headers: { Range: range } }) : key;
    const hit = await cache.match(lookup).catch(() => null);
    let res = hit;
    if (!res) {
      let source;
      try {
        source = await upstream(target, method, range, version);
      } catch {
        return error(502);
      }
      if (source.status !== 200 && !(range && source.status === 206)) {
        return error([404, 416].includes(source.status) ? source.status : 502);
      }
      const headers = new Headers();
      for (const name of ['Content-Type', 'Content-Length', 'Content-Range', 'Accept-Ranges',
        'Last-Modified', 'ETag', 'Content-Encoding']) {
        if (source.headers.has(name)) headers.set(name, source.headers.get(name));
      }
      if (target.download) {
        headers.set('Content-Type', 'application/octet-stream');
        headers.set('Content-Disposition', 'attachment; filename="' + url.pathname.split('/').pop() + '"');
      }
      headers.set('X-Content-Type-Options', 'nosniff');
      headers.set('Referrer-Policy', 'no-referrer');
      headers.set('Strict-Transport-Security', 'max-age=31536000');
      headers.set('Cache-Control', 'public, max-age=' + (version ? 604800 : target.ttl));
      res = new Response(source.body, { status: source.status, headers });
      // Never put partial bodies or HEAD responses under the whole-file key.
      if (!range && method === 'GET' && res.status === 200 && !headers.has('Content-Range')) {
        ctx.waitUntil(cache.put(key, res.clone()).catch(() => {}));
      }
    }
    const result = new Response(method === 'HEAD' ? null : res.body, res);
    // Apply on every response, including HTML cached by an earlier deployment.
    // No automatic analytics script or extra cross-origin TLS connection.
    if (target.url === pages + '/') {
      result.headers.set('Cache-Control', 'public, max-age=' + target.ttl + ', no-transform');
    }
    result.headers.set('X-BaiCut-Cache', hit ? 'HIT' : 'MISS');
    return result;
  }
};
