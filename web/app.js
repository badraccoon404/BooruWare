/* BooruWare - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved. */
'use strict';

const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
const PAGE = 120;
const VIDEO_EXT = new Set(['mp4', 'webm', 'mov', 'm4v', 'mkv', 'avi', 'wmv']);
const enc = encodeURIComponent;

// ------------------------------------------------------------------ state
const S = {
  allSites: [], siteCounts: new Map(),
  items: [], byKey: new Map(), tagIdx: new Map(), tagList: [], tagType: new Map(), siteTypes: new Map(),
  roots: [],
  data: { favorites: {}, folders: [], prefs: {} },
  scope: 'all', query: '', page: 1, results: [], rendered: 0,
  selected: new Set(), anchor: -1,
  viewer: -1, seed: Math.random(), local: true,
  loaded: false,
};

// ------------------------------------------------------------------ helpers
function toLogin() { location.replace('/login.html'); }
// errors in the page are written to data\log.txt on the PC, so problems can be found later
let logCount = 0;
function clientLog(msg) {
  if (++logCount > 200) return;
  try { fetch('/api/clientlog', { method: 'POST', keepalive: true, headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body: JSON.stringify({ msg: String(msg).slice(0, 1900) }) }).catch(() => { }); } catch { }
}
window.addEventListener('error', e => clientLog('Page error: ' + e.message + ' at ' + (e.filename || '').split('/').pop() + ':' + e.lineno));
window.addEventListener('unhandledrejection', e => clientLog('Page error (promise): ' + (e.reason && (e.reason.stack || e.reason.message) || e.reason)));
const api = {
  async get(u) {
    const r = await fetch(u, { cache: 'no-store' });
    if (r.status === 401) { toLogin(); throw new Error('signed out'); }
    if (!r.ok) throw new Error(u + ' ' + r.status); return r.json();
  },
  async post(u, body) {
    const r = await fetch(u, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body: JSON.stringify(body || {}) });
    if (r.status === 401) { toLogin(); throw new Error('signed out'); }
    if (!r.ok) throw new Error(u + ' ' + r.status); return r.json();
  },
};
const decoder = document.createElement('textarea');
function decodeEnt(s) { if (s.indexOf('&') < 0) return s; decoder.innerHTML = s; return decoder.value; }
function esc(s) { return String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
function escRe(s) { return s.replace(/[.+?^${}()|[\]\\]/g, '\\$&'); }
function nice(tag) { return tag.replace(/_/g, ' '); }
function fmt(n) { return n.toLocaleString('en-US'); }
function hash(str, seed) { let h = 2166136261 ^ Math.floor(seed * 1e9); for (let i = 0; i < str.length; i++) { h ^= str.charCodeAt(i); h = Math.imul(h, 16777619); } return h >>> 0; }
function newId() { return 'f' + Date.now().toString(36) + Math.random().toString(36).slice(2, 6); }
// MEDIA_VER: set while the Censor addon is on, so pictures the browser kept from before are never shown
let MEDIA_VER = '';
const mv = () => MEDIA_VER ? '&v=' + MEDIA_VER : '';
function thumbUrl(it) { return `/thumb?r=${it.r}&p=${enc(it.p)}&k=${enc(it.k)}${mv()}`; }
function fileUrl(it) { return `/file?r=${it.r}&p=${enc(it.p)}${mv()}`; }
// a full-screen sized copy of big pictures (the original for GIFs and small pictures)
function previewUrl(it) { return `/preview?r=${it.r}&p=${enc(it.p)}&k=${enc(it.k)}${mv()}`; }
let toastTimer = 0;
function toast(msg) { const t = $('#toast'); t.textContent = msg; t.classList.add('on'); clearTimeout(toastTimer); toastTimer = setTimeout(() => t.classList.remove('on'), 1800); }
function normRating(r) {
  r = String(r || '').toLowerCase();
  if (!r) return '';
  if (r[0] === 'e') return 'e';
  if (r[0] === 'q') return 'q';
  if (r[0] === 's') return 's';   // safe / sensitive
  if (r[0] === 'g') return 'g';
  return '';
}
const OPS = '<span class="t-ops"><button class="t-op" data-op="add" title="Add to search">＋</button><button class="t-op" data-op="not" title="Exclude from search">－</button></span>';
// tag types (from the downloader) and how they are shown
const TYPE_ORDER = ['artist', 'circle', 'contributor', 'copyright', 'character', 'niche', 'species', 'general', 'meta', 'lore', 'invalid'];
const TYPE_LABEL = { artist: 'Artist', circle: 'Circle', contributor: 'Contributor', copyright: 'Copyright', character: 'Character', species: 'Species', general: 'General', meta: 'Meta', lore: 'Lore', invalid: 'Invalid / deprecated', niche: 'Niche' };
const TYPE_WORDS = { general: 'general', tag: 'general', artist: 'artist', circle: 'circle', contributor: 'contributor', copyright: 'copyright', series: 'copyright', franchise: 'copyright',
  character: 'character', niche: 'niche', species: 'species', meta: 'meta', metadata: 'meta', lore: 'lore', invalid: 'invalid', deprecated: 'invalid', faults: 'general', ambiguous: 'general' };
const NUM_DANBOORU = { 0: 'general', 1: 'artist', 3: 'copyright', 4: 'character', 5: 'meta', 6: 'invalid' };
const NUM_MOEBOORU = { 0: 'general', 1: 'artist', 3: 'copyright', 4: 'character', 5: 'circle', 6: 'general' };
const NUM_E621 = { 0: 'general', 1: 'artist', 2: 'contributor', 3: 'copyright', 4: 'character', 5: 'species', 6: 'invalid', 7: 'meta', 8: 'lore' };
const TYPE_FILTERS = ['artist', 'circle', 'contributor', 'copyright', 'character', 'niche', 'species', 'general', 'meta', 'lore'];
function normType(v, site) {
  if (v === null || v === undefined || v === '') return null;
  if (typeof v === 'number' || /^\d+$/.test(String(v))) return ((/^e(621|926)/.test(site) ? NUM_E621 : /^(yandere|konachan)/.test(site) ? NUM_MOEBOORU : NUM_DANBOORU)[+v]) || 'general';
  v = String(v).toLowerCase().replace(/^tags?_?/, '');
  return TYPE_WORDS[v] || (v.endsWith('s') && TYPE_WORDS[v.slice(0, -1)]) || null;
}
// reads tag types from an index line. Accepted forms:
//   "tag_types": {"artist": ["name", ...], "character": [...]}      (grouped)
//   "tag_types": {"name": "artist", "other_name": "general"}         (per tag)
//   "tags": {"artist": [...], "general": [...]}                       (e621 style)
//   "tags_artist": [...] / "tag_string_artist": "a b c"               (danbooru style)
function readTagTypes(raw, add) {
  const site = String(raw.site || '').toLowerCase();
  const tt = raw.tag_types || raw.tagTypes || raw.tag_categories || raw.categories;
  if (tt && typeof tt === 'object') {
    for (const [a, b] of Object.entries(tt)) {
      if (Array.isArray(b)) { const ty = normType(a, site); if (ty) b.forEach(t => add(t, ty)); }
      else if (typeof b === 'string' && b.includes(' ') && normType(a, site)) { const ty = normType(a, site); b.split(/\s+/).forEach(t => add(t, ty)); }
      else { const ty = normType(b, site); if (ty) add(a, ty); }
    }
  }
  if (raw.tags && !Array.isArray(raw.tags) && typeof raw.tags === 'object') {
    for (const [g, arr] of Object.entries(raw.tags)) { const ty = normType(g, site) || 'general'; if (Array.isArray(arr)) arr.forEach(t => add(t, ty)); }
  }
  for (const key of Object.keys(raw)) {
    const m = key.match(/^tags?_(?:string_)?([a-z]+)$/);
    if (!m || ['types', 'string', 'categories', 'count', 'all'].includes(m[1])) continue;
    const ty = normType(m[1], site); if (!ty) continue;
    const v = raw[key];
    (Array.isArray(v) ? v : typeof v === 'string' ? v.split(/\s+/) : []).forEach(t => add(t, ty));
  }
}
function typeOf(tag) { return S.tagType.get(tag) || 'general'; }
// a tag's type for one post: that site's type first (the same tag can differ between sites)
function typeFor(tag, site) { const m = S.siteTypes.get(site); return (m && m.get(tag)) || typeOf(tag); }
// sites / platforms
const SITE_INFO = {
  danbooru: { name: 'Danbooru', short: 'DB', color: '#3b82f6' },
  gelbooru: { name: 'Gelbooru', short: 'GB', color: '#14b8a6' },
  rule34: { name: 'Rule34', short: 'R34', color: '#22c55e' },
  e621: { name: 'e621', short: 'e6', color: '#f59e0b' },
  hypnohub: { name: 'Hypnohub', short: 'HH', color: '#a855f7' },
  safebooru: { name: 'Safebooru', short: 'SB', color: '#38bdf8' },
  censored: { name: 'Censored', short: 'CEN', color: '#ef4444' },
  yandere: { name: 'yande.re', short: 'YD', color: '#ec4899' },
  konachan: { name: 'Konachan', short: 'KC', color: '#84cc16' },
  redgifs: { name: 'Redgifs', short: 'RG', color: '#e11d48' },
  hypnotube: { name: 'Hypnotube', short: 'HT', color: '#7c3aed' },
  civitai: { name: 'Civitai', short: 'CV', color: '#2563eb' },
  pornhub: { name: 'Pornhub', short: 'PH', color: '#f59e0b' },
  elitebabes: { name: 'EliteBabes', short: 'EB', color: '#db2777' },
  pmvhaven: { name: 'PMVHaven', short: 'PMV', color: '#0d9488' },
  wallhaven: { name: 'Wallhaven', short: 'WH', color: '#7c5cbf' },
  local: { name: 'Local files', short: 'LOC', color: '#6b7280' },
};
// sites added to the downloader later still work: they get a name and a colour of their own
function siteInfo(site) {
  if (SITE_INFO[site]) return SITE_INFO[site];
  let h = 0; for (const c of site) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  return (SITE_INFO[site] = { name: site.charAt(0).toUpperCase() + site.slice(1), short: site.slice(0, 3).toUpperCase(), color: `hsl(${h % 360} 65% 50%)` });
}
const RATING_NAME = { e: 'Explicit', q: 'Questionable', s: 'Safe', g: 'General' };

// ------------------------------------------------------------------ saved data
let saveTimer = 0, savePending = false;
function saveData() {
  savePending = true;
  clearTimeout(saveTimer);
  saveTimer = setTimeout(flushData, 400);
}
function flushData(leaving) {
  if (!savePending) return;
  savePending = false;
  const body = JSON.stringify(S.data);
  fetch('/api/data', { method: 'POST', keepalive: !!leaving && body.length < 60000, headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body })
    .then(r => { if (r.status === 401) toLogin(); else if (!r.ok) throw 0; })
    .catch(() => { if (!leaving) toast('Could not save changes!'); });
}
const prefs = () => S.data.prefs || (S.data.prefs = {});

// ------------------------------------------------------------------ library
async function loadLibrary() {
  const lib = await api.get('/api/library');
  MEDIA_VER = lib.mediaVer || '';
  S.roots = lib.roots || [];
  S.libVer = lib.ver;
  const items = [], byKey = new Map(), intern = new Map(), tagType = new Map(), siteTypes = new Map();
  const norm = t => { t = decodeEnt(String(t)).trim().toLowerCase().replace(/\s+/g, '_'); if (!t) return null; let c = intern.get(t); if (!c) { intern.set(t, t); c = t; } return c; };
  const siteMap = site => { let m = siteTypes.get(site); if (!m) siteTypes.set(site, m = new Map()); return m; };

  // 1) the downloader's tag type lists (_BooruFetch_tag_types\<site>.tsv); later lines win
  await Promise.all((lib.tagTypeFiles || []).map(async tf => {
    try {
      const r = await fetch(`/tagtypes?r=${tf.r}&site=${enc(tf.site)}`, { cache: 'no-store' });
      if (!r.ok) return;
      const m = siteMap(tf.site);
      for (const line of (await r.text()).split('\n')) {
        const tab = line.indexOf('\t'); if (tab < 1) continue;
        const t = norm(line.slice(0, tab)), ty = normType(line.slice(tab + 1).trim(), tf.site);
        if (t && ty) m.set(t, ty);
      }
    } catch { }
  }));

  for (const f of lib.folders || []) {
    const perFile = new Map();
    for (const raw of f.items) perFile.set(raw.file, raw);   // the newest index line wins
    for (const raw of perFile.values()) {
      const p = f.d ? f.d + '\\' + raw.file : raw.file;
      let tags = (Array.isArray(raw.tags) ? raw.tags : []).map(norm).filter(Boolean);
      // 2) the line's own "categories" come before the .tsv lists ("unknown" is skipped, so the .tsv decides)
      const site = String(raw.site || '').toLowerCase();
      readTagTypes(raw, (t, ty) => { const c = norm(t); if (!c) return; tags.push(c); siteMap(site).set(c, ty); });
      const itSite = String(raw.site || (raw.file.match(/^([a-z0-9.]+)_\d+\./i) || [])[1] || 'local').toLowerCase();
      const itId = raw.id ? String(raw.id) : ((raw.file.match(/_(\d+)\./) || [])[1] || '');
      let it = byKey.get(raw._k);
      if (it) {
        // the same picture (same md5) in several folders, e.g. downloaded from Danbooru AND Gelbooru:
        // shown once, but it belongs to every site it came from
        it.paths.push({ r: f.r, p });
        const set = new Set(it.tags); tags.forEach(t => set.add(t)); it.tags = Array.from(set);
        if (!it.posts.some(x => x.site === itSite && x.id === itId)) it.posts.push({ site: itSite, id: itId, post: raw.post || '', file: raw.file, source: raw.source || '', fileurl: raw.fileurl || '' });
        if (!it.sites.includes(itSite)) it.sites.push(itSite);
        if (!it.rating) it.rating = normRating(raw.rating);
        continue;
      }
      const ext = (raw.file.split('.').pop() || '').toLowerCase();
      it = {
        k: raw._k, file: raw.file, r: f.r, p, paths: [{ r: f.r, p }],
        site: itSite, sites: [itSite], posts: [{ site: itSite, id: itId, post: raw.post || '', file: raw.file, source: raw.source || '', fileurl: raw.fileurl || '' }],
        id: itId, idn: Number(itId) || 0,
        post: raw.post || '', rating: normRating(raw.rating), added: Date.parse(raw.added) || 0,
        ext, type: VIDEO_EXT.has(ext) ? 'video' : ext === 'gif' ? 'gif' : 'image',
        tags: Array.from(new Set(tags)), note: raw.note || '',
        parent: Number(raw.parent) || 0, pools: Array.isArray(raw.pools) ? raw.pools.map(Number).filter(Boolean) : null,
      };
      it.i = items.length; items.push(it); byKey.set(it.k, it);
    }
  }
  const tagIdx = new Map();
  for (const it of items) for (const t of it.tags) { let a = tagIdx.get(t); if (!a) tagIdx.set(t, a = []); a.push(it.i); }
  // 3) one type per tag for the sidebar and suggestions: a specific type beats "general"
  for (const m of siteTypes.values()) for (const [t, ty] of m) {
    const old = tagType.get(t);
    if (!old || (old === 'general' && ty !== 'general') || (old === 'invalid' && ty !== 'invalid')) tagType.set(t, ty);
  }
  S.items = items; S.byKey = byKey; S.tagIdx = tagIdx; S.tagType = tagType; S.siteTypes = siteTypes;
  const sc = new Map(); for (const it of items) for (const x of it.sites) sc.set(x, (sc.get(x) || 0) + 1);
  S.allSites = Array.from(sc.keys()).sort((a, b) => (a === 'local') - (b === 'local') || sc.get(b) - sc.get(a));
  S.tagList = Array.from(tagIdx, ([t, a]) => [t, a.length]).sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1));
  S.loaded = true;
}

// ------------------------------------------------------------------ search
const META_KEYS = ['rating', 'type', 'site', 'fav', 'ext', 'order', 'sort', 'infolder'];
function parseQuery(q) {
  const out = { inc: [], exc: [], any: [], metas: [], order: null };
  for (let t of q.trim().toLowerCase().split(/\s+/).filter(Boolean)) {
    let neg = false, or = false;
    if (t[0] === '-' && t.length > 1) { neg = true; t = t.slice(1); }
    else if (t[0] === '~' && t.length > 1) { or = true; t = t.slice(1); }
    const m = t.match(/^([a-z]+):(.+)$/);
    if (m && TYPE_FILTERS.includes(m[1])) { (neg ? out.exc : or ? out.any : out.inc).push({ p: m[2], type: m[1] }); continue; }
    if (m && META_KEYS.includes(m[1])) {
      if (m[1] === 'order' || m[1] === 'sort') { out.order = m[2]; continue; }
      out.metas.push({ key: m[1], vals: m[2].split(','), neg }); continue;
    }
    (neg ? out.exc : or ? out.any : out.inc).push(t);
  }
  return out;
}
function markFor(pattern) {   // Uint8Array where 1 = item has a tag matching the pattern
  const N = S.items.length, mark = new Uint8Array(N);
  if (typeof pattern === 'object') {   // artist:name, character:*, ...
    const re = new RegExp('^' + pattern.p.split('*').map(escRe).join('.*') + '$');
    for (const [t, arr] of S.tagIdx) if (re.test(t)) for (const i of arr) if (typeFor(t, S.items[i].site) === pattern.type) mark[i] = 1;
  } else if (pattern.includes('*')) {
    const re = new RegExp('^' + pattern.split('*').map(escRe).join('.*') + '$');
    for (const [t, arr] of S.tagIdx) if (re.test(t)) for (const i of arr) mark[i] = 1;
  } else {
    const arr = S.tagIdx.get(pattern);
    if (arr) for (const i of arr) mark[i] = 1;
  }
  return mark;
}
function metaTest(m, it) {
  let ok;
  switch (m.key) {
    case 'rating': ok = m.vals.some(v => normRating(v) === it.rating); break;
    case 'type': ok = m.vals.some(v => v === it.type || (v === 'animated' && it.type !== 'image') || (v === 'img' && it.type === 'image') || (v === 'vid' && it.type === 'video')); break;
    case 'site':
      // site:x = came from x (also); -site:x = leave out pictures that ONLY came from x
      if (m.neg) return !it.sites.every(s => m.vals.some(v => s.startsWith(v)));
      ok = it.sites.some(s => m.vals.some(v => s.startsWith(v))); break;
    case 'ext': ok = m.vals.some(v => it.ext === v.replace(/^\./, '')); break;
    case 'fav': ok = !!S.data.favorites[it.k] === !['no', 'false', '0'].includes(m.vals[0]); break;
    case 'infolder': ok = folderCountOf(it.k) > 0 === !['no', 'false', '0'].includes(m.vals[0]); break;
    default: ok = true;
  }
  return m.neg ? !ok : ok;
}
function scopeIndexes(scope) {
  scope = scope || S.scope;
  if (scope === 'fav') return Object.keys(S.data.favorites).map(k => S.byKey.get(k)).filter(Boolean).map(it => it.i);
  if (scope.startsWith('folder:')) {
    const f = getFolder(scope.slice(7));
    return f ? f.items.map(k => S.byKey.get(k)).filter(Boolean).map(it => it.i) : [];
  }
  return null;
}
// rating buttons in the top bar (a rating: filter typed in the search box wins over them)
const RATING_KEYS = ['g', 's', 'q', 'e', 'u'];
function ratingOn(r) { const m = prefs().ratings; return !m || m[r || 'u'] !== false; }
function ratingsLimited() { return RATING_KEYS.some(r => !ratingOn(r)); }
function renderRateToggles() {
  $$('#rateToggles .rt').forEach(b => b.classList.toggle('on', ratingOn(b.dataset.r)));
  $('#rateToggles .rt[data-r=u]').classList.toggle('hidden', !S.items.some(it => !it.rating));
}
function setRatings(fn) {
  const m = prefs().ratings || (prefs().ratings = {});
  RATING_KEYS.forEach(r => { m[r] = fn(r, ratingOn(r)); });
  saveData(); renderRateToggles();
  S.page = 1; refresh(true);
  const h = new URLSearchParams(location.hash.slice(1)); if (h.has('p')) { h.delete('p'); history.replaceState(null, '', '#' + h.toString()); }
}
function siteOn(site) { const m = prefs().sites; return !m || m[site] !== false; }
function setSites(fn) {
  const m = prefs().sites || (prefs().sites = {});
  S.allSites.forEach(x => { m[x] = fn(x, siteOn(x)); });
  saveData();
  S.page = 1; refresh(true);
  const h = new URLSearchParams(location.hash.slice(1)); if (h.has('p')) { h.delete('p'); history.replaceState(null, '', '#' + h.toString()); }
}
function renderSiteList() {
  const ul = $('#siteList');
  const sec = $('#sitesSection');
  sec.classList.toggle('hidden', S.allSites.length < 2);
  ul.innerHTML = S.allSites.map(site => {
    const inf = siteInfo(site), on = siteOn(site), n = S.siteCounts.get(site) || 0;
    return `<li class="site-row ${on ? 'on' : ''}" data-site="${esc(site)}" title="Click: show/hide · Ctrl+click or right-click: only this site">
      <span class="site-ck"></span><i style="background:${inf.color}"></i><span class="site-name">${esc(inf.name)}</span><span class="t-n">${fmt(n)}</span></li>`;
  }).join('');
}
function runSearch() {
  const r = searchCore(S.scope, S.query, null);
  S.siteCounts = r.siteCounts;
  sortResults(r.res, r.order || currentSort());
  S.results = r.res;
}
// the search itself. sites: null = use the Sites list, or an array of site names to use instead
function searchCore(scope, query, sites, ignoreRatingButtons) {
  const pq = parseQuery(query);
  const byButtons = !ignoreRatingButtons && !pq.metas.some(m => m.key === 'rating') && ratingsLimited();
  const siteOk = sites ? (x => sites.includes(x)) : siteOn;
  const bySites = !pq.metas.some(m => m.key === 'site') && (sites ? true : S.allSites.some(x => !siteOn(x)));
  const siteCounts = new Map();
  let base = scopeIndexes(scope);
  const incMarks = pq.inc.map(markFor);
  const excMarks = pq.exc.map(markFor);
  const anyMarks = pq.any.map(markFor);
  if (!base) {
    // start from the rarest plain tag to keep things fast
    let best = null;
    for (const t of pq.inc) if (typeof t === 'string' && !t.includes('*')) { const a = S.tagIdx.get(t) || []; if (!best || a.length < best.length) best = a; }
    base = best ? best.slice() : S.items.map(it => it.i);
  }
  const res = [];
  outer: for (const i of base) {
    for (const m of incMarks) if (!m[i]) continue outer;
    for (const m of excMarks) if (m[i]) continue outer;
    if (anyMarks.length && !anyMarks.some(m => m[i])) continue;
    const it = S.items[i];
    if (byButtons && !ratingOn(it.rating)) continue;
    for (const m of pq.metas) if (!metaTest(m, it)) continue outer;
    for (const x of it.sites) siteCounts.set(x, (siteCounts.get(x) || 0) + 1);
    if (bySites && !it.sites.some(siteOk)) continue;
    res.push(i);
  }
  return { res, siteCounts, order: pq.order };
}
const SORTS = [
  ['here', 'Recently added here'],
  ['added', 'Newest downloads'],
  ['added_asc', 'Oldest downloads'],
  ['id', 'Highest post ID'],
  ['id_asc', 'Lowest post ID'],
  ['random', 'Random'],
];
function currentSort() {
  const v = $('#sort').value;
  if (v === 'here' && S.scope === 'all') return 'added';
  return v || 'added';
}
function sortResults(res, order) {
  const it = S.items;
  if (order === 'here') {
    if (S.scope === 'fav') { const f = S.data.favorites; res.sort((a, b) => (f[it[b].k] || 0) - (f[it[a].k] || 0)); }
    else res.reverse();   // folder lists keep the order things were added; newest first
    return;
  }
  if (order === 'added' || order === 'new' || order === 'newest') res.sort((a, b) => it[b].added - it[a].added || b - a);
  else if (order === 'added_asc' || order === 'old' || order === 'oldest') res.sort((a, b) => it[a].added - it[b].added || a - b);
  else if (order === 'id' || order === 'id_desc') res.sort((a, b) => it[b].idn - it[a].idn);
  else if (order === 'id_asc') res.sort((a, b) => it[a].idn - it[b].idn);
  else if (order === 'random') {
    // related posts (a parent and its children, an e621 pool) get one random spot together, the parent first, then in post order
    const fam = families(), h = new Map(res.map(i => [i, hash(fam[i], S.seed)]));
    const top = i => (it[i].site + '_' + it[i].idn === fam[i] ? 0 : 1);
    res.sort((a, b) => h.get(a) - h.get(b) || (fam[a] < fam[b] ? -1 : fam[a] > fam[b] ? 1 : 0) || top(a) - top(b) || it[a].idn - it[b].idn);
  }
}
// which "family" each post belongs to: its pool (e621), else the top parent it leads to (also through parents that aren't downloaded)
function families() {
  const it = S.items;
  if (S.famFor === it) return S.fam;
  const byPost = new Map();
  for (const x of it) if (x.idn) byPost.set(x.site + '_' + x.idn, x);
  const fam = new Array(it.length);
  for (const x of it) {
    if (x.pools && x.pools.length) { fam[x.i] = x.site + ':pool' + Math.min(...x.pools); continue; }
    let key = x.idn ? x.site + '_' + x.idn : x.k, r = x, n = 0;
    while (r.parent && n++ < 20) {
      key = r.site + '_' + r.parent;
      const up = byPost.get(key);
      if (!up || up === x) break;
      if (up.pools && up.pools.length) { key = up.site + ':pool' + Math.min(...up.pools); break; }
      r = up;
    }
    fam[x.i] = key;
  }
  S.fam = fam; S.famFor = it;
  return fam;
}

// ------------------------------------------------------------------ folders
function getFolder(id) { return S.data.folders.find(f => f.id === id); }
function childrenOf(id) { return S.data.folders.filter(f => (f.parent || null) === (id || null)).sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true })); }
function descendants(id) { const out = []; const walk = p => childrenOf(p).forEach(c => { out.push(c); walk(c.id); }); walk(id); return out; }
function folderPath(f) { const p = []; let c = f; while (c) { p.unshift(c); c = c.parent ? getFolder(c.parent) : null; } return p; }
let folderCountCache = null;
function folderCountOf(k) {
  if (!folderCountCache) { folderCountCache = new Map(); for (const f of S.data.folders) for (const x of f.items) folderCountCache.set(x, (folderCountCache.get(x) || 0) + 1); }
  return folderCountCache.get(k) || 0;
}
function foldersChanged() { folderCountCache = null; saveData(); renderFolderTree(); }
function createFolder(name, parent) {
  const f = { id: newId(), name, parent: parent || null, items: [], open: true, created: Date.now() };
  S.data.folders.push(f);
  if (parent) { const p = getFolder(parent); if (p) p.open = true; }
  foldersChanged();
  return f;
}
function addToFolder(fid, keys) {
  const f = getFolder(fid); if (!f) return 0;
  const have = new Set(f.items); let n = 0;
  for (const k of keys) if (!have.has(k)) { f.items.push(k); have.add(k); n++; }
  foldersChanged();
  toast(n ? `Added ${n} to “${f.name}”` : `Already in “${f.name}”`);
  if (S.scope === 'folder:' + fid) refresh(false);
  return n;
}
function removeFromFolder(fid, keys) {
  const f = getFolder(fid); if (!f) return;
  const rm = new Set(keys); f.items = f.items.filter(k => !rm.has(k));
  foldersChanged();
}
function setFav(keys, on) {
  const now = Date.now();
  keys.forEach((k, n) => { if (on) S.data.favorites[k] = S.data.favorites[k] || now + n; else delete S.data.favorites[k]; });
  saveData(); updateCounts();
}

// ------------------------------------------------------------------ rendering
function updateCounts() {
  $('#countAll').textContent = S.loaded ? fmt(S.items.length) : '';
  $('#countFav').textContent = fmt(Object.keys(S.data.favorites).filter(k => S.byKey.has(k)).length);
}

function renderFolderTree() {
  const box = $('#folderTree');
  box.innerHTML = '';
  if (!S.data.folders.length) { box.innerHTML = '<div class="f-empty">No folders yet. Press ＋ to make one, then drag pictures onto it.</div>'; return; }
  const frag = document.createDocumentFragment();
  const walk = (parent, depth) => {
    for (const f of childrenOf(parent)) {
      const kids = childrenOf(f.id).length;
      const row = document.createElement('div');
      row.className = 'f-row' + (S.scope === 'folder:' + f.id ? ' on' : '');
      row.dataset.fid = f.id;
      row.draggable = true;
      row.style.paddingLeft = (8 + depth * 16) + 'px';
      row.innerHTML = `<span class="caret ${kids ? (f.open ? 'open' : '') : 'none'}">▶</span>
        <svg viewBox="0 0 24 24"><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h4l2 2h9A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z"/></svg>
        <span class="f-name">${esc(f.name)}</span><em>${f.items.filter(k => S.byKey.has(k)).length || ''}</em>`;
      frag.appendChild(row);
      if (kids && f.open) walk(f.id, depth + 1);
    }
  };
  walk(null, 0);
  box.appendChild(frag);
}

function renderTagSidebar() {
  const counts = new Map();
  const lim = Math.min(S.results.length, 30000);
  for (let n = 0; n < lim; n++) for (const t of S.items[S.results[n]].tags) counts.set(t, (counts.get(t) || 0) + 1);
  const inQuery = new Set(parseQuery(S.query).inc.map(t => typeof t === 'object' ? t.p : t));
  const all = Array.from(counts).filter(([t]) => !inQuery.has(t)).sort((a, b) => b[1] - a[1]);
  const special = all.filter(([t]) => typeOf(t) !== 'general' && typeOf(t) !== 'meta').slice(0, 15)
    .sort((a, b) => TYPE_ORDER.indexOf(typeOf(a[0])) - TYPE_ORDER.indexOf(typeOf(b[0])) || b[1] - a[1]);
  const top = special.concat(all.filter(([t]) => !special.some(s => s[0] === t)).slice(0, 40 - special.length));
  const ul = $('#tagList');
  ul.innerHTML = top.map(([t, n]) => `<li data-tag="${esc(t)}"><span class="t-name tt-${typeOf(t)}" title="${esc(nice(t))} · ${TYPE_LABEL[typeOf(t)]}">${esc(nice(t))}</span><span class="t-n">${fmt(n)}</span>${OPS}</li>`).join('')
    || '<li class="f-empty">No tags here.</li>';
}

function renderHead() {
  let title = 'All posts', crumbs = '';
  if (S.scope === 'fav') title = 'Favorites';
  else if (S.scope.startsWith('folder:')) {
    const f = getFolder(S.scope.slice(7));
    if (f) {
      const path = folderPath(f);
      title = f.name;
      crumbs = path.slice(0, -1).map(p => `<a data-go="folder:${p.id}">${esc(p.name)}</a>`).join(' › ');
    } else title = 'Folder not found';
  }
  $('#viewTitle').textContent = title;
  $('#crumbs').innerHTML = crumbs;
  $('#viewMeta').textContent = S.loaded ? `${fmt(S.results.length)} ${S.results.length === 1 ? 'post' : 'posts'}${S.query ? ' matching' : ''}` : '';
  $$('#sidebar > .lib-nav .nav-item').forEach(a => a.classList.toggle('on', a.dataset.scope === S.scope));
  // sort menu: "Recently added here" only makes sense in favorites / folders
  $('#sort').options[0].disabled = S.scope === 'all';
}

function renderSubfolders() {
  const box = $('#subfolders');
  box.innerHTML = '';
  if (!S.scope.startsWith('folder:') || S.query) return;
  const kids = childrenOf(S.scope.slice(7));
  box.innerHTML = kids.map(f => {
    const live = f.items.filter(k => S.byKey.has(k));
    const cover = live.length ? S.byKey.get(live[live.length - 1]) : null;
    return `<div class="fcard" data-go="folder:${f.id}">${cover ? `<img src="${thumbUrl(cover)}" loading="lazy"${gated(cover) ? ' class="gated-img"' : ''}>` : ''}
      <div class="fc-label"><svg viewBox="0 0 24 24"><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h4l2 2h9A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z"/></svg>${esc(f.name)}<em>${live.length}</em></div></div>`;
  }).join('');
}

function makeTile(it, n) {
  const d = document.createElement('div');
  d.className = 'tile' + (S.selected.has(it.k) ? ' sel' : '') + (gated(it) ? ' gated' : '');
  d.dataset.n = n;
  d.draggable = true;
  const fav = !!S.data.favorites[it.k];
  d.innerHTML = `<img loading="lazy" decoding="async" src="${thumbUrl(it)}" alt="" onerror="clientThumb(this)">`
    + `<span class="badges">${prefs().noSiteBadge ? '' : it.sites.slice(0, 3).map(x => { const si = siteInfo(x); return `<span class="badge site" style="--sc:${si.color}" title="${esc(si.name)}">${esc(si.short)}</span>`; }).join('')}`
    + (it.type !== 'image' ? `<span class="badge ${it.type}">${it.type === 'video' ? 'VIDEO' : 'GIF'}</span>` : '') + `</span>`
    + (it.rating ? `<span class="rate r-${it.rating}" title="${RATING_NAME[it.rating]}"></span>` : '')
    + `<button class="t-fav${fav ? ' on' : ''}" title="Favorite">♥</button><span class="t-check"></span><span class="gate-lock">🔒</span>`;
  return d;
}

const paged = () => prefs().paging === 'pages';
const perPage = () => Math.max(5, Math.min(1000, +prefs().perPage || 60));
function pageCount() { return Math.max(1, Math.ceil(S.results.length / perPage())); }
function renderPage() {
  const grid = $('#grid');
  const pages = pageCount();
  S.page = Math.max(1, Math.min(S.page, pages));
  const start = (S.page - 1) * perPage(), end = Math.min(S.results.length, start + perPage());
  const frag = document.createDocumentFragment();
  for (let n = start; n < end; n++) frag.appendChild(makeTile(S.items[S.results[n]], n));
  grid.appendChild(frag);
  S.rendered = end;
  renderPager();
}
function renderPager() {
  const box = $('#pager');
  const pages = pageCount();
  if (!paged() || pages <= 1) { box.innerHTML = ''; return; }
  const cur = S.page, want = new Set([1, pages]);
  for (let i = cur - 3; i <= cur + 3; i++) if (i >= 1 && i <= pages) want.add(i);
  const nums = Array.from(want).sort((a, b) => a - b);
  let html = `<button class="pg" data-p="${cur - 1}" ${cur === 1 ? 'disabled' : ''} title="Previous page (←)">‹</button>`;
  nums.forEach((n, i) => {
    if (i && n - nums[i - 1] > 1) html += '<span class="pg-gap">…</span>';
    html += `<button class="pg ${n === cur ? 'on' : ''}" data-p="${n}">${fmt(n)}</button>`;
  });
  html += `<button class="pg" data-p="${cur + 1}" ${cur === pages ? 'disabled' : ''} title="Next page (→)">›</button>`;
  html += `<span class="pg-jump">Page <input type="number" min="1" max="${pages}" value="${cur}"> of ${fmt(pages)}</span>`;
  box.innerHTML = html;
}
function gotoPage(n) {
  n = Math.max(1, Math.min(pageCount(), n));
  if (n !== S.page) go(S.scope, S.query, n);
}
function renderMore() {
  if (paged()) return;
  const grid = $('#grid');
  const end = Math.min(S.results.length, S.rendered + PAGE);
  if (end <= S.rendered) return;
  const frag = document.createDocumentFragment();
  for (let n = S.rendered; n < end; n++) frag.appendChild(makeTile(S.items[S.results[n]], n));
  grid.appendChild(frag);
  S.rendered = end;
  requestAnimationFrame(fillCheck);
}
function fillCheck() {
  if (paged()) return;
  const main = $('#main'), s = $('#sentinel');
  if (S.rendered < S.results.length && s.getBoundingClientRect().top < main.getBoundingClientRect().bottom + 1400) renderMore();
}

function renderEmpty() {
  const e = $('#empty');
  if (!S.roots.length) {
    e.innerHTML = `<h2>Welcome to BooruWare</h2><p>${S.local ? 'Download your first posts, or choose a folder with downloads you already have.' : 'Nothing has been downloaded yet. Downloads are made on the PC.'}<br>Your files stay where they are; nothing is copied.</p>
      ${S.local ? '<button class="big-btn" id="fetchFirst">Download posts…</button> <button class="big-btn ghost-btn" id="pickFirst">Choose downloads folder…</button>' : ''}
      <p><a href="#" id="quickFirst">New here? Read the quickstart guide</a></p>`;
    e.classList.remove('hidden');
    if ($('#pickFirst')) $('#pickFirst').onclick = () => openSettings('library');
    if ($('#fetchFirst')) $('#fetchFirst').onclick = () => { location.hash = '#fetch'; };
    $('#quickFirst').onclick = ev => { ev.preventDefault(); openHelp('start'); };
    return;
  }
  if (S.results.length) { e.classList.add('hidden'); return; }
  let msg = 'Nothing matches this search.' + (ratingsLimited() ? ' Some ratings are hidden by the rating buttons at the top.' : '')
    + (S.allSites.some(x => !siteOn(x)) ? ' Some sites are hidden in the Sites list.' : '');
  if (!S.items.length) msg = 'No downloads found. If you moved or renamed your downloads folder, choose it again in Settings › Library, then press Rescan.';
  else if (!RATING_KEYS.some(ratingOn)) msg = 'All ratings are switched off. Turn some on with the G S Q E buttons at the top.';
  else if (S.scope === 'fav' && !S.query && !Object.keys(S.data.favorites).length) msg = 'No favorites yet. Hover a picture and press ♥.';
  else if (S.scope.startsWith('folder:') && !S.query && !getFolder(S.scope.slice(7))?.items.length) msg = childrenOf(S.scope.slice(7)).length ? '' : 'This folder is empty. Drag pictures onto it in the sidebar, or use “Add to folder”.';
  e.innerHTML = msg ? `<p>${msg}</p>` : '';
  e.classList.toggle('hidden', !msg);
}

function refresh(resetScroll = true) {
  if (!S.loaded) return;
  const main = $('#main');
  const keep = main.scrollTop;
  runSearch();
  $('#grid').innerHTML = '';
  S.rendered = 0;
  renderHead(); renderSubfolders(); renderTagSidebar(); renderSiteList(); renderEmpty(); updateCounts(); renderFolderTree(); updateSelBar();
  if (paged()) {
    renderPage();
    main.scrollTop = resetScroll ? 0 : keep;
    return;
  }
  $('#pager').innerHTML = '';
  renderMore();
  if (resetScroll) main.scrollTop = 0;
  else { while (S.rendered < S.results.length && main.scrollHeight < keep + main.clientHeight) renderMore(); main.scrollTop = keep; }
}

// ------------------------------------------------------------------ navigation (back / forward work too)
function go(scope, query, page) {
  const h = new URLSearchParams();
  h.set('s', scope ?? S.scope);
  const q = query ?? S.query;
  if (q) h.set('q', q);
  if (page > 1) h.set('p', page);
  const next = '#' + h.toString();
  if (location.hash === next) applyHash(); else location.hash = next;
}
function applyHash() {
  if (location.hash === '#fetch' && S.local && typeof showFetch === 'function') { showFetch(); return; }
  if (typeof hideFetch === 'function') hideFetch();
  const h = new URLSearchParams(location.hash.slice(1));
  S.scope = h.get('s') || 'all';
  S.query = h.get('q') || '';
  S.page = +h.get('p') || 1;
  if (S.scope.startsWith('folder:') && !getFolder(S.scope.slice(7))) S.scope = 'all';
  $('#search').value = S.query ? S.query + ' ' : '';
  $('#clearSearch').classList.toggle('hidden', !S.query);
  clearSelection(true);
  closeViewer();
  refresh(true);
}
function searchTag(tag) { go('all', tag); }
function addToQuery(token) {
  const toks = S.query.split(/\s+/).filter(Boolean).filter(t => t !== token && t !== '-' + token.replace(/^-/, '') && t !== token.replace(/^-/, ''));
  toks.push(token);
  go(S.scope, toks.join(' '));
}

// ------------------------------------------------------------------ selection
function updateSelBar() {
  const n = S.selected.size;
  document.body.classList.toggle('selecting', n > 0);
  $('#selbar').classList.toggle('hidden', n === 0);
  if (!n) return;
  $('#selCount').textContent = `${fmt(n)} selected`;
  $('#selRemove').classList.toggle('hidden', !S.scope.startsWith('folder:'));
  const allFav = Array.from(S.selected).every(k => S.data.favorites[k]);
  $('#selFav').classList.toggle('hidden', allFav);
  $('#selUnfav').classList.toggle('hidden', !allFav && S.scope !== 'fav');
}
function toggleSel(n, range) {
  const it = S.items[S.results[n]];
  if (range && S.anchor >= 0) {
    const [a, b] = S.anchor < n ? [S.anchor, n] : [n, S.anchor];
    for (let x = a; x <= b; x++) S.selected.add(S.items[S.results[x]].k);
  } else {
    if (S.selected.has(it.k)) S.selected.delete(it.k); else S.selected.add(it.k);
    S.anchor = n;
  }
  $$('.tile').forEach(t => t.classList.toggle('sel', S.selected.has(S.items[S.results[+t.dataset.n]].k)));
  updateSelBar();
}
function clearSelection(silent) {
  S.selected.clear(); S.anchor = -1;
  if (!silent) $$('.tile.sel').forEach(t => t.classList.remove('sel'));
  updateSelBar();
}
function selectAll() {
  S.results.forEach(i => S.selected.add(S.items[i].k));
  $$('.tile').forEach(t => t.classList.add('sel'));
  updateSelBar();
}

// ------------------------------------------------------------------ menus & dialogs
function closeMenu() { $('#menu').classList.add('hidden'); $('#menu').innerHTML = ''; }
function placeMenu(x, y) {
  const m = $('#menu');
  m.classList.remove('hidden');
  const r = m.getBoundingClientRect();
  m.style.left = Math.max(8, Math.min(x, innerWidth - r.width - 8)) + 'px';
  m.style.top = Math.max(8, Math.min(y, innerHeight - r.height - 8)) + 'px';
}
function showMenu(x, y, entries) {
  const m = $('#menu');
  m.innerHTML = entries.map((e, i) => e === '-' ? '<div class="m-sep"></div>' : `<div class="m-item ${e.cls || ''}" data-i="${i}">${e.label}</div>`).join('');
  m.onclick = ev => { const el = ev.target.closest('.m-item'); if (!el) return; const e = entries[+el.dataset.i]; closeMenu(); e.run(); };
  placeMenu(x, y);
}
// folder picker: checkmarks show folders that already hold all chosen pictures
function folderPicker(anchorEl, keys, onDone) {
  const m = $('#menu');
  const r = anchorEl.getBoundingClientRect();
  const draw = filter => {
    const rows = [];
    const walk = (p, depth) => childrenOf(p).forEach(f => {
      if (!filter || f.name.toLowerCase().includes(filter)) {
        const has = keys.every(k => f.items.includes(k));
        rows.push(`<div class="m-item" data-fid="${f.id}" style="padding-left:${10 + (filter ? 0 : depth * 14)}px"><span class="ck">${has ? '✓' : ''}</span>${esc(f.name)}</div>`);
      }
      walk(f.id, depth + 1);
    });
    walk(null, 0);
    $('.m-list', m).innerHTML = rows.join('') || '<div class="m-none">No folders found</div>';
  };
  m.innerHTML = `<input class="m-filter" placeholder="Find folder…"><div class="m-list"></div><div class="m-sep"></div><div class="m-item" data-new="1">＋ New folder…</div>`;
  draw('');
  const inp = $('.m-filter', m);
  inp.oninput = () => draw(inp.value.trim().toLowerCase());
  m.onclick = async ev => {
    const el = ev.target.closest('.m-item'); if (!el) return;
    if (el.dataset.new) {
      closeMenu();
      const name = await promptModal('New folder', '', 'Folder name');
      if (name) { const f = createFolder(name, null); addToFolder(f.id, keys); onDone && onDone(); }
      return;
    }
    const f = getFolder(el.dataset.fid);
    if (keys.every(k => f.items.includes(k))) { removeFromFolder(f.id, keys); toast(`Removed from “${f.name}”`); if (S.scope === 'folder:' + f.id) refresh(false); }
    else addToFolder(f.id, keys);
    draw(inp.value.trim().toLowerCase());
    onDone && onDone();
  };
  placeMenu(r.left, r.bottom + 6);
  if (r.bottom + m.offsetHeight > innerHeight) placeMenu(r.left, r.top - m.offsetHeight - 6);
  inp.focus();
}

function modal(html) {
  $('#modal').classList.remove('wide');
  $('#modal').innerHTML = html;
  $('#modalBack').classList.remove('hidden');
  return $('#modal');
}
let modalCancel = null;
function closeModal() {
  $('#modalBack').classList.add('hidden'); $('#modal').innerHTML = ''; $('#modal').classList.remove('wide');
  const c = modalCancel; modalCancel = null; if (c) c();
}
function promptModal(title, value, placeholder) {
  return new Promise(resolve => {
    const m = modal(`<h2>${esc(title)}</h2><div class="row"><input type="text" id="pIn" placeholder="${esc(placeholder || '')}"></div>
      <div class="actions"><button class="btn" id="pNo">Cancel</button><button class="btn primary" id="pOk">OK</button></div>`);
    const inp = $('#pIn', m); inp.value = value || ''; inp.focus(); inp.select();
    const done = v => { modalCancel = null; closeModal(); resolve(v); };
    modalCancel = () => resolve(null);
    $('#pOk', m).onclick = () => done(inp.value.trim() || null);
    $('#pNo', m).onclick = () => done(null);
    inp.onkeydown = e => { if (e.key === 'Enter') done(inp.value.trim() || null); if (e.key === 'Escape') done(null); };
  });
}
async function lockNow() { flushData(); try { await api.post('/api/auth/logout'); } catch { } toLogin(); }
function confirmModal(title, text, okLabel) {
  return new Promise(resolve => {
    const m = modal(`<h2>${esc(title)}</h2><p>${text}</p><div class="actions"><button class="btn" id="cNo">Cancel</button><button class="btn danger" id="cOk">${esc(okLabel || 'OK')}</button></div>`);
    modalCancel = () => resolve(false);
    $('#cOk', m).onclick = () => { modalCancel = null; closeModal(); resolve(true); };
    $('#cNo', m).onclick = () => { closeModal(); };
    $('#cOk', m).focus();
  });
}

// ------------------------------------------------------------------ settings (changes apply right away)
const SET_TABS = [
  ['library', 'Library', true],
  ['display', 'Display', false],
  ['share', 'Phone & devices', false],
  ['password', 'Password & sign-in', false],
  ['privacy', 'Privacy & encryption', true],
  ['addons', 'Addons', false],
  ['help', 'Help', false],
  ['about', 'About', false],
];
let setTab = 'display';
function settingsShell(body) {
  const tabs = SET_TABS.filter(t => S.local || !t[2]);
  const at = tabs.findIndex(t => t[0] === 'addons');
  tabs.splice(at + 1, 0, ...ADDON_TABS.map(t => [t.key, t.title]));
  return `<div class="set-wrap"><nav class="set-tabs">${tabs.map(t => `<button data-tab="${t[0]}" class="${t[0] === setTab ? 'on' : ''}">${t[1]}</button>`).join('')}</nav>
    <div class="set-body">${body}</div></div>
    <div class="actions"><button class="btn primary" id="sDone">Done</button></div>`;
}
async function openSettings(tab) {
  if (tab) setTab = tab;
  if (!S.local && setTab === 'library') setTab = 'display';
  const m = modal('<div class="set-loading">Loading…</div>');
  $('#modal').classList.add('wide');
  const addonTab = ADDON_TABS.find(t => t.key === setTab);
  try {
    if (addonTab) {
      m.innerHTML = settingsShell(`<h2>${esc(addonTab.title)}</h2><div id="addonTabBody"></div>`);
      await addonTab.render($('#addonTabBody', m));
    } else await (SET_RENDER[setTab] || SET_RENDER.display)(m);
  }
  catch (e) { console.error(e); m.innerHTML = settingsShell('<p>Something went wrong loading this page.</p>'); }
  $$('.set-tabs button', m).forEach(b => b.onclick = () => openSettings(b.dataset.tab));
  const done = $('#sDone', m); if (done) done.onclick = closeModal;
}

const SET_RENDER = {
  async library(m) {
    const st = await api.get('/api/settings');
    const lists = { roots: st.roots.slice(), localRoots: (st.localRoots || []).slice() };
    const changed = () => JSON.stringify(lists.roots) !== JSON.stringify(st.roots) || JSON.stringify(lists.localRoots) !== JSON.stringify(st.localRoots || []);
    const block = (key, title, text, example) => `
        <div class="set-label">${title}</div>
        <p class="small">${text}</p>
        <div class="root-list">${lists[key].map((r, i) => `<div class="root ${(st.missing || []).includes(r) ? 'missing' : ''}"><span title="${esc(r)}">${esc(r)}</span>${(st.missing || []).includes(r) ? '<em class="miss">⚠ folder not found</em>' : ''}<button class="icon-btn small" data-rm="${key}:${i}" title="Remove">✕</button></div>`).join('') || '<div class="small">None yet.</div>'}</div>
        <div class="row"><button class="btn" data-pick="${key}">Browse…</button><input type="text" data-path="${key}" placeholder="…or paste a folder path, e.g. ${example}"><button class="btn" data-add="${key}">Add</button></div>`;
    const draw = () => {
      m.innerHTML = settingsShell(`<h2>Library</h2>
        ${block('roots', 'Download folders', "Where BooruWare saves downloads (the first one is used unless you pick another on the Download page). Every collection folder inside is read automatically. Old BooruFetcher download folders work as they are.", 'D:\\Booru downloads')}
        <div class="section">${block('localRoots', 'Your own files (Local)', 'Folders with your own pictures and videos that are not from a booru. Everything in them and their subfolders shows up as <b>Local files</b> (tick “Local files” in the Sites list). Subfolder names become tags, so you can search them.', 'D:\\Pictures\\Memes')}</div>
        <p class="small" style="margin-top:12px">Files are never copied, moved or changed.</p>
        <div class="row" style="margin-top:8px"><button class="btn primary" id="sSaveRoots" ${changed() ? '' : 'disabled'}>Save folders</button><span style="flex:1"></span><button class="btn" id="sRescan">Rescan library</button></div>`);
      $$('[data-rm]', m).forEach(b => b.onclick = () => { const [k, i] = b.dataset.rm.split(':'); lists[k].splice(+i, 1); draw(); });
      $$('[data-pick]', m).forEach(b => b.onclick = async () => {
        const key = b.dataset.pick;
        b.disabled = true; b.textContent = 'Choose in the window…';
        toast('A folder window opened. If you can\'t see it, look for it on the taskbar.');
        let r = {};
        try { r = await api.post('/api/pickfolder', { kind: key, start: lists[key][0] || lists.roots[0] || '' }); }
        catch { r = { error: 'BooruWare did not answer' }; }
        if (r.path) { if (!lists[key].includes(r.path)) lists[key].push(r.path); draw(); return; }
        b.disabled = false; b.textContent = 'Browse…';
        if (r.error) toast('The folder window could not be opened: ' + r.error + '. Paste the folder path instead.');
      });
      $$('[data-add]', m).forEach(b => b.onclick = () => {
        const v = $(`[data-path="${b.dataset.add}"]`, m).value.trim().replace(/^"|"$/g, '');
        if (v) { lists[b.dataset.add].push(v); draw(); }
      });
      $('#sRescan', m).onclick = async () => { closeModal(); await rescan(); };
      $('#sSaveRoots', m).onclick = async () => {
        closeModal(); toast('Scanning library…');
        const res = await api.post('/api/settings', lists);
        if (res.roots.length + res.localRoots.length < lists.roots.length + lists.localRoots.length) toast('Some folders could not be found (or were added twice) and were left out');
        await reloadLibrary();
      };
      $$('.set-tabs button', m).forEach(b => b.onclick = () => openSettings(b.dataset.tab));
      $('#sDone', m).onclick = closeModal;
    };
    draw();
  },

  async display(m) {
    m.innerHTML = settingsShell(`<h2>Display</h2>
      <div class="set-label">Look</div>
      <div class="th-grid" id="sTheme">${THEMES.map(t => `<button class="th-card ${t.id === themeNow().id ? 'on' : ''}" data-v="${t.id}">${themeIco(t)}<span>${esc(t.name)}</span><span class="th-swatch">${t.sw.map(c => `<i style="background:${c}"></i>`).join('')}</span></button>`).join('')}</div>
      <div class="section">
        <div class="set-label">Browsing</div>
        <div class="seg" id="sPaging">
          <button data-v="endless" class="${paged() ? '' : 'on'}">Endless scroll</button>
          <button data-v="pages" class="${paged() ? 'on' : ''}">Pages</button>
        </div>
        <div class="row ${paged() ? '' : 'dim'}" id="sPerRow" style="margin-top:10px"><span>Posts per page</span><input type="number" id="sPer" min="5" max="1000" step="5" value="${perPage()}"></div>
      </div>
      <div class="section">
        <label class="check"><input type="checkbox" id="sCrop" ${prefs().crop !== false ? 'checked' : ''}> Crop thumbnails to fill the squares</label>
        <label class="check"><input type="checkbox" id="sSiteBadge" ${prefs().noSiteBadge ? '' : 'checked'}> Show the site on each thumbnail</label>
        <label class="check"><input type="checkbox" id="sHover" ${prefs().noHoverVideo ? '' : 'checked'}> Play GIFs and videos when hovering a thumbnail (mouse only)</label>
      </div>`);
    $$('#sTheme button', m).forEach(b => b.onclick = () => {
      setTheme(b.dataset.v);
      $$('#sTheme button', m).forEach(x => x.classList.toggle('on', x === b));
    });
    $$('#sPaging button', m).forEach(b => b.onclick = () => {
      prefs().paging = b.dataset.v; saveData();
      $$('#sPaging button', m).forEach(x => x.classList.toggle('on', x === b));
      $('#sPerRow', m).classList.toggle('dim', b.dataset.v !== 'pages');
      go(S.scope, S.query);
    });
    $('#sPer', m).onchange = () => {
      prefs().perPage = Math.max(5, Math.min(1000, Math.round(+$('#sPer', m).value || 60)));
      $('#sPer', m).value = prefs().perPage; saveData(); if (paged()) go(S.scope, S.query);
    };
    $('#sCrop', m).onchange = () => { prefs().crop = $('#sCrop', m).checked; document.body.classList.toggle('crop', prefs().crop); saveData(); };
    $('#sHover', m).onchange = () => { prefs().noHoverVideo = !$('#sHover', m).checked; saveData(); };
    $('#sSiteBadge', m).onchange = () => { prefs().noSiteBadge = !$('#sSiteBadge', m).checked; saveData(); refresh(false); };
  },

  async share(m) {
    const st = await api.get('/api/share');
    const first = st.urls[0];
    const on = st.on, https = st.https !== false;
    const certUrl = first && https ? first + '/BooruWare-CA.cer' : '';
    // encrypted (https) or not: a tick box on the PC, with what unticking it means
    const encRow = S.local ? `<div class="enc-row">
        <label class="check"><input type="checkbox" id="sHttps" ${https ? 'checked' : ''}> Encrypt the connection (HTTPS) <span class="small">- recommended</span></label>
        <p class="small enc-note">Unticking this makes phones connect with plain <b>http://</b>: no certificate warnings and nothing to install, but your password and pictures travel <b>unencrypted</b> over your Wi-Fi, so anyone else on the same network could see them. Only untick it on your own private home network that you trust. Keeping the screen awake during Goon Controller sessions also needs encryption.</p>
      </div>` : '';
    const switchRow = S.local
      ? `<label class="switch-row"><span><b>Allow phones and other devices</b><br><span class="small">Lets devices on this home network open BooruWare with your password.</span></span>
           <span class="switch ${on ? 'on' : ''}" id="sShare" role="switch" aria-checked="${on}" tabindex="0"><i></i></span></label>`
      : `<p>You are connected from another device. Phone access can only be switched on or off on the PC.</p>`;
    const panel = !on ? (S.local ? `<p class="small" style="margin-top:14px">When this is on, you'll get an address and a QR code to open on your phone.</p>` : '') : `
      <div class="share-box">
        <div class="qr" id="sQr">${first ? BBQR.svg(first, 176) : ''}</div>
        <div>
          <div class="set-label">On your phone</div>
          <p>Connect the phone to the <b>same Wi-Fi</b> as this PC, then scan the code with the camera or type this address in the browser:</p>
          <div class="addr" id="sAddr">${first ? esc(first) : 'No network address found'}</div>
          ${st.urls.length > 1 ? `<p class="small">This PC has more than one address. If the phone can't connect, try another one:</p>
            <div class="addr-pick">${st.urls.map((u, i) => `<button class="btn ${i ? '' : 'on'}" data-url="${esc(u)}">${esc(u.replace(/^https?:\/\//, ''))}</button>`).join('')}</div>` : ''}
          ${https ? `<p class="small">The first time, the phone shows a “connection is not private” warning. That is expected: tap <b>Advanced → Continue/Proceed</b>, or install the certificate below to get rid of it.</p>`
            : `<p class="small">⚠ Not encrypted: the phone connects with plain http://, without certificate warnings. Your password and pictures are not encrypted on your network.</p>`}
        </div>
      </div>
      <details class="help-box" ${window.BooruWareApp ? 'open' : ''}><summary>📱 The BooruWare app for Android (optional)</summary>
        <p>Instead of the browser, you can use the BooruWare app: it finds this PC on your Wi-Fi by itself, remembers it, stays signed in and has no certificate warnings. Phones still only browse: downloading, deleting and settings stay on the PC.</p>
        <div class="row app-get"><div class="qr small-qr">${BBQR.svg(APP_URL, 120)}</div>
          <div><p>To install it, scan this code with the phone's camera (or open the download page on the phone), download the newest <b>.apk</b> under <i>Assets</i>, open it and allow installing when Android asks. Updates install the same way.</p>
          <button class="btn" onclick="openUrl(APP_URL)">Open the download page ↗</button></div></div>
        ${https && st.pairCode ? `<p>When the app asks, check that it shows this pairing code: <b class="pair-code">${esc(st.pairCode)}</b> (${esc(st.pcName || '')})</p>` : ''}
      </details>
      ${https ? `<details class="help-box"><summary>Remove the security warning on your phone (optional)</summary>
        <p>Install BooruWare's own certificate once. Only do this if this PC is yours: the certificate lets your phone trust this PC's BooruWare.</p>
        <div class="row"><div class="qr small-qr">${certUrl ? BBQR.svg(certUrl, 120) : ''}</div><div><p class="small">Open this on the phone (scan or type) to download the certificate:</p><div class="addr small-addr">${esc(certUrl)}</div></div></div>
        <p><b>Android</b> - after downloading, close the browser and open the phone's own <b>Settings app</b> (the gear icon on your home screen or in the app list; not BooruWare's settings):</p>
        <ol class="small-steps">
          <li>Tap <i>Security & privacy</i> (on some phones: <i>Security</i>, or <i>Biometrics and security</i> on Samsung).</li>
          <li>Tap <i>More security settings</i> (or <i>Other security settings</i> / <i>Advanced</i>).</li>
          <li>Tap <i>Encryption & credentials</i> → <i>Install a certificate</i> (or <i>Install from device storage</i>) → <i>CA certificate</i>.</li>
          <li>Tap <i>Install anyway</i>, then pick <i>BooruWare-CA.cer</i> from your <i>Downloads</i>.</li>
        </ol>
        <p class="small">Can't find it? Open the phone's Settings app and type <b>certificate</b> in its search bar at the top.</p>
        <p><b>iPhone / iPad</b> - open the link above in <b>Safari</b> and tap <i>Allow</i>. Then, in the phone's own <b>Settings app</b>:</p>
        <ol class="small-steps">
          <li><i>General → VPN & Device Management → BooruWare Local CA → Install</i>.</li>
          <li><i>General → About → Certificate Trust Settings</i> and switch on <i>BooruWare Local CA</i>.</li>
        </ol>
        <p class="small">You can remove it again in the same settings at any time. Too much hassle? Untick <i>Encrypt the connection</i> above instead (see the warning there).</p>
      </details>` : ''}`;
    m.innerHTML = settingsShell(`<h2>Phone & other devices</h2>${switchRow}${encRow}${panel}
      <details class="help-box"><summary>Can't connect? Troubleshooting</summary>
        <ul>
          <li>The phone must be on the <b>same Wi-Fi/network</b> as the PC: not mobile data, not a guest network.</li>
          <li>Windows must treat your network as <b>Private</b>: <i>Settings → Network & internet → Wi-Fi (or Ethernet) → your network → Network profile type: Private</i>. On “Public” networks BooruWare stays blocked on purpose.</li>
          <li><b>VPN</b> on the PC or phone: turn on “Allow LAN” / “Local network sharing” in the VPN app (or pause the VPN). A VPN also gives the PC an extra address; BooruWare shows your normal Wi-Fi/Ethernet address first, but if the phone times out, try the other addresses above.</li>
          <li>If Windows asked whether to allow <i>Windows PowerShell</i> through the firewall, choose <b>Allow</b> for private networks. If you pressed Cancel, turn this switch off and on again.</li>
          <li>Some routers block devices from seeing each other (“AP/client isolation”), especially on guest networks.</li>
          <li>The PC's address can change after a restart of the router. Open this page again for the current address and QR code.</li>
          <li>Deleting files only works on the PC itself.</li>
        </ul>
      </details>`);
    $$('.addr-pick button', m).forEach(b => b.onclick = () => {
      $$('.addr-pick button', m).forEach(x => x.classList.toggle('on', x === b));
      $('#sQr', m).innerHTML = BBQR.svg(b.dataset.url, 176);
      $('#sAddr', m).textContent = b.dataset.url;
    });
    const enc = $('#sHttps', m);
    if (enc) enc.onchange = async () => {
      const want = enc.checked;
      if (!want && !(await confirmModal('Turn off encryption?', 'Phones will connect with plain <b>http://</b>. There are no certificate warnings anymore, but your password and your pictures travel <b>unencrypted</b> over your Wi-Fi, so anyone else on the same network could see them.<br><br>Only do this on your own private home network that you trust.', 'Turn off encryption'))) { openSettings('share'); return; }
      try {
        const r = await api.post('/api/share', { https: want });
        if (r.ok === false && r.error) toast(r.error);
        toast(want ? 'Encryption on: phones use https://' : 'Encryption off: phones use http://');
      } catch { toast('Could not change it'); }
      openSettings('share');
    };
    const sw = $('#sShare', m);
    if (sw) {
      const flip = async () => {
        if (!on) { await turnOnSharing(); return; }
        sw.classList.remove('on');
        try { await api.post('/api/share', { on: false }); toast('Phone access turned off'); } catch { toast('Could not turn it off'); }
        openSettings('share');
      };
      sw.onclick = flip;
      sw.onkeydown = e => { if (e.key === ' ') { e.preventDefault(); flip(); } };
    }
  },

  async password(m) {
    const d = await api.get('/api/auth/devices');
    // "idle" = seconds since the device last talked to BooruWare (an open window checks in every 15 seconds)
    const seen = x => {
      const s = x.idle || 0;
      if (x.current || s < 45) return '<span class="dev-on">● online now</span>';
      const t = s < 120 ? 'just now' : s < 3600 ? Math.round(s / 60) + ' min ago' : s < 86400 ? Math.round(s / 3600) + ' h ago' : Math.round(s / 86400) + (s < 172800 ? ' day ago' : ' days ago');
      return 'last active ' + t;
    };
    const line = x => `${x.local ? 'This PC' : esc(x.ip)} · ${x.remember ? 'remembered' : 'until closed'} · ${seen(x)}`;
    const rows = d.devices.sort((a, b) => b.current - a.current || a.idle - b.idle).map(x => `<div class="dev">
        <div><b>${esc(x.device || 'Device')}</b>${x.current ? ' <span class="tag-now">this device</span>' : ''}<br>
        <span class="small" data-seen="${esc(x.id)}">${line(x)}</span></div>
        ${x.current ? '' : `<button class="btn" data-revoke="${esc(x.id)}">Sign out</button>`}</div>`).join('');
    m.innerHTML = settingsShell(`<h2>Password & sign-in</h2>
      <div class="set-label">Signed-in devices</div>
      <div class="dev-list" id="devList">${rows}</div>
      <div class="row" style="margin-top:10px"><button class="btn" id="sOthers" ${d.devices.length < 2 ? 'disabled' : ''}>Sign out all other devices</button><span style="flex:1"></span><button class="btn" id="sLockNow">Lock now</button></div>
      ${S.local ? `<div class="section">
        <div class="set-label">Remember this device</div>
        <div class="row"><select id="sRemember">${[[0, 'Off (not offered on the sign-in page)'], [1, '1 day'], [2, '2 days'], [7, '7 days'], [14, '14 days'], [30, '30 days'], [60, '60 days'], [90, '90 days']].map(([v, l]) => `<option value="${v}" ${+d.rememberDays === v ? 'selected' : ''}>${l}</option>`).join('')}</select></div>
        <p class="small">When this is on, the sign-in page shows a <b>Remember this device</b> tick box: a device signed in with it stays signed in for that many days. Off: every device signs in again after a while, or when its browser is closed.${''} With encryption on, BooruWare still asks for the password once every time it starts.</p>
      </div>` : ''}
      <div class="section">
        <div class="set-label">Change password</div>
        <div class="row"><input type="password" id="pCur" placeholder="Current password" autocomplete="current-password"></div>
        <div class="row"><input type="password" id="pNew" placeholder="New password (at least 4 characters)" autocomplete="new-password"></div>
        <div class="row"><input type="password" id="pNew2" placeholder="New password again" autocomplete="new-password"><button class="btn primary" id="pChange">Change</button></div>
        <p class="small">Changing the password signs out every other device.</p>
      </div>
      ${S.local ? `<div class="section small">Forgot the password? On the sign-in page, choose <b>Forgot your password?</b> and enter your <b>recovery key</b> (you can see it in <a href="#" id="sToPrivacy">Privacy & encryption</a>). Favorites, folders and downloads are kept.</div>` : ''}`);
    if ($('#sToPrivacy', m)) $('#sToPrivacy', m).onclick = e => { e.preventDefault(); openSettings('privacy'); };
    $$('[data-revoke]', m).forEach(b => b.onclick = async () => { await api.post('/api/auth/revoke', { id: b.dataset.revoke }); openSettings('password'); });
    $('#sOthers', m).onclick = async () => { await api.post('/api/auth/revoke', { others: true }); toast('Other devices signed out'); openSettings('password'); };
    // keep "online now / last active" up to date while this page is open
    const live = setInterval(async () => {
      if (!document.body.contains($('#devList', m))) { clearInterval(live); return; }
      try { const n = await api.get('/api/auth/devices'); n.devices.forEach(x => { const el = $(`[data-seen="${CSS.escape(x.id)}"]`, m); if (el) el.innerHTML = line(x); }); } catch { }
    }, 15000);
    $('#sLockNow', m).onclick = () => lockNow();
    if ($('#sRemember', m)) $('#sRemember', m).onchange = async () => {
      const r = await api.post('/api/auth/remember', { days: +$('#sRemember', m).value });
      toast(r.ok ? (+$('#sRemember', m).value ? 'Remember this device: ' + $('#sRemember', m).selectedOptions[0].textContent : 'Remember this device is off') : 'Could not save');
    };
    $('#pChange', m).onclick = async () => {
      const cur = $('#pCur', m).value, n1 = $('#pNew', m).value, n2 = $('#pNew2', m).value;
      if (n1.length < 4) { toast('Use at least 4 characters'); return; }
      if (n1 !== n2) { toast('The new passwords are not the same'); return; }
      const r = await api.post('/api/auth/change', { current: cur, next: n1 });
      if (r.ok) { toast('Password changed'); openSettings('password'); } else toast(r.error || 'Could not change the password');
    };
  },

  // encryption of the downloads, and the recovery key (PC only)
  async privacy(m) {
    let v = await api.get('/api/vault');
    m.innerHTML = settingsShell(`<h2>Privacy & encryption</h2>
      <p>Encryption locks your downloads with your BooruWare password, so nobody can open them outside BooruWare, not even by copying the folders. Inside BooruWare, everything works as before.</p>
      <label class="check enc-switch"><input type="checkbox" id="vOn" ${v.enabled ? 'checked' : ''}> <b>Enable encryption</b></label>
      <ul class="small enc-list">
        <li>Every <b>new download</b> is encrypted as soon as it's finished, with a scrambled file name.</li>
        <li>The thumbnails, tag lists, your favorites and folders, and the unticked posts are encrypted too. Folder names stay as they are.</li>
        <li>BooruWare asks for your <b>password every time it starts</b> (on the PC or a phone, whichever signs in first).</li>
        <li>Your own files (<i>Settings › Library › Your own files</i>) are never changed.</li>
      </ul>
      <div class="row hidden enc-pw" id="vPwRow"><span id="vPwLabel" class="small"></span><input type="password" id="vPw" placeholder="Your password" autocomplete="current-password"><button class="btn primary" id="vPwGo">OK</button><button class="btn" id="vPwNo">Cancel</button></div>
      <div class="section"><div class="set-label">Downloads you already have</div>
        <div id="vJob" class="enc-job"></div>
        <div class="row"><button class="btn primary" id="vEnc">Encrypt existing downloads</button><button class="btn" id="vDec">Decrypt all downloads…</button><button class="btn hidden" id="vStop">❚❚ Pause</button></div>
        <p class="small">Encrypting replaces each file with an encrypted copy and removes the readable original (it does not go to the Recycle Bin). Decrypting turns everything back into normal files and switches encryption off. Both run in the background and can be paused at any time; pressing the button again goes on where it stopped. Downloading waits until it has finished.</p>
      </div>
      <div class="section"><div class="set-label">Recovery key</div>
        <p class="small">If you forget your password, your recovery key lets you back in: on the sign-in page, choose <b>Forgot your password?</b>. Write it down or save it somewhere safe, away from this PC. <b>Without your password or the recovery key, encrypted downloads can never be opened again</b>, not even by me.</p>
        <div id="vKeyBox"></div>
        <div class="row"><button class="btn" id="vShow">Show my recovery key…</button><button class="btn" id="vNew">Make a new recovery key…</button><button class="btn hidden" id="vReset">Start over with a new recovery key…</button></div>
        <p class="small">Your recovery key stays the same through updates and restarts. It only changes when you press <b>Make a new recovery key</b>.</p>
      </div>`);
    // a few actions ask for the password again first
    let pending = null;
    const askPw = (label, fn) => {
      pending = fn;
      $('#vPwLabel', m).textContent = label;
      $('#vPwRow', m).classList.remove('hidden');
      $('#vPw', m).value = ''; $('#vPw', m).focus();
      $('#vPwRow', m).scrollIntoView({ block: 'nearest' });
    };
    const closePw = () => { pending = null; $('#vPwRow', m).classList.add('hidden'); $('#vOn', m).checked = v.enabled; };
    $('#vPwNo', m).onclick = closePw;
    $('#vPwGo', m).onclick = async () => { const fn = pending, pw = $('#vPw', m).value; if (!fn) return; closePw(); await fn(pw); };
    $('#vPw', m).onkeydown = e => { if (e.key === 'Enter') $('#vPwGo', m).click(); };
    const showKey = (key, fresh) => {
      $('#vKeyBox', m).innerHTML = `<div class="rec-key">${esc(key)}</div>
        <div class="row"><button class="btn" id="vCopy">Copy</button><button class="btn" id="vSave">Save as a text file</button><button class="btn" id="vHide">Hide</button></div>
        ${fresh ? '<p class="small gc-warn">This is your new recovery key. The old one doesn\'t work any more.</p>' : ''}`;
      $('#vCopy', m).onclick = () => navigator.clipboard.writeText(key).then(() => toast('Recovery key copied'));
      $('#vSave', m).onclick = () => {
        const a = document.createElement('a');
        a.href = URL.createObjectURL(new Blob(['BooruWare recovery key\r\n\r\n' + key + '\r\n\r\nUse it on the sign-in page (Forgot your password?) to set a new password.\r\nKeep it somewhere safe: anyone who has it can open your BooruWare.\r\n'], { type: 'text/plain' }));
        a.download = 'BooruWare recovery key.txt'; document.body.appendChild(a); a.click(); a.remove();
      };
      $('#vHide', m).onclick = () => { $('#vKeyBox', m).innerHTML = ''; };
      api.post('/api/vault/seen', {}).catch(() => { });
    };
    const drawJob = () => {
      const j = v.job, box = $('#vJob', m); if (!box) return false;
      $('#vEnc', m).disabled = j.running || !v.enabled;
      $('#vDec', m).disabled = j.running;
      $('#vStop', m).classList.toggle('hidden', !j.running);
      $('#vOn', m).disabled = j.running;
      if (j.running) {
        const pct = j.total ? Math.round(j.done / j.total * 100) : 0;
        box.innerHTML = `<div class="enc-bar"><i style="width:${pct}%"></i></div><div class="small">${esc(j.msg || '')} · ${pct} %</div>`;
      } else box.innerHTML = j.msg ? `<div class="small">${esc(j.msg)}</div>` : (v.enabled ? '<div class="small">New downloads are encrypted. Press <b>Encrypt existing downloads</b> to also encrypt the ones you already have.</div>' : '');
      return j.running;
    };
    const poll = async () => {
      if (!document.body.contains($('#vJob', m))) return;
      try { v = await api.get('/api/vault'); } catch { }
      if (drawJob()) setTimeout(poll, 1000);
      else { $('#vOn', m).checked = v.enabled; drawJob(); }
    };
    drawJob(); if (v.job.running) setTimeout(poll, 1000);
    const run = async (url, body, okMsg) => {
      const r = await api.post(url, body || {});
      if (!r.ok) { toast(r.error || 'That didn\'t work'); closePw(); if (r.canReset) $('#vReset', m).classList.remove('hidden'); return false; }
      if (okMsg) toast(okMsg);
      v = await api.get('/api/vault'); $('#vOn', m).checked = v.enabled; drawJob();
      if (v.job.running) setTimeout(poll, 1000);
      return true;
    };
    $('#vOn', m).onchange = () => {
      if ($('#vOn', m).checked) askPw('Turn encryption on:', pw => run('/api/vault/enable', { password: pw }, 'Encryption is on: new downloads are encrypted'));
      else askPw('Decrypt all downloads and turn encryption off:', pw => run('/api/vault/decrypt', { password: pw }, 'Decrypting your downloads…'));
    };
    $('#vEnc', m).onclick = () => run('/api/vault/encrypt', {}, 'Encrypting your downloads…');
    $('#vStop', m).onclick = async () => { await api.post('/api/vault/stop', {}); toast('Pausing after the current file…'); };
    $('#vReset', m).onclick = () => askPw('Start over (nothing is encrypted, so nothing is lost; the old recovery key stops working):', async pw => { const r = await api.post('/api/vault/reset', { password: pw }); if (r.ok && r.key) { $('#vReset', m).classList.add('hidden'); showKey(r.key, true); } else toast(r.error || 'That didn\'t work'); });
    $('#vDec', m).onclick = () => askPw('Decrypt all downloads and turn encryption off:', pw => run('/api/vault/decrypt', { password: pw }, 'Decrypting your downloads…'));
    $('#vShow', m).onclick = () => askPw('Show the recovery key:', async pw => { const r = await api.post('/api/vault/recovery', { password: pw }); if (r.ok && r.key) showKey(r.key, false); else { toast(r.error || 'That didn\'t work'); if (r.canReset) $('#vReset', m).classList.remove('hidden'); } });
    $('#vNew', m).onclick = () => askPw('Make a new recovery key (the old one stops working):', async pw => { const r = await api.post('/api/vault/newrecovery', { password: pw }); if (r.ok && r.key) showKey(r.key, true); else { toast(r.error || 'That didn\'t work'); if (r.canReset) $('#vReset', m).classList.remove('hidden'); } });
  },

  async addons(m) {
    const d = await api.get('/api/addons');
    const rows = d.addons.map(a => `<div class="addon">
        <div class="addon-txt"><b>${esc(a.name)}</b> <span class="small">${esc(a.version ? 'v' + a.version : '')}${a.author ? ' · by ' + esc(a.author) : ''}</span>
          <p class="small">${esc(a.description || '')}</p></div>
        ${d.local ? `<span class="switch ${a.enabled ? 'on' : ''}" data-addon="${esc(a.id)}" role="switch" tabindex="0"><i></i></span>` : `<span class="small">${a.enabled ? 'On' : 'Off'}</span>`}
      </div>`).join('');
    m.innerHTML = settingsShell(`<h2>Addons</h2>
      <p>Addons add extra features. When an addon is off, it isn't loaded at all, so BooruWare stays exactly as it is.</p>
      <div class="addon-list">${rows || '<p class="small">No addons found in the program\'s <b>addons</b> folder.</p>'}</div>
      <p class="small" style="margin-top:14px">Addons can see your whole library and run inside BooruWare. Only use addons you made yourself or trust.${d.local ? '' : ' Addons can only be switched on or off on the PC.'}</p>`);
    $$('[data-addon]', m).forEach(sw => sw.onclick = async () => {
      const on = !sw.classList.contains('on');
      const veto = !on && ADDON_VETO[sw.dataset.addon];
      if (veto) { let why = ''; try { why = await veto(); } catch { } if (why) { toast(why); return; } }
      sw.classList.toggle('on', on);
      await api.post('/api/addons', { id: sw.dataset.addon, enabled: on });
      toast(on ? 'Addon on. Reloading…' : 'Addon off. Reloading…');
      flushData();
      setTimeout(() => location.reload(), 700);
    });
  },

  async help(m) {
    const secs = [['start', 'Quickstart'], ['search', 'Searching'], ['trouble', 'Troubleshooting']];
    m.innerHTML = settingsShell(`<h2>Help</h2>
      <div class="seg help-seg" id="helpSeg">${secs.map(([k, l]) => `<button data-h="${k}" class="${k === helpSec ? 'on' : ''}">${l}</button>`).join('')}</div>
      <div class="help-body" id="helpBody"></div>`);
    const draw = () => {
      $$('#helpSeg button', m).forEach(b => b.classList.toggle('on', b.dataset.h === helpSec));
      $('#helpBody', m).innerHTML = helpSec === 'search' ? SEARCH_HELP : helpSec === 'trouble' ? TROUBLE() : QUICKSTART();
    };
    $$('#helpSeg button', m).forEach(b => b.onclick = () => { helpSec = b.dataset.h; draw(); });
    draw();
  },

  async about(m) {
    let age = {}; try { age = await api.get('/api/age'); } catch { }
    m.innerHTML = settingsShell(`<h2>About</h2>
      <div class="about-head"><img src="icon.svg" alt=""><div><b>BooruWare</b> v${esc(UPD.version || BB.version)}<br><span class="small">Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.</span></div></div>
      <p class="small">Downloads posts from booru sites with all their tags, and lets you browse, search and organize them on your PC and your phone. Your favorites, folders, settings and site accounts are kept in the program's <b>data</b> folder (API keys encrypted); thumbnails in <b>data\\thumbs</b>. The downloader is based on BooruFetcher v${esc(FETCHER_VERSION())}.</p>
      ${S.local ? '<p class="small">BooruWare keeps running in the system tray (by the clock) when you close this window. Right-click the tray icon to open it again or to exit.</p>' : ''}
      ${S.local ? `<div class="set-label">Updates</div>
      <div class="row"><span id="aUpd" class="small" style="flex:1"></span><button class="btn" id="aCheck">Check for updates</button><button class="btn" id="aGh">GitHub page</button></div>` : ''}
      <div class="set-label">Support</div>
      <p class="small">BooruWare is completely free. If you enjoy it and want to see more programs and future updates, any support is very welcome and truly appreciated.</p>
      <div class="row"><button class="support-btn big" id="aSup">&#9829;&nbsp; Support me on Throne</button></div>
      <div class="set-label">18+ notice</div>
      <div class="row"><span class="small" style="flex:1">${age.on ? 'Confirmed ' + esc(age.on) : ''}</span><button class="btn" id="aAge">18+ notice and disclaimer</button></div>`);
    $('#aSup', m).onclick = openSupport;
    $('#aAge', m).onclick = showAgeNotice;
    if (S.local) {
      const draw = () => {
        const t = { checking: 'Checking for updates…', latest: 'You have the newest version.', error: 'Could not reach GitHub: ' + (UPD.error || ''), update: 'Version ' + UPD.latest + ' is available: use the Update button at the bottom of the sidebar.',
          failed: 'The last update attempt failed: ' + (UPD.error || ''), installing: 'Updating…', restarting: 'Restarting…' }[UPD.state] || '';
        const el = $('#aUpd', m); if (el) el.textContent = t;
      };
      draw();
      $('#aCheck', m).onclick = async () => { UPD.state = 'checking'; draw(); drawUpdateButton(); await checkUpdates(true); const w = () => { draw(); if (UPD.state === 'checking') setTimeout(w, 800); }; w(); };
      $('#aGh', m).onclick = () => openUrl(UPD.page || 'https://github.com/badraccoon404/BooruWare');
    }
  },
};

// the warning shown before phone access is switched on
function turnOnSharing() {
  return new Promise(resolve => {
    const m = modal(`<h2>Allow phones and other devices?</h2>
      <ul class="warn-list">
        <li><b>Only use this on your own private home network.</b> Don't switch it on at school, work, a dorm, a café, a hotel or any other shared Wi-Fi.</li>
        <li>Connections from other devices are encrypted (HTTPS) with BooruWare's own certificate. Phones don't know that certificate yet, so they show a security warning the first time.</li>
        <li>Not everything can be hidden: other devices on the network can still see that your phone is talking to this PC, and anyone who knows your password and is on your network can open your library. Use a password others can't guess.</li>
        <li>Windows will ask for permission to let devices on <b>private</b> networks reach BooruWare. Press <b>Yes</b>.</li>
        <li>Deleting files stays possible only on this PC.</li>
      </ul>
      <label class="check"><input type="checkbox" id="wOk"> I understand</label>
      <div class="actions"><button class="btn" id="wNo">Cancel</button><button class="btn primary" id="wYes" disabled>Turn on</button></div>`);
    modalCancel = () => { resolve(false); openSettings('share'); };
    $('#wOk', m).onchange = () => { $('#wYes', m).disabled = !$('#wOk', m).checked; };
    $('#wNo', m).onclick = () => closeModal();
    $('#wYes', m).onclick = async () => {
      modalCancel = null;
      m.innerHTML = `<h2>Turning on…</h2><p>Making the security certificate and asking Windows for permission.<br><b>If Windows asks “Do you want to allow this app to make changes”, press Yes.</b></p><div class="spinner"></div>`;
      let r;
      try { r = await api.post('/api/share', { on: true }); } catch (e) { r = { ok: false, error: 'BooruWare did not answer.' }; }
      if (r.ok) { toast('Phone access is on'); openSettings('share'); resolve(true); return; }
      m.innerHTML = `<h2>Phone access could not be turned on</h2><p>${esc(r.error || 'Unknown problem.')}</p><div class="actions"><button class="btn primary" id="wBack">OK</button></div>`;
      $('#wBack', m).onclick = () => openSettings('share');
      resolve(false);
    };
  });
}

// ------------------------------------------------------------------ deleting files
// Safety: Cancel has focus, Enter/Space always cancel, and the Delete button only reacts
// to a real mouse click, and only after a short moment.
function confirmDelete(keys) {
  const its = keys.map(k => S.byKey.get(k)).filter(Boolean);
  const copies = its.reduce((a, it) => a + it.paths.length, 0);
  const inFolders = its.filter(it => folderCountOf(it.k) > 0).length;
  const favs = its.filter(it => S.data.favorites[it.k]).length;
  return new Promise(resolve => {
    const m = modal(`<h2>Delete ${fmt(its.length)} ${its.length === 1 ? 'file' : 'files'}?</h2>
      <div class="del-strip">${its.slice(0, 8).map(it => `<img src="${thumbUrl(it)}" alt="">`).join('')}${its.length > 8 ? `<span>+${fmt(its.length - 8)}</span>` : ''}</div>
      <p>${copies > its.length ? `${fmt(copies)} files will be moved to the Windows Recycle Bin (this includes copies in other download folders).` : 'The files will be moved to the Windows Recycle Bin.'}
      ${favs || inFolders ? `<br>They will also be removed from ${[favs ? 'favorites' : '', inFolders ? 'your folders' : ''].filter(Boolean).join(' and ')}.` : ''}</p>
      <p class="small">Click the red button with the mouse to confirm. Enter, Space or Esc cancels.</p>
      <div class="actions"><button class="btn primary" id="dNo">Cancel</button><button class="btn danger" id="dOk" disabled>Delete ${fmt(its.length)}</button></div>`);
    let settled = false;
    const finish = v => { if (settled) return; settled = true; modalCancel = null; closeModal(); resolve(v); };
    modalCancel = () => { settled = true; resolve(false); };
    const ok = $('#dOk', m), no = $('#dNo', m);
    no.onclick = () => finish(false);
    ok.onclick = e => { if (e.detail >= 1 && e.isTrusted) finish(true); };   // detail = 0 means keyboard, not mouse
    m.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); e.stopPropagation(); finish(false); } }, true);
    setTimeout(() => { ok.disabled = false; }, 900);
    no.focus();
  });
}
// ------------------------------------------------------------------ support, 18+ notice, updates
const SUPPORT_URL = 'https://throne.com/badraccoon404';
function openUrl(url) {
  if (S.local) api.post('/api/openurl', { url }).catch(() => window.open(url, '_blank', 'noopener'));
  else if (!window.open(url, '_blank', 'noopener')) return false;
  return true;
}
function openSupport() { openUrl(SUPPORT_URL); }
const SUPPORT_TEXT = `Thank you for using BooruWare! It's a great honor to be of service to your booru browsing.
  <br><br>I make these programs in my free time, and they take quite some effort, even with AI assistance. BooruWare is completely free - so if you enjoy it and want to see more programs and future updates, any support is very welcome and truly appreciated.
  <br><br>You can support me any time with the Support button in the top right corner of BooruWare.<br><br>Happy browsing!<br>- Badraccoon404`;

// the adults-only notice: must be accepted once before anything is shown
function ageGate(viewOnly, confirmedOn) {
  return new Promise(resolve => {
    const g = document.createElement('div');
    g.id = 'ageGate';
    g.innerHTML = `<div class="age-box" role="dialog" aria-modal="true">
      <div class="age-head"><img src="icon.svg" alt=""><h2>Adults only (18+)${viewOnly && confirmedOn ? `<span class="small"> - confirmed ${esc(confirmedOn)}</span>` : ''}</h2></div>
      <div class="age-text">
        <p>BooruWare shows pictures and videos from your own folders, including files downloaded from websites that host sexually explicit material. It is meant for adults only.</p>
        <p><b>By clicking “I confirm” you confirm that:</b></p>
        <ul>
          <li>you are at least 18 years old and a legal adult where you live;</li>
          <li>viewing adult content is legal where you live;</li>
          <li>you will follow the laws of your country and the rules (terms of service) of the websites your files come from;</li>
          <li>you have read and accept the disclaimer below.</li>
        </ul>
        <h3>Disclaimer</h3>
        <p>BooruWare is a free tool that shows files that are already on your computer. Badraccoon404, the maker of BooruWare, does not host, own, upload, control or review any of that content, and is not responsible for what you keep, view or share. You alone are responsible for how you use BooruWare and for the content you view with it.</p>
        <p>BooruWare is provided “as is”, without any warranty of any kind. To the extent the law allows, Badraccoon404 is not liable for any damage, loss or legal consequence that results from using it.</p>
        <p>Phone access is only meant for your own private home network. Anyone you give your password to can see your library.</p>
        <p class="small">${viewOnly ? '' : 'If you do not agree, click Exit.'}</p>
      </div>
      <div class="actions">${viewOnly ? '<button class="btn primary" id="ageClose">Close</button>'
        : '<button class="btn" id="ageExit">Exit</button><button class="btn primary" id="ageOk">I confirm - I am 18+</button>'}</div></div>`;
    document.body.appendChild(g);
    const close = v => { g.remove(); document.removeEventListener('keydown', keys, true); resolve(v); };
    // Enter or Esc never confirm: only a click on the button does
    const keys = e => { if (e.key === 'Escape' && viewOnly) close(true); else if (e.key === 'Enter' || e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); } };
    document.addEventListener('keydown', keys, true);
    if (viewOnly) { $('#ageClose', g).onclick = () => close(true); return; }
    $('#ageOk', g).onclick = async () => { try { await api.post('/api/age', { confirm: true }); } catch { } close(true); };
    $('#ageExit', g).onclick = async () => {
      if (S.local) { try { await api.post('/api/quit'); } catch { } }
      else { try { await api.post('/api/auth/logout'); } catch { } }
      g.innerHTML = '<div class="age-box"><h2>BooruWare is closed</h2><p>You can close this window.</p></div>';
      setTimeout(() => { try { window.close(); } catch { } }, 400);
    };
    $('#ageExit', g).focus();
  });
}
async function showAgeNotice() {
  let a = {}; try { a = await api.get('/api/age'); } catch { }
  ageGate(true, a.on);
}

// updates: a button at the bottom of the sidebar (on the PC)
const UPD = { state: '', latest: '', page: '', error: '', version: '' };
async function checkUpdates(force) {
  try { Object.assign(UPD, force ? await api.post('/api/update', {}) : await api.get('/api/update')); } catch { UPD.state = 'error'; UPD.error = 'BooruWare did not answer'; }
  drawUpdateButton();
  if (UPD.state === 'checking') setTimeout(() => checkUpdates(false), 1500);
}
function drawUpdateButton() {
  const b = $('#updateBtn'); if (!b || !S.local) return;
  b.classList.remove('hidden');
  const st = UPD.state;
  b.className = 'update-btn' + (st === 'update' || st === 'failed' ? ' new' : '');
  const ico = st === 'latest' ? '✓' : st === 'update' || st === 'failed' ? '⭳' : st === 'installing' || st === 'restarting' ? '⟳' : '↻';
  const txt = { checking: 'Checking for updates…', latest: 'Up to date', error: 'Update check failed', update: `Update to v${UPD.latest}`,
    failed: `Update to v${UPD.latest}`, installing: 'Updating…', restarting: 'Restarting…' }[st] || 'Check for updates';
  b.innerHTML = `<span class="u-ico">${ico}</span>${esc(txt)}<span class="u-ver">v${esc(UPD.version || '')}</span>`;
  b.title = st === 'error' ? `Couldn't reach the update page on GitHub (${UPD.error}). Click to try again.` : st === 'latest' ? 'You have the newest version. Click to check again.' : '';
  b.onclick = st === 'update' || st === 'failed' ? installUpdate : st === 'installing' || st === 'restarting' || st === 'checking' ? null : () => { UPD.state = 'checking'; drawUpdateButton(); checkUpdates(true); };
}
async function installUpdate() {
  const asked = confirmModal('Update BooruWare?', `Update BooruWare from v${esc(UPD.version)} to <b>v${esc(UPD.latest)}</b>?<br><br>BooruWare will download the new version from GitHub, replace its program files and restart. Your favorites, folders, settings, password and addon files (the <b>data</b> folder) are kept.<br><br><a href="#" id="updNotes">What's new (GitHub)</a>`, 'Update now');
  const notes = $('#updNotes'); if (notes) notes.onclick = e => { e.preventDefault(); openUrl(UPD.page); };
  if (!(await asked)) return;
  flushData();
  try { Object.assign(UPD, await api.post('/api/update', { action: 'install' })); } catch { }
  drawUpdateButton();
  const wait = async () => {
    let u = null; try { u = await api.get('/api/update'); } catch { }
    if (u) { Object.assign(UPD, u); drawUpdateButton(); }
    if (u && u.state === 'failed') { modal(`<h2>The update could not be installed</h2><p>${esc(u.error)}</p><p>Nothing was changed. You can also download the new version yourself from GitHub.</p><div class="actions"><button class="btn" id="uGh">Open GitHub</button><button class="btn primary" id="uOk">OK</button></div>`); $('#uOk').onclick = closeModal; $('#uGh').onclick = () => { closeModal(); openUrl(u.page); }; return; }
    if (!u || u.state === 'restarting') { waitForRestart(); return; }
    setTimeout(wait, 1000);
  };
  setTimeout(wait, 800);
}
function waitForRestart() {
  modal('<h2>Restarting BooruWare…</h2><p>The update is installed. This window reloads by itself in a few seconds.</p><div class="spinner"></div>');
  modalCancel = null;
  let tries = 0, wasDown = false;
  const ping = async () => {
    tries++;
    try {
      const r = await fetch('/api/hello', { cache: 'no-store' });
      if (r.ok && wasDown) { location.reload(); return; }
    } catch { wasDown = true; }
    if (tries > 120) { $('#modal').innerHTML = '<h2>BooruWare did not come back</h2><p>Start it again with BooruWare.vbs. If it doesn\'t start, run “BooruWare (debug).bat” and see data\\log.txt.</p>'; return; }
    setTimeout(ping, 1000);
  };
  setTimeout(ping, 1000);
}

function openPost(it) {
  if (S.local) api.post('/api/openurl', { url: it.post });
  else window.open(it.post, '_blank', 'noopener,noreferrer');
}
async function deleteKeys(keys) {
  if (!keys.length || !S.local) return;
  if (!(await confirmDelete(keys))) return;
  const its = keys.map(k => S.byKey.get(k)).filter(Boolean);
  const files = [];
  its.forEach(it => it.paths.forEach(p => files.push(p)));
  toast('Deleting…');
  let res;
  try { res = await api.post('/api/delete', { files, keys: its.map(it => it.k) }); }
  catch { toast('Delete failed'); return; }
  // tidy favorites and folders
  const gone = new Set(its.map(it => it.k));
  gone.forEach(k => delete S.data.favorites[k]);
  S.data.folders.forEach(f => { f.items = f.items.filter(k => !gone.has(k)); });
  folderCountCache = null; saveData();
  clearSelection(true);
  closeViewer();
  try { await loadLibrary(); } catch { }
  refresh(false);
  toast(res.failed ? `Deleted ${res.deleted}, ${res.failed} could not be deleted (see data\\log.txt)` : `Moved ${res.deleted} ${res.deleted === 1 ? 'file' : 'files'} to the Recycle Bin`);
}

// Help: the "?" button (and Settings › Help)
function openHelp(sec) { if (sec) helpSec = sec; openSettings('help'); }
let helpSec = 'start';
const SEARCH_HELP = `<table class="help">
      <tr><td>red_hair smile</td><td>posts with both tags</td></tr>
      <tr><td>-smile</td><td>leave out posts with this tag</td></tr>
      <tr><td>~cat_ears ~fox_ears</td><td>posts with at least one of these</td></tr>
      <tr><td>*_eyes</td><td>wildcard: any tag ending in “_eyes”</td></tr>
      <tr><td>artist:name</td><td>a tag of that type. Also circle:, character:, copyright:, species:, meta:. artist:* = has any artist tag</td></tr>
      <tr><td>rating:e</td><td>e = explicit, q = questionable, s = safe, g = general. Several: rating:q,e</td></tr>
      <tr><td>type:video</td><td>video, gif, image, or animated (gif + video)</td></tr>
      <tr><td>site:danbooru</td><td>only posts from that site (several: site:rule34,e621). -site:e621 leaves a site out. site:local = your own files. A site: filter typed here overrides the Sites list.</td></tr>
      <tr><td>fav:yes</td><td>only favorites (fav:no for the rest)</td></tr>
      <tr><td>infolder:no</td><td>posts not sorted into any folder yet</td></tr>
      <tr><td>order:random</td><td>also: added, added_asc, id, id_asc</td></tr>
    </table>
    <p style="margin-top:14px">The <b>G S Q E</b> buttons at the top show or hide ratings everywhere. Ctrl+click or right-click one to show only that rating; right-click it again to show all. A rating: filter typed in the search box overrides the buttons.</p>
    <p>Keys: <kbd>/</kbd> search · <kbd>←</kbd><kbd>→</kbd> next/previous in viewer · <kbd>F</kbd> favorite · <kbd>Esc</kbd> close · <kbd>Ctrl</kbd>+click or <kbd>Shift</kbd>+click to select · <kbd>Ctrl</kbd>+<kbd>A</kbd> select all</p>`;
const trouble = (q, a) => `<details class="trouble"><summary>${q}</summary><div>${a}</div></details>`;
const QUICKSTART = () => `
  <p>BooruWare has two parts. Switch between them at the top of the sidebar: <b>Browser</b> (look at, search and organize what you have) and <b>Fetcher</b> (download new posts${S.local ? '' : ', PC only'}).</p>
  <h3>1 · Set up the Fetcher (once)</h3>
  <ol>
    <li>Switch to <b>Fetcher</b> and open <b>Site accounts</b>. Gelbooru and Rule34 need an API key; the page explains where to find it for every site. Paste it in, press <b>Save</b>, then <b>Test</b>. Dots in the box mean a key is saved (it's stored encrypted).</li>
    <li>Under <b>Save into</b>, check the <b>Main downloads folder</b>, or pick another one. Collection folders (one per artist, character or theme) go inside it; <b>＋ New</b> makes one.</li>
    <li>Already have downloads from BooruFetcher? Add that downloads folder in <b>Settings › Library</b> under <i>Download folders</i>. Nothing is copied or moved.</li>
  </ol>
  <h3>2 · Download</h3>
  <ol>
    <li>On the <b>Download</b> page pick a site, type a tag and press <kbd>Enter</kbd>. Suggestions appear as you type, coloured by tag type.</li>
    <li>The big number tells you exactly how many files will be downloaded.</li>
    <li>Not sure? Press <b>Preview</b> to see the posts first. Click a post to untick it (grey with a red ✕): it won't be downloaded, and it stays unticked next time you use the same search.</li>
    <li>Press <b>Download</b>. New files show up in the Browser when it's done.</li>
    <li>Your own favorites: <b>My favorites</b> (add your username in Site accounts). For Rule34 and Gelbooru use <b>Saved pages / links</b> with the browser helper.</li>
  </ol>
  <h3>3 · Browse and search</h3>
  <ol>
    <li>Switch back to <b>Browser</b>. Type tags in the search box at the top. <code>-tag</code> leaves a tag out. All search tricks: the <b>Searching</b> tab here.</li>
    <li>The <b>G S Q E</b> buttons show or hide ratings. The <b>Sites</b> list in the sidebar shows or hides sites.</li>
    <li>Click a picture to open it. <kbd>←</kbd> <kbd>→</kbd> go to the previous/next one, <kbd>F</kbd> makes it a favorite, <kbd>Esc</kbd> closes it.</li>
    <li>Zoom: click the picture (or use the mouse wheel) and drag to move around; click again to zoom out. On a phone or tablet: pinch, drag with one finger, double-tap to zoom in and tap once to zoom out.</li>
  </ol>
  <h3>4 · Organize and share</h3>
  <ol>
    <li>Press <b>♥</b> on a picture to add it to <b>Favorites</b>.</li>
    <li>Make your own <b>Folders</b> with the <b>＋</b> in the sidebar. Drag pictures onto a folder, or select them and use <b>Add to folder</b>. A picture can be in many folders.</li>
    <li>Select several: <kbd>Ctrl</kbd>+click, <kbd>Shift</kbd>+click, or press and hold on a phone.</li>
    <li>Share a folder: right-click it › <b>Share folder…</b>. Send the small <b>.bwlist</b> file to a friend; they load it in <b>Fetcher › Shared folder</b> and get the same posts in a folder with the same name.</li>
    <li>Delete (PC only): select, then the small bin at the far right of the selection bar. Files go to the Recycle Bin, and you must click the confirm button with the mouse.</li>
  </ol>
  <h3>5 · Make it yours</h3>
  <ol>
    <li>The theme button in the top bar: Dark, Light, Rule34, e621, Gelbooru and more. <b>Settings › Display</b>: pages or endless scroll, posts per page, thumbnail cropping.</li>
    <li><b>Settings › Phone & devices</b>: browse BooruWare on your phone over your home Wi-Fi. Phones can only browse; downloading and deleting stay on the PC.</li>
    <li><b>Settings › Addons</b>: switch on extra features such as Goon Controller.</li>
  </ol>
  <h3>Good to know</h3>
  <ul>
    <li>Closing the window keeps BooruWare running in the tray (by the clock). Right-click the tray icon › <b>Exit</b> to close it completely.</li>
    <li>Your favorites, folders and settings live in the <b>data</b> folder. Copy it somewhere to make a backup.</li>
    <li>BooruWare checks for updates by itself: the button at the bottom of the sidebar says <b>Up to date</b> or <b>Update to v…</b>. Updating keeps your data folder.</li>
  </ul>
  <h3>Thank you!</h3>
  <p>${SUPPORT_TEXT}</p>
  <button class="support-btn big" onclick="openSupport()">&#9829;&nbsp; Support me on Throne</button>`;
const TROUBLE = () => `
  <div class="help-group">Starting</div>
  ${trouble('Nothing opens when I start BooruWare', `<ul>
    <li>Look for the BooruWare icon in the tray: it may be hidden behind the <b>^</b> arrow by the clock. Click it to open the window.</li>
    <li>Start <b>BooruWare (debug).bat</b> instead. Its window shows what went wrong; the same text is in <code>data\\log.txt</code>.</li>
    <li>Your antivirus may have blocked the start. Allow <b>BooruWare.vbs</b> / PowerShell for the BooruWare folder.</li>
    <li>“Could not start: no port could be opened”: something on the PC blocks network ports (some VPNs, WSL, Docker or Hyper-V reserve ports). BooruWare already tries many ports by itself. Restart the PC and try again; if it keeps happening, send the last lines of <code>data\\log.txt</code>.</li></ul>`)}
  ${trouble('After updating, I still see the old version', `<p>The old version was still running in the tray. Starting the new version now closes the old one by itself. If that doesn't work: right-click the BooruWare icon in the tray › <b>Exit BooruWare</b>, then start it again.</p>`)}
  ${trouble('The first start (or the first start after an update) is slow', `<p>BooruWare prepares its engine once after every update, and makes thumbnails the first time it sees a picture. Both are saved, so later starts are fast.</p>`)}
  ${trouble('It opens in an Edge window or a browser tab instead of its own window', `<p>BooruWare's own window uses Microsoft Edge WebView2, which is part of Windows 10 and 11. The first start fetches the small window parts from Microsoft; if that failed (offline, firewall) it uses an Edge window instead and tries again next start. If it keeps happening, install the <b>Microsoft Edge WebView2 Runtime</b> from microsoft.com and restart BooruWare. Everything works the same either way.</p>`)}
  ${trouble('I forgot my password', `<p>On the sign-in page, choose <b>Forgot your password?</b>, type your <b>recovery key</b> and choose a new password. Favorites, folders and downloads are kept.</p><p>BooruWare showed the recovery key after your first sign-in; you can also see it in <b>Settings › Privacy & encryption</b> while signed in. Without encryption, you can also exit BooruWare, delete <code>data\\auth.json</code> and start it again to make a new password. With encryption on, only the password or the recovery key can open your downloads.</p>`)}

  ${trouble('“Update check failed” at the bottom of the sidebar', `<ul>
    <li>BooruWare looks for updates on GitHub (github.com/badraccoon404/BooruWare). Check that the PC is online, then click the button to try again.</li>
    <li>A firewall or antivirus may block PowerShell from going online. Allow it, or download the newest version from the GitHub page yourself (Settings › About › GitHub page) and copy it over the BooruWare folder, keeping the <b>data</b> folder.</li>
    <li>If an update fails halfway, nothing is lost: your data folder is never touched. Download the newest version from GitHub and copy it over.</li></ul>`)}

  ${typeof FETCH_TROUBLE === 'function' ? FETCH_TROUBLE() : ''}
  <div class="help-group">Library</div>
  ${trouble('New downloads don\'t show up', `<ul>
    <li>Press <b>New downloads found · Refresh</b> at the bottom of the sidebar when it appears, or <b>Rescan library</b> in Settings › Library.</li>
    <li>Make sure the folder in Settings › Library is the <b>main</b> downloads folder.</li>
    <li>Files the downloader didn't list in its index are still found if they are named like <code>gelbooru_12345.jpg</code>, or have a .txt tag file. Other files: add their folder under <i>Your own files</i>.</li></ul>`)}
  ${trouble('“Browse…” doesn\'t seem to open anything', `<ul>
    <li>The folder window may have opened behind BooruWare: look for it on the taskbar.</li>
    <li>Or type/paste the folder path in the box next to Browse (in Explorer: click the address bar of the folder and copy it), then press <b>Add</b> and <b>Save folders</b>.</li></ul>`)}
  ${trouble('My library is empty after moving or renaming the downloads folder', `<p>Settings › Library shows <b>⚠ folder not found</b> next to it. Remove it (✕), add the new location, and press <b>Save folders</b>. Favorites and folders come back as long as the files themselves weren't changed.</p>`)}
  ${trouble('A post shows fewer copies than I downloaded', `<p>The same picture downloaded into several collection folders (or from several sites) is shown <b>once</b>, with a badge for every site it came from. Nothing is missing on disk.</p>`)}
  ${trouble('Some thumbnails stay empty or show “VIDEO”', `<ul>
    <li>Windows can't read that file type by itself (common with some videos and WebM files). Put <b>ffmpeg.exe</b> in the BooruWare folder (download it from ffmpeg.org) and restart BooruWare; it is then used for those thumbnails.</li>
    <li>Thumbnails of very large files can take a moment the first time.</li></ul>`)}
  ${trouble('A video doesn\'t play', `<ul>
    <li>Browsers can play MP4 (H.264), WebM and most MOV files. <b>MKV, AVI and WMV</b> usually don't play: use “Show file in Explorer” to open them in your video player.</li>
    <li>H.265/HEVC videos need the <b>HEVC Video Extensions</b> from the Microsoft Store to play in Edge.</li></ul>`)}
  ${trouble('BooruWare feels slow or uses a lot of memory', `<ul>
    <li>Use <b>Pages</b> instead of endless scroll (Settings › Display) and fewer posts per page.</li>
    <li>Make the thumbnails a bit smaller with the size slider.</li>
    <li>Close the window when you don't need it; the tray keeps running with very little memory.</li></ul>`)}

  <div class="help-group">Phone & other devices</div>
  ${trouble('My phone can\'t connect (the page times out)', `<ol>
    <li>Phone and PC must be on the <b>same</b> Wi-Fi/home network. Guest networks usually block this.</li>
    <li>Turn the VPN off on the PC (or switch on its “Allow LAN” / “Local network sharing” option). Same for a VPN on the phone.</li>
    <li>In Windows: <i>Settings › Network & internet › your network</i> › set it to <b>Private</b>.</li>
    <li>When phone access was switched on, Windows asked for permission: if you pressed No, switch phone access off and on again and press <b>Yes</b>.</li>
    <li>If the PC has several addresses, choose another one in <b>Settings › Phone & devices</b> and scan the new QR code.</li>
    <li>Some routers have “AP isolation” / “client isolation” switched on, which stops devices from seeing each other. It can be turned off in the router's settings.</li></ol>`)}
  ${trouble('It worked before, but now the phone can\'t connect', `<p>The PC probably got a new address from the router. Open <b>Settings › Phone & devices</b> on the PC and scan the QR code again. To stop this, give the PC a fixed address (“DHCP reservation”) in your router.</p>`)}
  ${trouble('The phone says “Your connection is not private”', `<p>Expected the first time: BooruWare uses its own certificate. You can:</p><ul>
    <li>tap <b>Advanced › Continue</b> (or <i>Proceed</i>) each time, or</li>
    <li>install the certificate once (steps in Settings › Phone & devices; it's done in the phone's own Settings app), or</li>
    <li>untick <b>Encrypt the connection (HTTPS)</b> in Settings › Phone & devices on the PC, then scan the new QR code. Phones then use plain http:// with no warnings at all, but your password and pictures travel <b>unencrypted</b> over your Wi-Fi. Only do this on your own private home network.</li></ul>`)}
  ${trouble('I turned encryption off/on and now the phone can\'t connect', `<p>The address changes between <b>https://</b> (encrypted) and <b>http://</b> (not encrypted). Scan the QR code in Settings › Phone & devices again, or fix the start of the address on the phone. You'll need to sign in again on the phone.</p>`)}
  ${trouble('I can\'t delete or change settings on my phone', `<p>On purpose: deleting files, choosing folders, phone access and addons can only be changed on the PC.</p>`)}
  ${ADDON_HELP.map(h => `<div class="help-group">${esc(h.title)}</div>${h.html}`).join('')}
  <div class="help-group">Still stuck?</div>
  <p class="small">Problems are written to <code>data\\log.txt</code> in the BooruWare folder. The last lines there usually tell what went wrong; send them along when you ask for help.</p>`;
// ------------------------------------------------------------------ viewer
function openViewer(n) {
  if (n < 0 || n >= S.results.length) return;
  S.viewer = n;
  $('#viewer').classList.remove('hidden');
  showViewerItem();
}
function closeViewer() {
  if (S.viewer < 0) return;
  const n = S.viewer;
  S.viewer = -1;
  $('#vMedia').innerHTML = '';
  $('#viewer').classList.add('hidden');
  if (paged()) {
    const pg = Math.floor(n / perPage()) + 1;
    if (pg !== S.page) {
      S.page = pg;
      const h = new URLSearchParams(location.hash.slice(1)); h.set('p', pg);
      history.replaceState(null, '', '#' + h.toString());
      $('#grid').innerHTML = ''; renderPage();
    }
  }
  while (S.rendered <= n && S.rendered < S.results.length) renderMore();
  const tile = $(`.tile[data-n="${n}"]`);
  if (tile) tile.scrollIntoView({ block: 'nearest' });
}
function stepViewer(d) {
  const n = S.viewer + d;
  if (n < 0 || n >= S.results.length) return;
  S.viewer = n; showViewerItem();
}
function showViewerItem() {
  const it = S.items[S.results[S.viewer]];
  const media = $('#vMedia');
  media.classList.remove('zoom');
  ZOOM.img = null; ZOOM.ptrs.clear();
  const url = fileUrl(it);
  const gate = gated(it);
  if (gate) {
    // an addon (e.g. Paywall) keeps this post closed: it shows what to do instead
    media.innerHTML = `<div class="gate-view"><img class="gate-bg" src="${thumbUrl(it)}" alt=""><div class="gate-box"></div></div>`;
    try { gate.viewer(itemView(it), $('.gate-box', media), () => showViewerItem()); } catch (e) { console.error(e); }
  } else if (it.type === 'video') {
    media.innerHTML = `<video src="${url}" controls autoplay loop playsinline></video>`;
    const v = $('video', media);
    v.volume = prefs().volume ?? 0.8;
    v.onvolumechange = () => { prefs().volume = v.volume; saveData(); };
    v.onerror = () => media.innerHTML = '<div class="v-missing">This video can\'t be played here (file missing or unsupported format).</div>';
  } else {
    media.innerHTML = `<img src="${url}" alt="">`;
    const img = $('img', media);
    zSetup(img);
    img.onerror = () => media.innerHTML = '<div class="v-missing">This file could not be loaded (moved or deleted?).</div>';
  }
  // preload neighbours
  [1, -1].forEach(d => { const o = S.items[S.results[S.viewer + d]]; if (o && o.type !== 'video' && !gated(o)) { const i = new Image(); i.src = fileUrl(o); } });

  $('#vCounter').textContent = `${fmt(S.viewer + 1)} / ${fmt(S.results.length)}`;
  $('.v-nav.prev').style.visibility = S.viewer > 0 ? '' : 'hidden';
  $('.v-nav.next').style.visibility = S.viewer < S.results.length - 1 ? '' : 'hidden';
  $('#vFav').classList.toggle('on', !!S.data.favorites[it.k]);
  $('#vPost').disabled = !it.post;
  drawViewerActions(it);

  const added = it.added ? new Date(it.added).toLocaleString() : '—';
  $('#vInfo').innerHTML = `
    <dt>${it.posts.length > 1 ? 'Sites' : 'Site'}</dt><dd class="multi">${it.posts.map((x, i) => `<div><span class="site-dot" style="background:${siteInfo(x.site).color}"></span>${esc(siteInfo(x.site).name)}${x.id ? ' · #' + esc(x.id) : ''}${x.post ? ` · <a href="#" data-post="${i}">post ↗</a>` : ''}</div>`).join('')}</dd>
    <dt>Rating</dt><dd>${it.rating ? `<span class="rate-chip"><i class="r-${it.rating}"></i>${RATING_NAME[it.rating]}</span>` : '—'}</dd>
    <dt>Type</dt><dd>${it.type} · ${esc(it.ext.toUpperCase())}</dd>
    <dt>Added</dt><dd>${esc(added)}</dd>
    <dt>File</dt><dd title="${esc(it.file)}">${esc(it.file)}</dd>
    ${it.site === 'local' && it.p.includes('\\') ? `<dt>Folder</dt><dd title="${esc(it.p)}">${esc(it.p.slice(0, it.p.lastIndexOf('\\')))}</dd>` : ''}`;
  renderViewerFolders(it);
  $$('#vInfo [data-post]').forEach(a => a.onclick = e => { e.preventDefault(); openPost(it.posts[+a.dataset.post]); });
  if (it.paths.length > 1) $('#vInfo').insertAdjacentHTML('beforeend', `<dt>Copies</dt><dd>${it.paths.length} files (same picture in different folders)</dd>`);
  const tags = it.tags.slice().sort();
  $('#vTagCount').textContent = tags.length;
  const groups = {};
  for (const t of tags) { const ty = typeFor(t, it.site); (groups[ty] = groups[ty] || []).push(t); }
  const typed = Object.keys(groups).some(g => g !== 'general');
  if (it.note) $('#vInfo').insertAdjacentHTML('beforeend', `<dt>Note</dt><dd title="${esc(it.note)}">${esc(it.note)}</dd>`);
  $('#vTags').innerHTML = TYPE_ORDER.filter(g => groups[g]).map(g =>
    (typed ? `<li class="tt-head tt-${g}">${TYPE_LABEL[g]}</li>` : '')
    + groups[g].map(t => `<li data-tag="${esc(t)}"><span class="t-name tt-${g}" title="${esc(nice(t))}">${esc(nice(t))}</span><span class="t-n">${fmt((S.tagIdx.get(t) || []).length)}</span>${OPS}</li>`).join('')
  ).join('');
}
function renderViewerFolders(it) {
  const fs = S.data.folders.filter(f => f.items.includes(it.k));
  $('#vFolders').innerHTML = fs.map(f => `<span class="chip">${esc(f.name)}<button data-unfolder="${f.id}" title="Remove from folder">✕</button></span>`).join('');
}
function viewerItem() { return S.viewer >= 0 ? S.items[S.results[S.viewer]] : null; }
function toggleFavItem(it) {
  const on = !S.data.favorites[it.k];
  setFav([it.k], on);
  $$(`.tile`).forEach(t => { if (S.items[S.results[+t.dataset.n]].k === it.k) $('.t-fav', t).classList.toggle('on', on); });
  if (viewerItem() === it) $('#vFav').classList.toggle('on', on);
  toast(on ? 'Added to favorites' : 'Removed from favorites');
}

// ------------------------------------------------------------------ autocomplete
const AC = { rows: [], on: -1 };
const META_SUGGEST = ['artist:', 'character:', 'copyright:', 'species:', 'rating:explicit', 'rating:questionable', 'rating:safe', 'rating:general', 'type:video', 'type:gif', 'type:image', 'type:animated',
  'fav:yes', 'infolder:no', 'order:random', 'order:added', 'order:added_asc', 'order:id', 'circle:'];
function currentToken() {
  const inp = $('#search');
  const v = inp.value.slice(0, inp.selectionStart);
  const m = v.match(/(\S*)$/);
  return m ? m[1] : '';
}
// suggestions for the word being typed (also used by addons)
function suggestRows(raw) {
  const pre = raw.match(/^[-~]/) ? raw[0] : '';
  const q = raw.slice(pre.length).toLowerCase();
  const rows = [];
  if (!q || !S.loaded) return { rows, pre, q };
  for (const m of META_SUGGEST.concat(S.allSites.map(x => 'site:' + x))) if (m.startsWith(q) && m !== q && !rows.some(r => r.t === m)) rows.push({ t: m, meta: true });
  const tm = q.match(/^([a-z]+):(.*)$/);
  if (tm && TYPE_FILTERS.includes(tm[1])) {
    for (const [t, n] of S.tagList) { if (typeOf(t) === tm[1] && t.startsWith(tm[2]) && t !== tm[2]) { rows.push({ t: tm[1] + ':' + t, n, ty: tm[1] }); if (rows.length >= 12) break; } }
  } else if (!q.includes(':')) {
    for (const [t, n] of S.tagList) { if (t.startsWith(q)) { rows.push({ t, n }); if (rows.length >= 12) break; } }
    if (rows.length < 12) for (const [t, n] of S.tagList) { if (!t.startsWith(q) && t.includes(q)) { rows.push({ t, n }); if (rows.length >= 12) break; } }
  }
  return { rows: rows.map(r => ({ ...r, pre })), pre, q };
}
function suggestHtml(rows, pre, q) {
  const hl = t => { const i = t.indexOf(q); return i < 0 ? esc(t) : esc(t.slice(0, i)) + '<b>' + esc(t.slice(i, i + q.length)) + '</b>' + esc(t.slice(i + q.length)); };
  return rows.map((r, i) => `<div class="ac-row" data-i="${i}"><span class="${r.meta ? 'meta' : 'tt-' + (r.ty || typeOf(r.t))}">${esc(pre)}${hl(r.t)}</span><span class="n">${r.n ? fmt(r.n) : ''}</span></div>`).join('');
}
function updateAC() {
  const box = $('#ac');
  const { rows, pre, q } = suggestRows(currentToken());
  AC.rows = rows; AC.on = -1;
  if (!rows.length) { box.classList.add('hidden'); return; }
  box.innerHTML = suggestHtml(rows, pre, q);
  box.classList.remove('hidden');
}
// tag suggestions for any text box (addons use this)
function attachSuggest(inp) {
  const box = document.createElement('div');
  box.className = 'ac ac-float hidden';
  document.body.appendChild(box);
  let rows = [], on = -1;
  const token = () => (inp.value.slice(0, inp.selectionStart).match(/(\S*)$/) || ['', ''])[1];
  const hide = () => { box.classList.add('hidden'); rows = []; };
  const show = () => {
    const r = suggestRows(token());
    rows = r.rows; on = -1;
    if (!rows.length) { hide(); return; }
    box.innerHTML = suggestHtml(rows, r.pre, r.q);
    const b = inp.getBoundingClientRect();
    Object.assign(box.style, { left: b.left + 'px', top: (b.bottom + 4) + 'px', width: Math.max(260, b.width) + 'px' });
    box.classList.remove('hidden');
  };
  const accept = i => {
    const r = rows[i]; if (!r) return;
    const before = inp.value.slice(0, inp.selectionStart).replace(/\S*$/, '');
    const after = inp.value.slice(inp.selectionStart).replace(/^\S*/, '');
    const ins = r.pre + r.t + (r.t.endsWith(':') ? '' : ' ');
    inp.value = before + ins + after.replace(/^\s+/, '');
    const pos = (before + ins).length;
    inp.setSelectionRange(pos, pos);
    hide(); inp.focus();
    inp.dispatchEvent(new Event('input'));
    if (r.t.endsWith(':')) show();
  };
  const move = d => {
    if (!rows.length) return;
    on = (on + d + rows.length) % rows.length;
    $$('.ac-row', box).forEach((el, i) => el.classList.toggle('on', i === on));
    const el = $$('.ac-row', box)[on]; if (el) el.scrollIntoView({ block: 'nearest' });
  };
  inp.addEventListener('input', e => { if (e.isTrusted) show(); });
  inp.addEventListener('keydown', e => {
    const open = !box.classList.contains('hidden');
    if (!open) return;
    if (e.key === 'ArrowDown') { e.preventDefault(); move(1); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); move(-1); }
    else if (e.key === 'Tab' || (e.key === 'Enter' && on >= 0)) { e.preventDefault(); e.stopPropagation(); accept(on < 0 ? 0 : on); }
    else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); hide(); }
  });
  inp.addEventListener('blur', () => setTimeout(hide, 150));
  box.addEventListener('mousedown', e => { const r = e.target.closest('.ac-row'); if (r) { e.preventDefault(); accept(+r.dataset.i); } });
  // the box goes away with its text box
  const watch = setInterval(() => { if (!document.body.contains(inp)) { box.remove(); clearInterval(watch); } }, 1000);
}
function acceptAC(i) {
  const r = AC.rows[i]; if (!r) return;
  const inp = $('#search');
  const before = inp.value.slice(0, inp.selectionStart).replace(/\S*$/, '');
  const after = inp.value.slice(inp.selectionStart).replace(/^\S*/, '');
  const ins = r.pre + r.t + (r.t.endsWith(':') ? '' : ' ');
  inp.value = before + ins + after.replace(/^\s+/, '');
  const pos = (before + ins).length;
  inp.setSelectionRange(pos, pos);
  $('#ac').classList.add('hidden'); AC.rows = [];
  inp.focus();
  if (r.t.endsWith(':')) updateAC();
}
function moveAC(d) {
  if (!AC.rows.length) return;
  AC.on = (AC.on + d + AC.rows.length) % AC.rows.length;
  $$('.ac-row').forEach((el, i) => el.classList.toggle('on', i === AC.on));
  const el = $$('.ac-row')[AC.on]; if (el) el.scrollIntoView({ block: 'nearest' });
}

// ------------------------------------------------------------------ status / server
let pollTimer = 0;
async function pollStatus() {
  clearTimeout(pollTimer);
  try {
    const st = await api.get('/api/status');
    const line = $('#statusLine');
    const total = st.thumbsTotal, done = Math.min(st.thumbsDone, total);
    if (st.building && total) {
      line.innerHTML = `Preparing thumbnails… ${fmt(done)} / ${fmt(total)}<div class="bar"><i style="width:${(done / total * 100).toFixed(1)}%"></i></div>`;
    } else {
      line.textContent = S.loaded ? `${fmt(S.items.length)} posts · ${fmt(S.tagList.length)} tags` : '';
    }
    if (st.changed || (st.ver != null && S.libVer != null && st.ver !== S.libVer && !st.fetching)) {
      line.insertAdjacentHTML('afterbegin', '<button class="pill refresh" id="libChanged">New downloads found · Refresh</button>');
      $('#libChanged').onclick = rescan;
    }
    pollTimer = setTimeout(pollStatus, st.building ? 2500 : 15000);
  } catch { pollTimer = setTimeout(pollStatus, 5000); }
}
async function reloadLibrary() {
  try { await loadLibrary(); } catch (e) { toast('Could not read the library'); console.error(e); }
  renderRateToggles();
  S.seed = Math.random();
  refresh(true);
  pollStatus();
}
async function rescan() {
  toast('Rescanning library…');
  await api.post('/api/rescan');
  await reloadLibrary();
  toast('Library updated');
}

// ------------------------------------------------------------------ theme
// Themes: "base" decides light or dark; "cls" adds a theme's own colours (style.css, extra themes).
const TH_ICON = {
  moon: '<svg viewBox="0 0 24 24"><path d="M20 14.5A8 8 0 0 1 9.5 4 8 8 0 1 0 20 14.5z"/></svg>',
  sun: '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="4"/><path d="M12 2.5v2M12 19.5v2M2.5 12h2M19.5 12h2M5.3 5.3l1.4 1.4M17.3 17.3l1.4 1.4M5.3 18.7l1.4-1.4M17.3 6.7l1.4-1.4"/></svg>',
  device: '<svg viewBox="0 0 24 24"><rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/></svg>',
  leaf: '<svg viewBox="0 0 24 24"><path d="M5 19c0-8.5 5.5-13.5 14-14-.5 8.5-5.5 14-14 14z"/><path d="M5 19l7.5-7.5"/></svg>',
  paw: '<svg viewBox="0 0 24 24"><circle cx="6.5" cy="10.5" r="1.9"/><circle cx="10" cy="6" r="1.9"/><circle cx="14.5" cy="6" r="1.9"/><circle cx="18" cy="10.5" r="1.9"/><path d="M12.2 11.5c2.6 0 5 3.4 5 5.6 0 1.7-1.3 2.4-2.6 2.1-.9-.2-1.5-.7-2.4-.7s-1.5.5-2.4.7c-1.3.3-2.6-.4-2.6-2.1 0-2.2 2.4-5.6 5-5.6z"/></svg>',
  spark: '<svg viewBox="0 0 24 24"><path d="M12 3.5l2 5.6 5.6 2-5.6 2-2 5.6-2-5.6-5.6-2 5.6-2z"/><path d="M19 3v3M17.5 4.5h3"/></svg>',
};
const THEMES = [
  { id: 'dark', name: 'Dark', base: 'dark', icon: TH_ICON.moon, bg: '#1c1d25', fg: '#c6b8ff', sw: ['#0e0f13', '#ff5f8f', '#8a6bff'] },
  { id: 'light', name: 'Light', base: 'light', icon: TH_ICON.sun, bg: '#fff4d6', fg: '#e0a100', sw: ['#f3f4f7', '#e93d74', '#7552f0'] },
  { id: 'system', name: 'Same as device', base: 'system', icon: TH_ICON.device, bg: '#e6e8ef', fg: '#55607a', sw: ['#0e0f13', '#f3f4f7', '#ff5f8f'] },
  { id: 'r34', name: 'Rule34', base: 'light', cls: 'theme-r34', icon: TH_ICON.leaf, bg: '#c6f0c0', fg: '#1f8f32', sw: ['#b9ebb3', '#1f8f32', '#1d3fb8'] },
  { id: 'e621', name: 'e621', base: 'dark', cls: 'theme-e621', icon: TH_ICON.paw, bg: '#1f3c67', fg: '#fcb328', sw: ['#012e56', '#fcb328', '#b4c7d9'] },
  { id: 'gelbooru', name: 'Gelbooru', base: 'light', cls: 'theme-gel', icon: TH_ICON.spark, bg: '#dde9f9', fg: '#006ffa', sw: ['#ffffff', '#006ffa', '#00a2ff'] },
];
const darkQuery = matchMedia('(prefers-color-scheme: dark)');
function themeNow() { return THEMES.find(t => t.id === (prefs().theme || 'dark')) || THEMES[0]; }
function isLight() { const t = themeNow(); return t.base === 'light' || (t.base === 'system' && !darkQuery.matches); }
const themeIco = t => `<span class="th-ico" style="background:${t.bg};color:${t.fg}">${t.icon}</span>`;
function applyTheme() {
  const t = themeNow(), light = isLight();
  document.body.classList.toggle('light', light);
  THEMES.forEach(x => { if (x.cls) document.body.classList.toggle(x.cls, x === t); });
  try { if (window.chrome && chrome.webview) chrome.webview.postMessage(light ? 'theme:light' : 'theme:dark'); } catch { }
  try { localStorage.setItem('bb-theme', ((light ? 'light' : 'dark') + (t.cls ? ' ' + t.cls : ''))); } catch { }
  const b = $('#themeBtn');
  if (b) { b.innerHTML = t.icon; b.title = 'Theme: ' + t.name + ' (click to choose another)'; }
}
function setTheme(id) { prefs().theme = id; saveData(); applyTheme(); }
function themeMenu(btn) {
  const r = btn.getBoundingClientRect(), cur = themeNow().id;
  showMenu(r.right - 210, r.bottom + 6, THEMES.map(t => ({
    cls: 'th-row', run: () => setTheme(t.id),
    label: `${themeIco(t)}${esc(t.name)}${t.id === cur ? '<span class="th-check">✓</span>' : ''}`,
  })));
}
darkQuery.addEventListener('change', () => { if (themeNow().base === 'system') applyTheme(); });

// ------------------------------------------------------------------ events
function bind() {
  applyTheme();
  $('#themeBtn').onclick = e => { e.stopPropagation(); themeMenu(e.currentTarget); };
  $('#rateToggles').addEventListener('click', e => {
    const b = e.target.closest('.rt'); if (!b) return;
    const r = b.dataset.r;
    if (e.ctrlKey) setRatings(x => x === r);
    else setRatings((x, on) => x === r ? !on : on);
  });
  $('#rateToggles').addEventListener('contextmenu', e => {
    const b = e.target.closest('.rt'); if (!b) return;
    e.preventDefault();
    const r = b.dataset.r;
    const only = RATING_KEYS.every(x => ratingOn(x) === (x === r));
    setRatings(x => only ? true : x === r);   // right-click again: show everything
  });
  // search box
  const inp = $('#search');
  inp.addEventListener('input', () => { updateAC(); $('#clearSearch').classList.toggle('hidden', !inp.value.trim()); });
  inp.addEventListener('click', updateAC);
  inp.addEventListener('keydown', e => {
    const acOpen = !$('#ac').classList.contains('hidden');
    if (e.key === 'ArrowDown' && acOpen) { e.preventDefault(); moveAC(1); }
    else if (e.key === 'ArrowUp' && acOpen) { e.preventDefault(); moveAC(-1); }
    else if (e.key === 'Tab' && acOpen) { e.preventDefault(); acceptAC(AC.on < 0 ? 0 : AC.on); }
    else if (e.key === 'Enter') {
      if (acOpen && AC.on >= 0) { e.preventDefault(); acceptAC(AC.on); return; }
      $('#ac').classList.add('hidden');
      go(S.scope, inp.value.trim().replace(/\s+/g, ' '));
      inp.blur();
    }
    else if (e.key === 'Escape') { $('#ac').classList.add('hidden'); inp.blur(); }
  });
  inp.addEventListener('blur', () => setTimeout(() => $('#ac').classList.add('hidden'), 150));
  $('#ac').addEventListener('mousedown', e => { const r = e.target.closest('.ac-row'); if (r) { e.preventDefault(); acceptAC(+r.dataset.i); } });
  $('#clearSearch').onclick = () => go(S.scope, '');

  // sort + size
  $('#sort').innerHTML = SORTS.map(([v, l]) => `<option value="${v}">${l}</option>`).join('');
  $('#sort').value = prefs().sort || 'here';
  $('#sort').onchange = () => { prefs().sort = $('#sort').value; saveData(); if ($('#sort').value === 'random') S.seed = Math.random(); go(S.scope, S.query); };
  const slider = $('#sizeSlider');
  slider.value = prefs().tile || 200;
  document.documentElement.style.setProperty('--tile', slider.value + 'px');
  slider.oninput = () => { document.documentElement.style.setProperty('--tile', slider.value + 'px'); prefs().tile = +slider.value; saveData(); requestAnimationFrame(fillCheck); };
  document.body.classList.toggle('crop', prefs().crop !== false);

  $('#settingsBtn').onclick = () => openSettings();
  $('#helpBtn').onclick = openHelp;
  $('#modalBack').addEventListener('mousedown', e => { if (e.target.id === 'modalBack') closeModal(); });

  // sidebar navigation
  $$('.nav-item').forEach(a => a.onclick = () => a.dataset.scope === 'fetch' ? (location.hash = '#fetch') : go(a.dataset.scope, ''));
  $('#newFolderBtn').onclick = async e => {
    e.stopPropagation();
    const name = await promptModal('New folder', '', 'e.g. an artist, a character or a theme');
    if (name) { const f = createFolder(name, null); go('folder:' + f.id, ''); }
  };
  $('#folderTree').addEventListener('click', e => {
    const row = e.target.closest('.f-row'); if (!row) return;
    const f = getFolder(row.dataset.fid);
    if (e.target.closest('.caret')) { f.open = !f.open; saveData(); renderFolderTree(); return; }
    go('folder:' + f.id, '');
  });
  $('#folderTree').addEventListener('contextmenu', e => {
    const row = e.target.closest('.f-row'); if (!row) return;
    e.preventDefault();
    const f = getFolder(row.dataset.fid);
    showMenu(e.clientX, e.clientY, [
      { label: 'Open', run: () => go('folder:' + f.id, '') },
      { label: 'New folder inside…', run: async () => { const n = await promptModal('New folder inside “' + f.name + '”', '', 'Folder name'); if (n) createFolder(n, f.id); } },
      { label: 'Rename…', run: async () => { const n = await promptModal('Rename folder', f.name); if (n) { f.name = n; foldersChanged(); renderHead(); } } },
      f.parent ? { label: 'Move to top level', run: () => { f.parent = null; foldersChanged(); } } : null,
      typeof shareFolder === 'function' ? { label: 'Share folder… (list for a friend)', run: () => shareFolder(f) } : null,
      '-',
      { label: 'Delete folder…', cls: 'danger', run: async () => {
        const sub = descendants(f.id);
        const ok = await confirmModal('Delete “' + f.name + '”?', `${sub.length ? `This also deletes ${sub.length} folder(s) inside it. ` : ''}The pictures themselves stay in your library.`, 'Delete');
        if (!ok) return;
        const gone = new Set([f.id, ...sub.map(x => x.id)]);
        S.data.folders = S.data.folders.filter(x => !gone.has(x.id));
        foldersChanged();
        if (gone.has(S.scope.slice(7))) go('all', '');
      } },
    ].filter(Boolean));
  });
  $('#tagList').addEventListener('click', e => tagListClick(e, false));
  $('#siteList').addEventListener('click', e => {
    const li = e.target.closest('.site-row'); if (!li) return;
    const site = li.dataset.site;
    if (e.ctrlKey || e.metaKey) setSites(x => x === site);
    else setSites((x, on) => x === site ? !on : on);
  });
  $('#siteList').addEventListener('contextmenu', e => {
    const li = e.target.closest('.site-row'); if (!li) return;
    e.preventDefault();
    const site = li.dataset.site;
    const only = S.allSites.every(x => siteOn(x) === (x === site));
    setSites(x => only ? true : x === site);
  });
  $('#vTags').addEventListener('click', e => tagListClick(e, true));
  $('#crumbs').addEventListener('click', e => { const a = e.target.closest('[data-go]'); if (a) go(a.dataset.go, ''); });
  $('#subfolders').addEventListener('click', e => { const a = e.target.closest('[data-go]'); if (a) go(a.dataset.go, ''); });

  // grid
  const grid = $('#grid');
  grid.addEventListener('load', e => { if (e.target.tagName === 'IMG') e.target.classList.add('ok'); }, true);
  grid.addEventListener('error', e => {
    if (e.target.tagName !== 'IMG') return;
    const tile = e.target.closest('.tile'); if (!tile) return;
    const it = S.items[S.results[+tile.dataset.n]];
    e.target.remove();
    tile.insertAdjacentHTML('afterbegin', `<div class="nothumb">${it ? esc(it.ext) : ''}</div>`);
  }, true);
  grid.addEventListener('click', e => {
    const tile = e.target.closest('.tile'); if (!tile) return;
    const n = +tile.dataset.n;
    const it = S.items[S.results[n]];
    if (e.target.closest('.t-fav')) { toggleFavItem(it); return; }
    if (e.target.closest('.t-check') || e.ctrlKey || e.shiftKey || S.selected.size) { toggleSel(n, e.shiftKey); return; }
    openViewer(n);
  });
  grid.addEventListener('contextmenu', e => {
    const tile = e.target.closest('.tile'); if (!tile) return;
    e.preventDefault();
    const n = +tile.dataset.n, it = S.items[S.results[n]];
    const keys = S.selected.has(it.k) ? Array.from(S.selected) : [it.k];
    const many = keys.length > 1 ? ` (${keys.length})` : '';
    const inFolder = S.scope.startsWith('folder:');
    showMenu(e.clientX, e.clientY, [
      { label: 'Open', run: () => openViewer(n) },
      { label: (S.data.favorites[it.k] ? 'Unfavorite' : 'Favorite') + many, run: () => { const on = !S.data.favorites[it.k]; setFav(keys, on); refresh(false); } },
      { label: 'Add to folder…' + many, run: () => folderPicker(tile, keys) },
      inFolder ? { label: 'Remove from this folder' + many, cls: 'danger', run: () => { removeFromFolder(S.scope.slice(7), keys); clearSelection(); refresh(false); } } : null,
      '-',
      { label: 'Select', run: () => toggleSel(n, false) },
      S.local ? { label: 'Show in Explorer', run: () => api.post('/api/reveal', { r: it.r, p: it.p }) } : null,
      ...it.posts.filter(x => x.post).map(x => ({ label: 'Open post on ' + siteInfo(x.site).name, run: () => openPost(x) })),
      ...(keys.length === 1 ? postActions(it).map(({ a, v }) => ({ label: esc(a.label), run: () => a.run(v, null) })) : []),
      S.local ? '-' : null,
      S.local ? { label: 'Delete file' + (keys.length > 1 ? 's' : '') + '…' + many, cls: 'danger', run: () => deleteKeys(keys) } : null,
    ].filter(Boolean));
  });
  // hover preview of gifs / videos
  let hoverTimer = 0;
  grid.addEventListener('mouseover', e => {
    const tile = e.target.closest('.tile');
    if (!tile || tile.dataset.hov || prefs().noHoverVideo) return;
    const it = S.items[S.results[+tile.dataset.n]];
    if (!it || it.type === 'image' || gated(it)) return;
    clearTimeout(hoverTimer);
    hoverTimer = setTimeout(() => {
      if (!tile.matches(':hover')) return;
      tile.dataset.hov = '1';
      const el = it.type === 'video' ? Object.assign(document.createElement('video'), { muted: true, loop: true, autoplay: true, playsInline: true }) : document.createElement('img');
      el.src = fileUrl(it);
      el.className = 'ok hov';
      el.style.cssText = 'position:absolute;inset:0;width:100%;height:100%;object-fit:' + (prefs().crop !== false ? 'cover' : 'contain') + ';background:var(--panel2)';
      tile.insertBefore(el, tile.querySelector('.badges') || null);
      const leave = () => { el.remove(); delete tile.dataset.hov; tile.removeEventListener('mouseleave', leave); };
      tile.addEventListener('mouseleave', leave);
    }, 350);
  });

  // drag & drop: pictures onto folders / favorites, folders onto folders
  grid.addEventListener('dragstart', e => {
    const tile = e.target.closest('.tile'); if (!tile) return;
    const it = S.items[S.results[+tile.dataset.n]];
    const keys = S.selected.has(it.k) ? Array.from(S.selected) : [it.k];
    e.dataTransfer.setData('text/bb-keys', JSON.stringify(keys));
    e.dataTransfer.effectAllowed = 'copy';
    const img = $('img', tile); if (img) e.dataTransfer.setDragImage(img, 40, 40);
  });
  $('#folderTree').addEventListener('dragstart', e => {
    const row = e.target.closest('.f-row'); if (!row) return;
    e.dataTransfer.setData('text/bb-folder', row.dataset.fid);
    e.dataTransfer.effectAllowed = 'move';
  });
  const dropTarget = e => e.target.closest('.f-row, .nav-item[data-scope="fav"], #foldersHead');
  document.addEventListener('dragover', e => {
    const t = dropTarget(e); if (!t) return;
    const types = e.dataTransfer.types;
    const isKeys = types.includes('text/bb-keys'), isFolder = types.includes('text/bb-folder');
    if ((t.classList.contains('f-row') && (isKeys || isFolder)) || (t.dataset.scope === 'fav' && isKeys) || (t.id === 'foldersHead' && isFolder)) {
      e.preventDefault();
      $$('.drop-ok').forEach(x => x !== t && x.classList.remove('drop-ok'));
      t.classList.add('drop-ok');
    }
  });
  document.addEventListener('dragleave', e => { const t = dropTarget(e); if (t && !t.contains(e.relatedTarget)) t.classList.remove('drop-ok'); });
  document.addEventListener('drop', e => {
    const t = dropTarget(e);
    $$('.drop-ok').forEach(x => x.classList.remove('drop-ok'));
    if (!t) return;
    e.preventDefault();
    const keysRaw = e.dataTransfer.getData('text/bb-keys');
    const fid = e.dataTransfer.getData('text/bb-folder');
    if (keysRaw) {
      const keys = JSON.parse(keysRaw);
      if (t.dataset.scope === 'fav') { setFav(keys, true); toast(`Added ${keys.length} to favorites`); refresh(false); }
      else if (t.dataset.fid) addToFolder(t.dataset.fid, keys);
      clearSelection();
    } else if (fid) {
      const f = getFolder(fid); if (!f) return;
      const target = t.dataset.fid || null;
      if (target === fid || (target && descendants(fid).some(d => d.id === target))) { toast("Can't move a folder into itself"); return; }
      f.parent = target;
      if (target) getFolder(target).open = true;
      foldersChanged(); renderHead();
      toast(target ? `Moved “${f.name}” into “${getFolder(target).name}”` : `Moved “${f.name}” to top level`);
    }
  });

  // selection bar
  $('#selFav').onclick = () => { setFav(Array.from(S.selected), true); toast('Added to favorites'); clearSelection(); refresh(false); };
  $('#selUnfav').onclick = () => { setFav(Array.from(S.selected), false); toast('Removed from favorites'); clearSelection(); refresh(false); };
  $('#selFolder').onclick = e => folderPicker(e.currentTarget, Array.from(S.selected), null);
  $('#selRemove').onclick = () => { removeFromFolder(S.scope.slice(7), Array.from(S.selected)); clearSelection(); refresh(false); };
  $('#selAll').onclick = selectAll;
  $('#selClear').onclick = () => clearSelection();
  $('#selDelete').onclick = () => deleteKeys(Array.from(S.selected));

  // viewer
  $('.v-nav.prev').onclick = () => stepViewer(-1);
  $('.v-nav.next').onclick = () => stepViewer(1);
  $('#vClose').onclick = closeViewer;
  $('#vFav').onclick = () => toggleFavItem(viewerItem());
  $('#vFolder').onclick = e => { const it = viewerItem(); folderPicker(e.currentTarget, [it.k], () => renderViewerFolders(it)); };
  $('#vPost').onclick = () => { const it = viewerItem(); if (it.post) openPost(it); };
  $('#vReveal').onclick = () => { const it = viewerItem(); api.post('/api/reveal', { r: it.r, p: it.p }); };
  $('#vCopy').onclick = () => { navigator.clipboard.writeText(viewerItem().tags.join(' ')).then(() => toast('Tags copied')); };
  $('#vFolders').addEventListener('click', e => {
    const b = e.target.closest('[data-unfolder]'); if (!b) return;
    const it = viewerItem(); removeFromFolder(b.dataset.unfolder, [it.k]); renderViewerFolders(it);
  });
  $('.v-stage').addEventListener('click', e => {
    if (Date.now() - ZOOM.justMoved < 400) return;           // the end of a drag, pinch or tap on the picture
    if (e.target.id === 'vMedia' || e.target.classList.contains('v-stage')) closeViewer();
  });
  $('.v-stage').addEventListener('wheel', e => {
    if ($('#vMedia').classList.contains('zoom') || e.target.tagName === 'VIDEO') return;
    e.preventDefault(); stepViewer(e.deltaY > 0 ? 1 : -1);
  }, { passive: false });

  // keyboard
  document.addEventListener('keydown', e => {
    if (document.body.classList.contains('bb-overlay')) return;
    const typing = /INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName);
    if (e.key === 'Escape') {
      if (!$('#menu').classList.contains('hidden')) { closeMenu(); return; }
      if (!$('#modalBack').classList.contains('hidden')) { closeModal(); return; }
      if (S.viewer >= 0) { closeViewer(); return; }
      if (S.selected.size) { clearSelection(); return; }
    }
    if (typing) return;
    if (document.body.classList.contains('fv')) return;      // the Download page has no picture shortcuts
    if (S.viewer >= 0) {
      if (e.key === 'ArrowRight' || e.key === 'd') { stepViewer(1); e.preventDefault(); }
      else if (e.key === 'ArrowLeft' || e.key === 'a') { stepViewer(-1); e.preventDefault(); }
      else if (e.key === 'f') toggleFavItem(viewerItem());
      else if (ZOOM.img && (e.key === '+' || e.key === '=')) zKey(1.5);
      else if (ZOOM.img && e.key === '-') zKey(1 / 1.5);
      else if (ZOOM.img && e.key === '0') zReset(true);
      return;
    }
    if (e.key === '/') { e.preventDefault(); $('#search').focus(); }
    else if (paged() && e.key === 'ArrowRight' && !S.selected.size) gotoPage(S.page + 1);
    else if (paged() && e.key === 'ArrowLeft' && !S.selected.size) gotoPage(S.page - 1);
    else if (e.key === 'a' && e.ctrlKey) { e.preventDefault(); selectAll(); }
  });
  document.addEventListener('mousedown', e => { if (!e.target.closest('#menu') && !e.target.closest('#selFolder') && !e.target.closest('#vFolder')) closeMenu(); });

  // pages
  $('#pager').addEventListener('click', e => { const b = e.target.closest('.pg'); if (b && !b.disabled) gotoPage(+b.dataset.p); });
  $('#pager').addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.tagName === 'INPUT') gotoPage(+e.target.value || 1); });

  // infinite scroll
  new IntersectionObserver(es => { if (es[0].isIntersecting) renderMore(); }, { root: $('#main'), rootMargin: '1400px' }).observe($('#sentinel'));
  window.addEventListener('resize', () => requestAnimationFrame(fillCheck));
  window.addEventListener('hashchange', () => { if (location.hash === '#settings') { history.replaceState(null, '', '#s=all'); openSettings('share'); return; } applyHash(); });

  window.addEventListener('pagehide', () => flushData(true));
  document.addEventListener('visibilitychange', () => { if (document.hidden) flushData(true); });

  // lock (sign out this device)
  $('#supportBtn').onclick = openSupport;
  $('#lockBtn').onclick = async () => { if (await confirmModal('Lock BooruWare?', 'You\'ll need your password to get back in on this device.', 'Lock')) lockNow(); };

  // phone: slide-out sidebar
  $('#menuBtn').onclick = () => document.body.classList.toggle('drawer');
  $('#drawerBack').onclick = () => document.body.classList.remove('drawer');
  $('#sidebar').addEventListener('click', e => { if (e.target.closest('.nav-item, .f-row .f-name, .t-name')) document.body.classList.remove('drawer'); });

  // touch: press and hold a thumbnail to select it
  let holdTimer = 0, held = false, holdXY = null;
  grid.addEventListener('touchstart', e => {
    const tile = e.target.closest('.tile'); if (!tile || e.touches.length > 1) return;
    held = false; holdXY = [e.touches[0].clientX, e.touches[0].clientY];
    holdTimer = setTimeout(() => { held = true; toggleSel(+tile.dataset.n, false); if (navigator.vibrate) navigator.vibrate(15); }, 480);
  }, { passive: true });
  grid.addEventListener('touchmove', e => { if (holdXY && Math.hypot(e.touches[0].clientX - holdXY[0], e.touches[0].clientY - holdXY[1]) > 10) clearTimeout(holdTimer); }, { passive: true });
  grid.addEventListener('touchend', e => { clearTimeout(holdTimer); if (held) { e.preventDefault(); held = false; } });
  grid.addEventListener('contextmenu', e => { if (matchMedia('(hover: none)').matches) e.preventDefault(); }, true);

  // viewer: swipe left/right, and show/hide the info panel on phones
  let sw = null;
  $('.v-stage').addEventListener('touchstart', e => { if (e.touches.length === 1) sw = [e.touches[0].clientX, e.touches[0].clientY, Date.now()]; }, { passive: true });
  $('.v-stage').addEventListener('touchend', e => {
    if (!sw || $('#vMedia').classList.contains('zoom') || ZOOM.pinched) { sw = null; return; }
    const t = e.changedTouches[0], dx = t.clientX - sw[0], dy = t.clientY - sw[1];
    if (Math.abs(dx) > 60 && Math.abs(dx) > Math.abs(dy) * 1.5 && Date.now() - sw[2] < 700) stepViewer(dx < 0 ? 1 : -1);
    else if (dy > 90 && Math.abs(dy) > Math.abs(dx) * 1.5 && Date.now() - sw[2] < 700) closeViewer();
    sw = null;
  }, { passive: true });
  $('#vInfoToggle').onclick = () => $('#viewer').classList.toggle('info-open');
}

function tagListClick(e, fromViewer) {
  const li = e.target.closest('li[data-tag]'); if (!li) return;
  const tag = li.dataset.tag;
  const op = e.target.closest('.t-op');
  if (fromViewer) closeViewer();
  if (op) addToQuery(op.dataset.op === 'not' ? '-' + tag : tag);
  else if (e.target.closest('.t-name')) fromViewer ? searchTag(tag) : go(S.scope, tag);
}

// ------------------------------------------------------------------ addons
const ADDON_TABS = [];
const ADDON_BUTTONS = [];
const ADDON_HELP = [];
function layoutAddonButtons() {
  $$('.addon-btn').forEach(b => b.remove());
  if (!ADDON_BUTTONS.length) return;
  const make = (html, title, fn) => {
    const b = document.createElement('button');
    b.className = 'icon-btn addon-btn'; b.title = title; b.innerHTML = html; b.onclick = fn;
    $('#settingsBtn').before(b);
    return b;
  };
  if (ADDON_BUTTONS.length === 1) { const a = ADDON_BUTTONS[0]; make(a.icon, a.title, a.onClick); return; }
  const more = make('<svg viewBox="0 0 24 24"><circle cx="5" cy="12" r="1.6"/><circle cx="12" cy="12" r="1.6"/><circle cx="19" cy="12" r="1.6"/></svg>', 'Addons', () => {
    const r = more.getBoundingClientRect();
    showMenu(r.right - 240, r.bottom + 6, ADDON_BUTTONS.map(a => ({ label: `<span class="m-ico">${a.icon}</span>${esc(a.title)}`, run: a.onClick })));
  });
  more.classList.add('addon-more');
}
const ADDON_EVENTS = {};
const ADDON_VETO = {};
// post actions: an addon's button in the viewer and an entry in a post's right-click menu (never for closed posts)
const POST_ACTIONS = [];
function postActions(it) {
  if (!it || gated(it)) return [];
  const v = itemView(it);
  return POST_ACTIONS.filter(a => { try { return !a.show || a.show(v); } catch { return false; } }).map(a => ({ a, v }));
}
function drawViewerActions(it) {
  const box = $('#vAddonActions'); if (!box) return;
  box.innerHTML = '';
  postActions(it).forEach(({ a, v }) => {
    const b = document.createElement('button');
    b.className = 'v-btn'; b.title = a.title || a.label; b.innerHTML = a.icon || esc(a.label.slice(0, 1));
    b.onclick = () => { try { a.run(v, b); } catch (e) { console.error(e); } };
    box.appendChild(b);
  });
}
// gates: an addon can keep posts closed (blurred in the grid, its own panel in the viewer)
const GATES = [];
function gated(it) { for (const g of GATES) { try { if (g.locked(it.k)) return g; } catch { } } return null; }
function refreshGates() {
  $$('#grid .tile').forEach(t => { const it = S.items[S.results[+t.dataset.n]]; if (it) t.classList.toggle('gated', !!gated(it)); });
  if (S.viewer >= 0) showViewerItem();
}
function emit(ev, ...args) { (ADDON_EVENTS[ev] || []).forEach(fn => { try { fn(...args); } catch (e) { console.error(e); } }); }
function itemView(it) {
  return { key: it.k, file: it.file, type: it.type, ext: it.ext, site: it.site, sites: it.sites.slice(), rating: it.rating, tags: it.tags.slice(),
           url: fileUrl(it), thumb: thumbUrl(it), preview: it.type === 'image' ? previewUrl(it) : fileUrl(it),
           // a smaller copy for things that don't fill the screen (popups): less memory
           previewSmall: it.type === 'image' ? previewUrl(it) + '&s=' + (S.local && !(navigator.deviceMemory && navigator.deviceMemory <= 4) ? 1280 : 1024) : fileUrl(it), post: it.post,
           // where it came from on the web: per site, the post page and the file's own address (when the download saved it)
           links: it.posts.map(x => ({ site: x.site, post: x.post || '', source: x.source || '', fileurl: x.fileurl || '' })) };
}
// BB.addon('my-addon', api => { ... }) is how an addon starts
window.BB = {
  version: '1.0',
  addon(id, setup) {
    const api = {
      id,
      local: S.local,
      esc, toast, nice,
      modal: html => modal(html), closeModal, onModalCancel: fn => { modalCancel = fn; },
      // closes the post viewer (e.g. a Cancel button in a gate's panel)
      closeViewer: () => { if (S.viewer >= 0) closeViewer(); },
      siteInfo: x => Object.assign({}, siteInfo(x)),
      sites: () => S.allSites.map(x => ({ site: x, name: siteInfo(x).name, count: S.items.filter(it => it.sites.includes(x)).length })),
      folders: () => S.data.folders.map(f => ({ id: f.id, name: f.name, parent: f.parent || null, count: f.items.filter(k => S.byKey.has(k)).length,
                                                 path: folderPath(f).map(x => x.name).join(' › ') })),
      // scope: 'all' | 'fav' | 'folder:<id>'; query: same as the search box; sites: null or ['gelbooru', ...]
      search(opt) {
        opt = opt || {};
        let idx;
        if (opt.scope && opt.scope.startsWith('folder:') && opt.subfolders) {
          const ids = [opt.scope.slice(7), ...descendants(opt.scope.slice(7)).map(f => f.id)];
          const set = new Set();
          ids.forEach(id => searchCore('folder:' + id, opt.query || '', opt.sites || null, opt.allRatings).res.forEach(i => set.add(i)));
          idx = Array.from(set);
        } else idx = searchCore(opt.scope || 'all', opt.query || '', opt.sites || null, opt.allRatings).res;
        // posts another addon keeps closed (Paywall) aren't handed out
        return idx.filter(i => !GATES.length || !gated(S.items[i])).map(i => itemView(S.items[i]));
      },
      data: {
        get: () => api_get(`/api/addon/data?id=${enc(id)}`),
        save: obj => api.post2(`/api/addon/data?id=${enc(id)}`, obj),
      },
      files: dir => api_get(`/api/addon/files?id=${enc(id)}&dir=${enc(dir || '')}`).then(r => r.files || []),
      fileUrl: p => `/addon-file?id=${enc(id)}&p=${enc(p)}`,
      openFolder: dir => api.post2('/api/addon/open', { id, dir: dir || '' }),
      // extra folders the addon reads from (chosen on the PC; phones only see their names)
      extFolders: () => api_get(`/api/addon/folders?id=${enc(id)}`).then(r => r.folders || []),
      setExtFolders: list => api_post('/api/addon/folders', { id, folders: list }).then(r => r.folders || []),
      extFiles: i => api_get(`/api/addon/extfiles?id=${enc(id)}&i=${i}`).then(r => r.files || []),
      extUrl: (i, p) => `/addon-ext?id=${enc(id)}&i=${i}&p=${enc(p)}`,
      pickFolder: (title, start) => api_post('/api/pickfolder', { kind: 'addon', title: title || '', start: start || '' }).then(r => r.path || ''),
      // one addon button shows in the top bar; with more, they go into one “⋯” menu
      addTopButton(o) {
        const b = { id, title: o.title || id, icon: o.icon || '★', onClick: o.onClick };
        ADDON_BUTTONS.push(b);
        layoutAddonButtons();
        return b;
      },
      // a section in Help › Troubleshooting (html)
      addHelp(o) { ADDON_HELP.push({ id, title: o.title || id, html: o.html || '' }); },
      addSettingsTab(o) { ADDON_TABS.push({ key: 'addon:' + id + ':' + (o.id || 'main'), title: o.title, render: o.render }); },
      openSettingsTab(tabId) { openSettings('addon:' + id + ':' + (tabId || 'main')); },
      on(ev, fn) { (ADDON_EVENTS[ev] = ADDON_EVENTS[ev] || []).push(fn); },
      // a full-screen addon view: the library underneath stops drawing (saves memory and work)
      overlay(on) {
        document.body.classList.toggle('bb-overlay', !!on);
        if (on) { $$('#vMedia video').forEach(v => v.pause()); closeMenu(); }
      },
      tagSuggest: inp => attachSuggest(inp),
      // keeps posts closed: locked(key) -> true/false; viewer(post, box, redraw) fills the viewer's panel for a closed post
      addGate(g) { GATES.push(g); refreshGates(); },
      refreshGates: () => refreshGates(),
      // shows a post's thumbnail again (after it changed, e.g. once Censor has checked it)
      refreshThumb(k) {
        $$('#grid .tile').forEach(t => { const it = S.items[S.results[+t.dataset.n]]; if (it && it.k === k) { const img = $('img', t); if (img) img.src = thumbUrl(it) + '&t=' + Date.now(); } });
        if (S.viewer >= 0) { const it = S.items[S.results[S.viewer]]; if (it && it.k === k) showViewerItem(); }
      },
      // the posts on screen right now (keys), e.g. to check those first
      visibleKeys() {
        const h = innerHeight, out = [];
        $$('#grid .tile').forEach(t => { const r = t.getBoundingClientRect(); if (r.bottom > -200 && r.top < h + 400) { const it = S.items[S.results[+t.dataset.n]]; if (it) out.push(it.k); } });
        if (S.viewer >= 0) { const it = S.items[S.results[S.viewer]]; if (it) out.unshift(it.k); }
        return out;
      },
      // a button for a post: in the viewer and its right-click menu. o: { label, title, icon (svg), show(post) -> bool, run(post, buttonOrNull) }
      addPostAction(o) { POST_ACTIONS.push(Object.assign({ id }, o)); if (S.viewer >= 0) drawViewerActions(S.items[S.results[S.viewer]]); },
      // asked before this addon is switched off in Settings › Addons: return a message to keep it on, or '' to allow
      vetoDisable(fn) { ADDON_VETO[id] = fn; },
      log: msg => clientLog('[' + id + '] ' + msg),
      // opens a web page in the normal browser (on the PC) or a new tab (other devices); false = it was blocked
      openUrl: url => openUrl(url),
      supportUrl: SUPPORT_URL,
      post2: null,
    };
    api.post2 = (u, b) => api_post(u, b);
    try { setup(api); } catch (e) { console.error('Addon ' + id + ' failed:', e); toast('Addon “' + id + '” could not start'); }
  },
};
const APP_URL = 'https://github.com/badraccoon404/BooruWare-Android/releases/latest';
// the Android app's Back button: closes what is open on top (viewer, window, menu) before leaving the app
window.bwBack = () => {
  const esc_ = () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
  if (document.body.classList.contains('bb-overlay')) { esc_(); return true; }          // an addon's full-screen view (Goon Controller: ends the session)
  if (!$('#menu').classList.contains('hidden')) { closeMenu(); return true; }
  if (!$('#modalBack').classList.contains('hidden')) { closeModal(); return true; }
  if (S.viewer >= 0) { closeViewer(); return true; }
  if (document.body.classList.contains('drawer')) { document.body.classList.remove('drawer'); return true; }
  if (S.selected.size) { clearSelection(); return true; }
  if (history.length > 1 && location.hash && location.hash !== '#s=all') { history.back(); return true; }
  return false;
};
const api_get = u => api.get(u);
const api_post = (u, b) => api.post(u, b);
async function loadAddons() {
  let list = [];
  try { list = (await api.get('/api/addons')).addons || []; } catch { return; }
  for (const a of list) {
    if (!a.enabled) continue;
    if (a.style) { const l = document.createElement('link'); l.rel = 'stylesheet'; l.href = `/addons/${a.id}/${a.style}?v=${enc(a.version)}`; document.head.appendChild(l); }
    await new Promise(res => {
      const sc = document.createElement('script');
      sc.src = `/addons/${a.id}/${a.script}?v=${enc(a.version)}`;
      sc.onload = res; sc.onerror = () => { toast('Addon “' + a.name + '” could not be loaded'); res(); };
      document.body.appendChild(sc);
    });
  }
}

// ------------------------------------------------------------------ start
(async function start() {
  try {
    const st = await fetch('/api/auth/status', { cache: 'no-store' }).then(r => r.json());
    if (!st.signedIn) { toLogin(); return; }
    S.local = !!st.local;
  } catch { }
  document.body.classList.toggle('remote', !S.local);
  if (typeof fetchStart === 'function') fetchStart();
  // adults only: nothing from the library is shown before the notice is accepted
  let firstTime = false;
  try {
    const age = await api.get('/api/age');
    if (!age.confirmed) { await ageGate(false); firstTime = true; }
  } catch { }
  try { const d = await api.get('/api/data'); S.data = Object.assign({ favorites: {}, folders: [], prefs: {} }, d); }
  catch { toast('Could not load saved favorites/folders'); }
  bind();
  renderFolderTree();
  $('#viewTitle').textContent = 'Loading library…';
  await reloadLibrary();
  await loadAddons();
  emit('library-loaded');
  if (S.local) checkUpdates(false);
  if (location.hash === '#fetch') applyHash();
  else if (location.hash === '#settings') { history.replaceState(null, '', '#s=all'); applyHash(); openSettings('share'); }
  else if (location.hash) applyHash(); else go('all', '');
  if (firstTime) openHelp('start');      // first start: the quickstart guide
})();


// ------------------------------------------------------------------ zooming pictures in the viewer
// PC: click = zoom in where you click (or out again), mouse wheel / Ctrl+wheel = zoom in and out at the cursor,
//     drag = move around, + - 0 on the keyboard. Phones and tablets: pinch to zoom, drag with one finger to move,
//     double-tap to zoom in, one tap to zoom all the way out.
const ZOOM = { img: null, s: 1, tx: 0, ty: 0, ptrs: new Map(), start: null, pinch: null, moved: false, pinched: false, lastTap: 0, justMoved: 0 };
function zSetup(img) {
  Object.assign(ZOOM, { img, s: 1, tx: 0, ty: 0, start: null, pinch: null, moved: false, pinched: false, lastTap: 0 });
  ZOOM.ptrs.clear();
  img.draggable = false;
  img.addEventListener('pointerdown', zDown);
  img.addEventListener('pointermove', zMove);
  img.addEventListener('pointerup', zUp);
  img.addEventListener('pointercancel', zUp);
  img.addEventListener('wheel', zWheel, { passive: false });
  img.addEventListener('dragstart', e => e.preventDefault());
}
function zApply(anim) {
  const im = ZOOM.img; if (!im) return;
  im.classList.toggle('z-anim', !!anim);
  im.style.transform = ZOOM.s > 1.001 ? `translate(${ZOOM.tx}px, ${ZOOM.ty}px) scale(${ZOOM.s})` : '';
  $('#vMedia').classList.toggle('zoom', ZOOM.s > 1.001);
}
// the picture's edges never come further in than the edge of the screen
function zClamp() {
  const im = ZOOM.img, box = $('#vMedia');
  const mx = Math.max(0, (im.offsetWidth * ZOOM.s - box.clientWidth) / 2), my = Math.max(0, (im.offsetHeight * ZOOM.s - box.clientHeight) / 2);
  ZOOM.tx = Math.max(-mx, Math.min(mx, ZOOM.tx));
  ZOOM.ty = Math.max(-my, Math.min(my, ZOOM.ty));
}
// up to twice the picture's real size (at least 3x, at most 10x)
function zMax() { const im = ZOOM.img; return Math.min(10, Math.max(3, (im.naturalWidth || 0) / Math.max(1, im.offsetWidth) * 2)); }
// zoom to scale s, keeping the point under (px, py) where it is
function zTo(s, px, py, anim) {
  const im = ZOOM.img; if (!im) return;
  s = Math.max(1, Math.min(zMax(), s));
  const r = $('#vMedia').getBoundingClientRect(), cx = r.left + r.width / 2, cy = r.top + r.height / 2;
  const k = s / ZOOM.s;
  ZOOM.tx = (px - cx) - k * (px - cx - ZOOM.tx);
  ZOOM.ty = (py - cy) - k * (py - cy - ZOOM.ty);
  ZOOM.s = s;
  if (s <= 1.001) { ZOOM.s = 1; ZOOM.tx = 0; ZOOM.ty = 0; }
  zClamp(); zApply(anim);
}
function zReset(anim) { ZOOM.s = 1; ZOOM.tx = 0; ZOOM.ty = 0; zApply(anim); }
function zKey(f) { const r = $('#vMedia').getBoundingClientRect(); zTo(ZOOM.s * f, r.left + r.width / 2, r.top + r.height / 2, true); }
function zDown(e) {
  if (e.pointerType === 'mouse' && e.button !== 0) return;
  e.preventDefault();
  try { ZOOM.img.setPointerCapture(e.pointerId); } catch { }
  ZOOM.ptrs.set(e.pointerId, { x: e.clientX, y: e.clientY });
  if (ZOOM.ptrs.size === 1) {
    ZOOM.start = { x: e.clientX, y: e.clientY, tx: ZOOM.tx, ty: ZOOM.ty };
    ZOOM.moved = false; ZOOM.pinched = false;
  } else if (ZOOM.ptrs.size === 2) {
    const [a, b] = [...ZOOM.ptrs.values()];
    ZOOM.pinch = { d: Math.hypot(a.x - b.x, a.y - b.y) || 1, s: ZOOM.s, mx: (a.x + b.x) / 2, my: (a.y + b.y) / 2 };
    ZOOM.pinched = true; ZOOM.moved = true;
  }
}
function zMove(e) {
  const p = ZOOM.ptrs.get(e.pointerId); if (!p || !ZOOM.img) return;
  p.x = e.clientX; p.y = e.clientY;
  if (ZOOM.ptrs.size >= 2 && ZOOM.pinch) {
    const [a, b] = [...ZOOM.ptrs.values()];
    const dist = Math.hypot(a.x - b.x, a.y - b.y) || 1, mx = (a.x + b.x) / 2, my = (a.y + b.y) / 2;
    ZOOM.tx += mx - ZOOM.pinch.mx; ZOOM.ty += my - ZOOM.pinch.my;        // two fingers moving together move the picture
    ZOOM.pinch.mx = mx; ZOOM.pinch.my = my;
    zTo(ZOOM.pinch.s * dist / ZOOM.pinch.d, mx, my, false);
    return;
  }
  const st = ZOOM.start; if (!st) return;
  const dx = e.clientX - st.x, dy = e.clientY - st.y;
  if (!ZOOM.moved && Math.hypot(dx, dy) > 6) ZOOM.moved = true;
  if (ZOOM.moved && ZOOM.s > 1.001) {
    ZOOM.tx = st.tx + dx; ZOOM.ty = st.ty + dy;
    zClamp(); zApply(false);
    ZOOM.img.classList.add('grabbing');
  }
}
function zUp(e) {
  if (!ZOOM.ptrs.has(e.pointerId)) return;
  ZOOM.ptrs.delete(e.pointerId);
  if (ZOOM.img) ZOOM.img.classList.remove('grabbing');
  if (ZOOM.ptrs.size === 1) {                    // one finger lifted after a pinch: the other one goes on moving the picture
    const [p] = [...ZOOM.ptrs.values()];
    ZOOM.start = { x: p.x, y: p.y, tx: ZOOM.tx, ty: ZOOM.ty }; ZOOM.pinch = null;
    return;
  }
  if (ZOOM.ptrs.size) return;
  ZOOM.pinch = null;
  const st = ZOOM.start; ZOOM.start = null;
  ZOOM.justMoved = Date.now();
  if (e.type === 'pointercancel' || ZOOM.pinched || ZOOM.moved || !st || !ZOOM.img) return;
  // a tap or a click on the picture
  if (ZOOM.s > 1.001) { ZOOM.lastTap = 0; zReset(true); return; }
  if (e.pointerType === 'mouse') {
    const im = ZOOM.img;
    zTo(Math.min(zMax(), Math.max(2.5, (im.naturalWidth || 0) / Math.max(1, im.offsetWidth))), e.clientX, e.clientY, true);
    return;
  }
  if (Date.now() - ZOOM.lastTap < 320) { ZOOM.lastTap = 0; zTo(2.5, e.clientX, e.clientY, true); }
  else ZOOM.lastTap = Date.now();
}
function zWheel(e) {
  // not zoomed: the wheel goes to the next / previous picture (Ctrl+wheel zooms in)
  if (ZOOM.s <= 1.001 && !e.ctrlKey) return;
  e.preventDefault(); e.stopPropagation();
  const dy = e.deltaMode === 1 ? e.deltaY * 33 : e.deltaY;
  zTo(ZOOM.s * Math.pow(1.0018, -dy), e.clientX, e.clientY, false);
}
window.addEventListener('resize', () => { if (ZOOM.img && ZOOM.s > 1.001) { zClamp(); zApply(false); } });

// ------------------------------------------------------------------ the search box: in the sidebar above the tags (like on a booru site)
// on wider screens; on phones and narrow windows it stays across the top, where there is room for it
const SEARCH_PLACEHOLDER = $('#search').placeholder;
const WIDE = matchMedia('(min-width: 821px)');
function placeSearch() {
  const wrap = $('.search-wrap'), side = $('#sideSearch'); if (!wrap || !side) return;
  if (WIDE.matches && wrap.parentElement !== side) { side.appendChild(wrap); $('#search').placeholder = 'Search tags…'; }
  else if (!WIDE.matches && wrap.parentElement === side) { $('#topbar').insertBefore(wrap, $('#topbar .top-tools')); $('#search').placeholder = SEARCH_PLACEHOLDER; }
}
placeSearch();
WIDE.addEventListener('change', placeSearch);


// ------------------------------------------------------------------ thumbnails the PC can't make (an encrypted video, a WebP picture without
// Windows' help): the page draws one from the picture or from a video frame, and BooruWare saves it (encrypted when encryption is on)
const CT = { busy: 0, queue: [], tried: new Set() };
function clientThumb(img) {
  const tile = img.closest('.tile'); if (!tile) return;
  const it = S.items[S.results[+tile.dataset.n]]; if (!it || CT.tried.has(it.k)) return;
  CT.tried.add(it.k);
  CT.queue.push({ it, img });
  ctNext();
}
async function ctNext() {
  if (CT.busy >= 2 || !CT.queue.length) return;
  const { it, img } = CT.queue.shift();
  CT.busy++;
  try {
    if (img.isConnected) {
      const canvas = await grabFrame(it);
      if (canvas) {
        const data = canvas.toDataURL('image/jpeg', 0.84).split(',')[1];
        const r = await api.post('/api/thumbput', { k: it.k, data });
        if (r.ok && img.isConnected) img.src = thumbUrl(it) + '&v=' + Date.now();
      }
    }
  } catch { }
  CT.busy--;
  ctNext();
}
function grabFrame(it) {
  return new Promise(res => {
    let done = false, el;
    const finish = c => { if (done) return; done = true; clearTimeout(t); if (el && el.tagName === 'VIDEO') { el.removeAttribute('src'); el.load(); } res(c); };
    const draw = (w, h) => {
      if (!w || !h) return finish(null);
      const k = Math.min(1, 400 / Math.max(w, h));
      const c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(w * k)); c.height = Math.max(1, Math.round(h * k));
      const g = c.getContext('2d');
      g.fillStyle = '#1d1e26'; g.fillRect(0, 0, c.width, c.height);
      try { g.drawImage(el, 0, 0, c.width, c.height); finish(c); } catch { finish(null); }
    };
    const t = setTimeout(() => finish(null), 20000);
    if (it.type === 'video') {
      el = document.createElement('video');
      el.muted = true; el.preload = 'auto'; el.playsInline = true;
      el.onloadedmetadata = () => { try { el.currentTime = Math.min(1, (el.duration || 2) / 3); } catch { finish(null); } };
      el.onseeked = () => draw(el.videoWidth, el.videoHeight);
      el.onerror = () => finish(null);
      el.src = fileUrl(it);
    } else {
      el = new Image();
      el.onload = () => draw(el.naturalWidth, el.naturalHeight);
      el.onerror = () => finish(null);
      el.src = fileUrl(it);
    }
  });
}


// ------------------------------------------------------------------ closing the window (asked by the PC window, shown here so it uses your theme)
window.bwAskClose = function (share, running) {
  const send = v => { try { chrome.webview.postMessage(v); } catch { } };
  const m = modal(`<div class="close-ask"><h2>Close BooruWare?</h2>
    <p>Keep it running in the tray (by the clock) so phones and other devices can still use it, or exit BooruWare completely.${share ? ' Phone access is on right now.' : ''}</p>
    ${running ? '<p class="warn">A download is still running. Exiting stops it after the current file.</p>' : ''}
    <label class="check"><input type="checkbox" id="caRem"> Remember my choice (change it later: right-click the tray icon)</label>
    <div class="actions"><button class="btn" id="caNo">Cancel</button><button class="btn" id="caExit">Exit BooruWare</button><button class="btn primary" id="caTray">Keep running in tray</button></div></div>`);
  const back = $('#modalBack'); back.style.zIndex = '450';        // above a running Goon Controller session too
  const pick = v => { const r = $('#caRem', m).checked; modalCancel = null; closeModal(); back.style.zIndex = ''; send('close:' + v + (r ? ':remember' : '')); };
  modalCancel = () => { back.style.zIndex = ''; };
  $('#caTray', m).onclick = () => pick('tray');
  $('#caExit', m).onclick = () => pick('exit');
  $('#caNo', m).onclick = () => closeModal();
  m.onkeydown = e => { if (e.key === 'Escape') { e.stopPropagation(); closeModal(); } };
  $('#caTray', m).focus();
};
