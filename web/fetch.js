/* BooruWare - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
   The Download page (PC only): get posts from booru sites into the library, with all their tags.
   Also the "Site accounts" settings page. Phones never see any of this, and the engine refuses
   these requests from anything but the PC itself. */

const FS = {
  info: null, set: null, saveT: 0, countT: 0, countKey: '', countCache: new Map(),
  tagInfo: new Map(), tiQueue: [], tiBusy: false, acCache: new Map(),
  backHash: '', siteCount: null, exact: null, exactSeq: 0, exactT: 0, since: 0, pollT: 0, pollSeq: 0, wasRunning: false, last: null, importFiles: [], importText: '',
};
function FETCHER_VERSION() { return (FS.info && FS.info.fetcherVersion) || '2.10'; }
const fsite = () => (FS.info.sites.find(s => s.key === FS.set.site) || FS.info.sites[0]);
const toks = key => String(FS.set[key] || '').split(/\s+/).filter(Boolean);
const bare = t => t.replace(/^[-~]+/, '');
const isMeta = t => /[:*]/.test(t);

async function loadFetchInfo() {
  FS.info = await api.get('/api/fetch/info');
  FS.set = FS.info.settings;
}
function saveFetch(now) {
  clearTimeout(FS.saveT);
  const go = () => api.post('/api/fetch/settings', FS.set).catch(() => toast('Could not save the download options'));
  if (now) return go();
  FS.saveT = setTimeout(go, 400);
}

// ------------------------------------------------------------------ show / hide
function showFetch() {
  if (!S.local) return;
  if (!document.body.classList.contains('fv') && location.hash !== '#fetch') FS.backHash = location.hash;
  document.body.classList.add('fv', 'app-fetcher');
  renderAppSwitch();
  $('#fetchView').classList.remove('hidden');
  $$('.nav-item').forEach(a => a.classList.toggle('on', a.dataset.scope === 'fetch'));
  try { clearSelection(true); closeViewer(); } catch { }
  document.body.classList.remove('drawer');
  renderFetch();
}
function hideFetch() {
  if (!document.body.classList.contains('fv')) return;
  document.body.classList.remove('fv', 'app-fetcher');
  $('#fetchView').classList.add('hidden');
  hideFxAc();
  renderAppSwitch();
}

// ------------------------------------------------------------------ the program switcher at the top of the sidebar
// Every part of BooruWare is one entry here; more can be added later (each brings its own sidebar and page).
const APPS = [
  { id: 'browser', name: 'Browser', icon: '<svg viewBox="0 0 24 24"><rect x="3" y="3" width="8" height="8" rx="2"/><rect x="13" y="3" width="8" height="8" rx="2"/><rect x="3" y="13" width="8" height="8" rx="2"/><rect x="13" y="13" width="8" height="8" rx="2"/></svg>',
    open: () => { const h = FS.backHash && FS.backHash !== '#fetch' ? FS.backHash : '#s=all'; if (location.hash === h) applyHash(); else location.hash = h; } },
  { id: 'fetcher', name: 'Fetcher', localOnly: true, icon: '<svg viewBox="0 0 24 24"><path d="M12 4v11M7 10.5l5 5 5-5M5 19.5h14"/></svg>',
    open: () => { location.hash = '#fetch'; } },
];
function currentApp() { return document.body.classList.contains('app-fetcher') ? 'fetcher' : 'browser'; }
function renderAppSwitch() {
  const el = $('#appSwitch'); if (!el) return;
  const apps = APPS.filter(a => S.local || !a.localOnly);
  el.classList.toggle('hidden', apps.length < 2);
  const cur = currentApp(), st = FS.last, busy = st && st.running;
  el.innerHTML = apps.map(a => `<button data-app="${a.id}" class="${a.id === cur ? 'on' : ''}" title="${esc(a.name)}">${a.icon}<span>${esc(a.name)}</span>${a.id === 'fetcher' && busy ? `<em class="app-badge">${st.kind === 'download' ? '↓' + fmt(st.downloaded) : '…'}</em>` : ''}</button>`).join('');
  $$('button', el).forEach(b => b.onclick = () => { const a = APPS.find(x => x.id === b.dataset.app); if (a && a.id !== currentApp()) a.open(); });
  if (cur === 'fetcher' && !$('#fetchSide .fs-list')) renderFetchSide();
}
function fsJobHtml(st) {
  const run = st && st.running;
  if (!run) return st && st.summary ? `<span>Last: ${esc(st.summary)}</span>` : '';
  const goal = st.kind !== 'download' ? 0 : st.expected > 0 ? st.expected : st.max > 0 && st.max < 1e9 ? st.max : 0;
  const limited = goal > 0;
  return `<b>${st.kind === 'repair' ? 'Repairing tags' : st.kind === 'estimate' ? 'Estimating' : 'Downloading'}</b><span>${esc(st.status || '')}</span>`
    + `<div class="fx-bar on ${limited ? '' : 'busy'}"><i style="width:${limited ? Math.min(100, st.downloaded / goal * 100).toFixed(1) : 0}%"></i></div>`;
}
function updateFetchSideJob() {
  const j = $('#fetchSide .fs-job'); if (!j) return;
  j.classList.toggle('run', !!(FS.last && FS.last.running));
  j.innerHTML = fsJobHtml(FS.last);
}

// the Fetcher's own sidebar: sites with their account state, collection folders and the running job
function renderFetchSide() {
  const side = $('#fetchSide'); if (!side) return;
  if (!FS.info) { side.innerHTML = ''; return; }
  const st = FS.last, run = st && st.running;
  const ri = FS.info.roots.length > 1 ? (+FS.set.root || 0) : 0;
  const folders = FS.info.folders[ri] || [];
  side.innerHTML = `
    <nav class="lib-nav">
      <a class="nav-item on" data-fs="page"><svg viewBox="0 0 24 24"><path d="M12 4v11M7 10.5l5 5 5-5M5 19.5h14"/></svg><span>Download</span></a>
      <a class="nav-item" data-fs="accounts"><svg viewBox="0 0 24 24"><circle cx="8" cy="15" r="4"/><path d="M11 12l8-8M16 7l3 3M14 9l2 2"/></svg><span>Site accounts</span></a>
    </nav>
    <div class="side-section fs-folders"><div class="side-head"><span>Save into</span><button class="icon-btn small" data-fs="newfolder" title="New folder">＋</button></div>
      <ul class="fs-list">
        <li class="fs-row ${!FS.set.folder ? 'on' : ''}" data-folder=""><svg viewBox="0 0 24 24"><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h4l2 2h9A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z"/></svg><span>Main downloads folder</span></li>
        ${folders.map(f => `<li class="fs-row ${f === FS.set.folder ? 'on' : ''}" data-folder="${esc(f)}"><svg viewBox="0 0 24 24"><path d="M3 6.5A1.5 1.5 0 0 1 4.5 5h4l2 2h9A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z"/></svg><span>${esc(f)}</span></li>`).join('')}
      </ul></div>
    <div class="fs-job ${run ? 'run' : ''}">${fsJobHtml(st)}</div>`;
  $$('[data-fs]', side).forEach(b => b.onclick = e => {
    e.preventDefault();
    if (b.dataset.fs === 'accounts') openSettings('accounts');
    else if (b.dataset.fs === 'newfolder') newFolder();
    else $('#main').scrollTo({ top: 0, behavior: 'smooth' });
  });
  $$('[data-folder]', side).forEach(li => li.onclick = () => {
    FS.set.folder = li.dataset.folder; saveFetch(); drawFolders(); renderFetchSide(); requestCount();
  });
}

// ------------------------------------------------------------------ the page
async function renderFetch() {
  const v = $('#fetchView');
  if (!FS.info) v.innerHTML = '<div class="set-loading">Loading…</div>';
  try { await loadFetchInfo(); }
  catch (e) { v.innerHTML = '<div class="fx"><p>The Download page could not load. Restart BooruWare and try again.</p></div>'; return; }
  const st = FS.set, info = FS.info;
  const siteOpts = info.sites.map(s => `<option value="${s.key}" ${s.key === st.site ? 'selected' : ''}>${esc(s.name)}</option>`).join('');
  const rootOpts = info.roots.map((r, i) => `<option value="${i}" ${String(i) === String(st.root || 0) ? 'selected' : ''}>${esc(r)}</option>`).join('');
  const chk = (k, label, title) => `<label class="check" ${title ? `title="${esc(title)}"` : ''}><input type="checkbox" data-k="${k}" ${st[k] ? 'checked' : ''}> ${label}</label>`;
  v.innerHTML = `<div class="fx">
    <div class="fx-head">
      <div><h1>Download</h1><p>Get pictures, GIFs and videos from booru sites into your library, with all their tags.</p></div>
      <div class="fx-count" id="fxCount"></div>
    </div>

    <div class="fx-card">
      <div class="fx-row"><label>Site</label><select id="fxSite">${siteOpts}</select><span id="fxAcct" class="fx-acct"></span></div>
      <div class="fx-row"><label>Get</label>
        <div class="seg" id="fxMode"><button data-m="search">Tag search</button><button data-m="favorites">My favorites</button><button data-m="import">Saved pages / links</button><button data-m="share">Shared folder</button></div></div>
      <div id="fxTagsBlock">
        <div class="fx-row top"><label>Tags</label><div class="chipbox" id="fxInc" data-key="include"></div></div>
        <div class="fx-row top"><label>Leave out</label><div class="chipbox" id="fxExc" data-key="exclude"></div></div>
      </div>
      <div id="fxShareBlock" class="hidden">
        <div class="fx-row top"><label>Shared folder</label><div style="flex:1">
          <div class="fx-btns"><button class="btn" id="fxShareLoad">Load shared folder…</button><button class="btn ghost hidden" id="fxShareClear">Clear</button></div>
          <div id="fxShareInfo" class="fx-files"></div>
          <input type="file" id="fxShareIn" accept=".bwlist,.txt" class="hidden">
        </div></div>
      </div>
      <div id="fxImportBlock" class="hidden">
        <div class="fx-row top"><label>Files</label><div style="flex:1">
          <div class="fx-btns"><button class="btn" id="fxLoad">Load files…</button><button class="btn" id="fxHelper">Copy browser helper</button><button class="btn ghost hidden" id="fxClearFiles">Clear</button></div>
          <div id="fxFiles" class="fx-files"></div>
          <input type="file" id="fxFileIn" multiple accept=".txt,.html,.htm,.mhtml,.json" class="hidden">
        </div></div>
      </div>
      <p class="fx-hint" id="fxHint"></p>
    </div>

    <div class="fx-cols">
      <div class="fx-card">
        <div class="fx-sub">Filters</div>
        <div class="fx-checks">${chk('safe', 'Safe')}${chk('questionable', 'Questionable')}${chk('explicit', 'Explicit')}</div>
        <div class="fx-checks">${chk('images', 'Images')}${chk('gifs', 'GIFs')}${chk('videos', 'Videos')}</div>
        <div class="fx-row"><label>How many</label><input type="number" id="fxMax" min="0" step="10" value="${+st.maxFiles || 0}"><span class="fx-note">0 = everything</span></div>
        <div class="fx-row"><label>Quality</label><select id="fxQuality"><option value="original">Original files</option><option value="sample">Smaller versions (pictures only)</option></select></div>
      </div>
      <div class="fx-card">
        <div class="fx-sub">Save into</div>
        <div class="fx-row"><label>Downloads</label>${info.roots.length > 1 ? `<select id="fxRoot">${rootOpts}</select>` : `<span class="fx-path" title="${esc(info.roots[0])}">${esc(info.roots[0])}</span>`}</div>
        <div class="fx-row"><label>Folder</label><select id="fxFolder"></select><button class="btn" id="fxNewFolder" title="New collection folder">＋ New</button></div>
        <p class="fx-note">${info.usingDefaultRoot ? 'Downloads go into the <b>Downloads</b> folder next to BooruWare. To use another place, add it in <a href="#" id="fxLib">Settings › Library</a>.' : 'Make a folder per artist, character or theme. The same post can be in several folders. More download places: <a href="#" id="fxLib">Settings › Library</a>.'}</p>
      </div>
    </div>

    <div class="fx-actions">
      <button class="btn pv-btn" id="fxPreview" title="See what this search would download, and untick what you don't want"><svg viewBox="0 0 24 24"><path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z"/><circle cx="12" cy="12" r="3"/></svg>Preview</button>
      <button class="big-btn" id="fxStart">Download</button>
      <button class="btn" id="fxEstimate" title="How many new files, and how much space, without downloading">Estimate size</button>
      <button class="btn" id="fxRepair" title="Fill in missing tags and tag types for files you already have">Repair tags</button>
      <span style="flex:1"></span>
      <button class="btn danger" id="fxStop" disabled>Stop</button>
    </div>

    <div class="fx-card fx-pv hidden" id="fxPv"></div>

    <div class="fx-card fx-progress" id="fxProgress">
      <div class="fx-status"><span id="fxStatus">Ready.</span><span id="fxEst" class="fx-est"></span></div>
      <div class="fx-bar" id="fxBar"><i></i></div>
      <div class="fx-nums" id="fxNums"></div>
      <div class="fx-log" id="fxLog"></div>
    </div>

    <details class="fx-card fx-opts" id="fxOpts">
      <summary>Options and blacklist</summary>
      <div class="fx-row"><label>Wait between downloads</label><input type="number" id="fxDelay" min="0.2" max="30" step="0.1" value="${st.delay}"><span class="fx-note">seconds - raise it if a site says “too fast (429)”</span></div>
      <div class="fx-row"><label>Files at once</label><input type="number" id="fxParallel" min="1" max="8" value="${st.parallel || 3}"><span class="fx-note">downloads running side by side (2-4 is fast and still kind to the sites)</span></div>
      <div class="fx-row"><label>Danbooru tags at once</label><input type="number" id="fxDanLimit" min="1" max="50" value="${st.danbooruLimit}"><span class="fx-note">set by itself when you test your Danbooru account (Gold: 6, Platinum: 12)</span></div>
      ${chk('skipKnown', 'Skip pictures already in the folder (also when they came from another site)')}
      ${chk('checkTags', 'Check tags first: follow renamed tags and warn about tags without posts')}
      ${chk('sidecar', 'Also save a .txt file with the tags next to every download (in “image tags”)')}
      <div class="fx-sub" style="margin-top:14px">Blacklist - never download posts with these tags</div>
      <div class="fx-row top"><label>All sites</label><textarea id="fxBlAll" rows="2" spellcheck="false" placeholder="tags separated by spaces, * works as a wildcard">${esc(st.blacklistAll || '')}</textarea></div>
      <div class="fx-row top"><label id="fxBlSiteLabel">This site</label><textarea id="fxBlSite" rows="2" spellcheck="false"></textarea></div>
      <p class="fx-note">Content involving minors is always filtered out on every site. That can't be turned off.</p>
    </details>
  </div>`;

  // site and mode
  $('#fxSite').onchange = e => { FS.set.site = e.target.value; saveFetch(); siteChanged(); renderFetchSide(); };
  $$('#fxMode button').forEach(b => b.onclick = () => { FS.set.mode = b.dataset.m; saveFetch(); modeChanged(); if (PV.id) closePreview(); });
  // filters
  $$('#fetchView input[type=checkbox][data-k]').forEach(c => c.onchange = () => { FS.set[c.dataset.k] = c.checked; saveFetch(); if (PV.id && !['skipKnown', 'checkTags', 'sidecar'].includes(c.dataset.k)) closePreview(); requestCount(); });
  $('#fxMax').onchange = e => { FS.set.maxFiles = Math.max(0, Math.round(+e.target.value || 0)); e.target.value = FS.set.maxFiles; saveFetch(); drawCount(); };
  $('#fxQuality').value = st.quality || 'original';
  $('#fxQuality').onchange = e => { FS.set.quality = e.target.value; saveFetch(); };
  // where
  if ($('#fxRoot')) $('#fxRoot').onchange = e => { FS.set.root = e.target.value; FS.set.folder = ''; saveFetch(); drawFolders(); requestCount(); };
  $('#fxFolder').onchange = async e => {
    if (e.target.value === '\u0001new') { e.target.value = FS.set.folder || ''; newFolder(); return; }
    FS.set.folder = e.target.value; saveFetch(); renderFetchSide(); requestCount();
  };
  $('#fxNewFolder').onclick = newFolder;
  $('#fxLib').onclick = ev => { ev.preventDefault(); openSettings('library'); };
  // options
  $('#fxDelay').onchange = e => { FS.set.delay = Math.min(30, Math.max(0.2, +e.target.value || 0.5)); e.target.value = FS.set.delay; saveFetch(); };
  $('#fxParallel').onchange = e => { FS.set.parallel = Math.min(8, Math.max(1, Math.round(+e.target.value || 3))); e.target.value = FS.set.parallel; saveFetch(); };
  $('#fxDanLimit').onchange = e => { FS.set.danbooruLimit = Math.min(50, Math.max(1, Math.round(+e.target.value || 2))); e.target.value = FS.set.danbooruLimit; saveFetch(); requestCount(); };
  $('#fxBlAll').oninput = e => { FS.set.blacklistAll = e.target.value.trim(); saveFetch(); requestCount(); };
  $('#fxBlSite').oninput = e => { FS.set.blacklist = FS.set.blacklist || {}; FS.set.blacklist[FS.set.site] = e.target.value.trim(); saveFetch(); requestCount(); };
  // import files
  $('#fxLoad').onclick = () => $('#fxFileIn').click();
  $('#fxFileIn').onchange = e => loadImportFiles(Array.from(e.target.files || []));
  $('#fxClearFiles').onclick = () => { FS.importFiles = []; FS.importText = ''; drawImportFiles(); };
  $('#fxHelper').onclick = copyHelper;
  $('#fxShareLoad').onclick = () => $('#fxShareIn').click();
  $('#fxShareIn').onchange = e => { loadShareFile((e.target.files || [])[0]); e.target.value = ''; $('#fxShareClear').classList.remove('hidden'); };
  $('#fxShareClear').onclick = () => { FS.share = null; drawShareBlock(); drawCount(); $('#fxShareClear').classList.add('hidden'); };
  // actions
  $('#fxStart').onclick = () => FS.set.mode === 'share' ? startShare() : startFetch(false);
  $('#fxPreview').onclick = startPreview;
  $('#fxEstimate').onclick = () => startFetch(true);
  $('#fxRepair').onclick = startRepair;
  $('#fxStop').onclick = () => api.post('/api/fetch/stop').catch(() => { });

  chipBox($('#fxInc'));
  chipBox($('#fxExc'));
  drawFolders();
  drawImportFiles();
  siteChanged(true);
  modeChanged(true);
  drawProgress(FS.last);
  renderFetchSide();
  // coming back to the page: the open preview is still there
  if (PV.id && PV.items.length) {
    $('#fxPv').classList.remove('hidden');
    drawPreviewShell();
    $('#pvGrid').innerHTML = PV.items.map(tileHtml).join('');
    drawPvStats();
  }
  $('#fxLog').innerHTML = '';
  FS.since = 0;              // show the whole log of the current / last job again
  pollFetch();
}

function drawFolders() {
  const sel = $('#fxFolder'); if (!sel) return;
  const ri = FS.info.roots.length > 1 ? (+FS.set.root || 0) : 0;
  const list = FS.info.folders[ri] || [];
  if (FS.set.folder && !list.includes(FS.set.folder)) FS.set.folder = '';
  sel.innerHTML = `<option value="">(the main downloads folder)</option>` + list.map(f => `<option ${f === FS.set.folder ? 'selected' : ''}>${esc(f)}</option>`).join('')
    + `<option value="\u0001new">＋ New folder…</option>`;
  sel.value = FS.set.folder || '';
}
async function newFolder() {
  const name = await promptModal('New folder', '', 'e.g. an artist, a character or a theme');
  if (!name) return;
  const ri = FS.info.roots.length > 1 ? (+FS.set.root || 0) : 0;
  try {
    const r = await api.post('/api/fetch/newfolder', { root: ri, name });
    if (!r.ok) { toast(r.error || 'Could not make the folder'); return; }
    FS.info.folders[ri] = r.folders; FS.set.folder = name; saveFetch(); drawFolders(); renderFetchSide();
  } catch { toast('Could not make the folder'); }
}

function siteChanged(first) {
  if (!first && PV.id) closePreview();
  const s = fsite(), acct = FS.info.accounts[s.key] || {};
  const need = s.key === 'gelbooru' || s.key === 'rule34';
  const a = $('#fxAcct');
  if (acct.user && (acct.hasKey || !need)) a.innerHTML = `<span class="ok">● ${esc(acct.user)}</span>`;
  else if (need) a.innerHTML = `<a href="#" class="warn">● needs an API key - set up</a>`;
  else a.innerHTML = `<a href="#" class="dim">no account (optional)</a>`;
  const link = $('a', a); if (link) link.onclick = ev => { ev.preventDefault(); openSettings('accounts'); };
  $('#fxBlSiteLabel').textContent = s.name + ' only';
  $('#fxBlSite').value = (FS.set.blacklist || {})[s.key] || '';
  if (!first) { redrawChips(); modeChanged(true); }
  requestTagInfo();
  requestCount();
}
function modeChanged(quiet) {
  const s = fsite(), m = FS.set.mode, acct = FS.info.accounts[s.key] || {};
  $$('#fxMode button').forEach(b => b.classList.toggle('on', b.dataset.m === m));
  $('#fxTagsBlock').classList.toggle('hidden', m === 'import' || m === 'share');
  $('#fxImportBlock').classList.toggle('hidden', m !== 'import');
  $('#fxShareBlock').classList.toggle('hidden', m !== 'share');
  // a shared folder brings its own site(s) and folder: those settings and the extra buttons don't apply
  ['#fxPreview', '#fxEstimate', '#fxRepair'].forEach(id => $(id) && $(id).classList.toggle('hidden', m === 'share'));
  if ($('#fxSite')) $('#fxSite').closest('.fx-row').classList.toggle('dim-row', m === 'share');
  drawShareBlock();
  const gel = s.kind.startsWith('gelbooru');
  let hint = '';
  if (m === 'search') hint = s.suggest ? 'Type a tag and press <kbd>Enter</kbd>. Suggestions show up while you type; the colour shows the tag type. Paste several tags at once separated by spaces.'
    : `${esc(s.name)} has no tag suggestions; type exact tag names and press <kbd>Enter</kbd>. It has no API, so it's slower: every post page is opened.`;
  else if (m === 'favorites') {
    if (!acct.user) hint = `<b>Put your ${esc(s.name)} ${esc(s.idLabel.toLowerCase())} in <a href="#" class="fxAccLink">Site accounts</a> first.</b>`;
    else if (gel && (s.key === 'rule34' || s.key === 'gelbooru')) hint = `${esc(s.name)} often blocks programs from reading favorites pages. If it fails, use <b>Saved pages / links</b> with the browser helper.`;
    else hint = `Gets the favorites of <b>${esc(acct.user)}</b>.` + (gel ? '' : ' Tags you add here narrow them down.');
    if (gel) $('#fxTagsBlock').classList.add('hidden');
  }
  else if (m === 'share') hint = `Load a <b>.bwlist</b> file a friend made with <b>right-click a folder › Share folder…</b>. Its posts are downloaded into a new folder with the same name, and BooruWare puts them in a folder of that name in the Browser too (with its subfolders). Posts you already have are just added to the folder. Every rating and file type is downloaded; your blacklist and the safety filter still apply.`;
  else hint = `For favorites a site won't show to programs (Rule34, Gelbooru): press <b>Copy browser helper</b>, open your favorites page on ${esc(s.name)} in your browser, press <kbd>F12</kbd> › <b>Console</b>, paste and press <kbd>Enter</kbd> (Chrome and Edge may ask you to type <i>allow pasting</i> first). It saves a .txt list to your Downloads folder - load it here with <b>Load files…</b>. Saved web pages and lists of post links work too.`;
  $('#fxHint').innerHTML = hint;
  const al = $('.fxAccLink'); if (al) al.onclick = ev => { ev.preventDefault(); openSettings('accounts'); };
  requestCount();
}

// ------------------------------------------------------------------ tag boxes ("chips")
function tagClass(tag) {
  const site = FS.set.site, b = bare(tag);
  if (isMeta(b)) return 'meta-tok';
  const ti = FS.tagInfo.get(site + '|' + b.toLowerCase());
  let ty = ti && ti.type ? normType(ti.type, site) : '';
  if (!ty) { const m = S.siteTypes.get(site); ty = (m && m.get(b.toLowerCase())) || ''; }
  let c = ty ? 'tt-' + ty : '';
  if (ti && ti.found === false) c += ' nf';
  return c;
}
function chipTitle(tag) {
  const site = FS.set.site, b = bare(tag);
  const ti = FS.tagInfo.get(site + '|' + b.toLowerCase());
  if (isMeta(b)) return 'Search option, sent to the site as it is';
  if (ti && ti.found === false) return `${fsite().name} has no tag called “${b}”. Check the spelling. Double-click to edit.`;
  if (ti && ti.real && ti.real.toLowerCase() !== b.toLowerCase()) return `${fsite().name} calls this “${ti.real}”. Double-click to edit.`;
  const ty = ti && ti.type ? normType(ti.type, site) : '';
  return (ty ? TYPE_LABEL[ty] || ty : 'Tag') + ' · double-click to edit';
}
function chipBox(box) {
  const key = box.dataset.key;
  box.innerHTML = `<span class="chips"></span><input type="text" class="chip-in" spellcheck="false" autocomplete="off" placeholder="${key === 'include' ? 'type a tag, press Enter' : 'tags to leave out'}">`;
  const inp = $('.chip-in', box);
  const setToks = list => { FS.set[key] = list.join(' '); saveFetch(); drawChips(box); requestTagInfo(); requestCount(); if (PV.id) closePreview(); };
  const add = raw => {
    let t = String(raw || '').trim();
    if (!t) return;
    let pre = (t.match(/^[-~]+/) || [''])[0];
    t = pre + t.slice(pre.length).trim().replace(/\s+/g, '_');
    if (key === 'exclude') t = bare(t);
    if (!bare(t)) return;
    const list = toks(key).filter(x => x.toLowerCase() !== t.toLowerCase());
    list.push(t);
    setToks(list);
  };
  box._add = add;
  box._commit = () => { if (inp.value.trim()) { add(inp.value); inp.value = ''; hideFxAc(); } };
  drawChips(box);
  box.onclick = e => {
    const x = e.target.closest('[data-x]');
    if (x) { const t = x.parentElement.dataset.t; setToks(toks(key).filter(y => y !== t)); return; }
    if (!e.target.closest('.tchip')) inp.focus();
  };
  box.ondblclick = e => {
    const c = e.target.closest('.tchip'); if (!c) return;
    const t = c.dataset.t;
    box._commit();
    setToks(toks(key).filter(y => y !== t));
    inp.value = t; inp.focus();
  };
  inp.addEventListener('keydown', e => {
    if (fxAcKeys(e, inp, box)) return;
    if (e.key === 'Enter' || e.key === ',') { e.preventDefault(); box._commit(); }
    else if (e.key === 'Backspace' && !inp.value) { const l = toks(key); if (l.length) { l.pop(); setToks(l); } }
  });
  inp.addEventListener('paste', e => {
    const text = (e.clipboardData || window.clipboardData).getData('text');
    const parts = text.split(/[\s,]+/).filter(Boolean);
    if (parts.length > 1) { e.preventDefault(); const list = toks(key); for (const p of parts) if (!list.some(x => x.toLowerCase() === p.toLowerCase())) list.push(key === 'exclude' ? bare(p) : p); setToks(list); }
  });
  inp.addEventListener('input', () => fxSuggest(inp, box));
  inp.addEventListener('blur', () => setTimeout(() => { if (document.activeElement !== inp) { box._commit(); hideFxAc(); } }, 180));
}
function drawChips(box) {
  const key = box.dataset.key;
  $('.chips', box).innerHTML = toks(key).map(t => `<span class="tchip ${t.startsWith('-') ? 'neg' : ''} ${tagClass(t)}" data-t="${esc(t)}" title="${esc(chipTitle(t))}">${esc(nice(t))}<button data-x title="Remove">✕</button></span>`).join('');
}
function redrawChips() { $$('#fetchView .chipbox').forEach(drawChips); }
function commitChipInputs() { $$('#fetchView .chipbox').forEach(b => b._commit && b._commit()); }

// what each typed tag is on the site (one question at a time, remembered)
function requestTagInfo() {
  const s = fsite(); if (!s || !s.suggest) return;
  for (const t of toks('include').concat(toks('exclude'))) {
    const b = bare(t); if (!b || isMeta(b)) continue;
    const k = s.key + '|' + b.toLowerCase();
    if (FS.tagInfo.has(k) || FS.tiQueue.some(q => q.k === k)) continue;
    FS.tiQueue.push({ k, site: s.key, tag: b });
  }
  runTagInfo();
}
async function runTagInfo() {
  if (FS.tiBusy) return;
  const job = FS.tiQueue.shift(); if (!job) return;
  FS.tiBusy = true;
  try {
    const r = await api.post('/api/fetch/taginfo', { site: job.site, tag: job.tag });
    if (r && r.ok) FS.tagInfo.set(job.k, { found: !!r.found, real: r.real || '', type: r.type || '' });
  } catch { }
  FS.tiBusy = false;
  if (document.body.classList.contains('fv')) redrawChips();
  runTagInfo();
}

// ------------------------------------------------------------------ suggestions while typing
let fxAc = null, fxAcT = 0, fxAcFor = '';
function fxAcBox() {
  if (!fxAc) { fxAc = document.createElement('div'); fxAc.className = 'ac ac-float hidden fx-ac'; document.body.appendChild(fxAc); }
  return fxAc;
}
function hideFxAc() { if (fxAc) { fxAc.classList.add('hidden'); fxAc._rows = []; fxAc._on = -1; } }
function fxSuggest(inp, box) {
  clearTimeout(fxAcT);
  const s = fsite();
  const raw = inp.value.trim();
  const pre = (raw.match(/^[-~]+/) || [''])[0];
  const word = raw.slice(pre.length).trim().replace(/\s+/g, '_');
  if (!s.suggest || word.length < 2 || isMeta(word)) { hideFxAc(); return; }
  const key = s.key + '|' + word.toLowerCase();
  fxAcFor = key;
  const show = rows => {
    if (fxAcFor !== key || document.activeElement !== inp) return;
    const ac = fxAcBox();
    if (!rows || !rows.length) { hideFxAc(); return; }
    ac._rows = rows.map(r => ({ t: pre + r.t, type: r.type ? normType(r.type, s.key) : '', n: r.n, ant: r.ant }));
    ac._on = -1; ac._inp = inp; ac._box = box;
    ac.innerHTML = ac._rows.map((r, i) => `<div class="ac-row" data-i="${i}"><span class="${r.type ? 'tt-' + r.type : ''}">${r.ant ? `<span class="fx-ant">${esc(nice(r.ant))} →</span> ` : ''}${esc(nice(r.t))}</span><span class="n">${r.n ? fmt(r.n) : ''}</span></div>`).join('');
    const b = box.getBoundingClientRect();
    Object.assign(ac.style, { left: b.left + 'px', top: (b.bottom + 4) + 'px', width: Math.max(280, Math.min(520, b.width)) + 'px' });
    ac.classList.remove('hidden');
    ac.onmousedown = e => { const row = e.target.closest('.ac-row'); if (row) { e.preventDefault(); fxAcAccept(+row.dataset.i); } };
  };
  if (FS.acCache.has(key)) { show(FS.acCache.get(key)); return; }
  fxAcT = setTimeout(async () => {
    try {
      const r = await api.get(`/api/fetch/suggest?site=${enc(s.key)}&q=${enc(word)}`);
      const rows = (r && r.rows) || [];
      FS.acCache.set(key, rows);
      for (const x of rows) if (x.type) { const k = s.key + '|' + String(x.t).toLowerCase(); if (!FS.tagInfo.has(k)) FS.tagInfo.set(k, { found: true, real: x.t, type: x.type }); }
      show(rows);
    } catch { }
  }, 260);
}
function fxAcAccept(i) {
  const ac = fxAc; if (!ac || !ac._rows || !ac._rows[i]) return;
  const r = ac._rows[i], inp = ac._inp, box = ac._box;
  inp.value = '';
  hideFxAc();
  box._add(r.t);
  inp.focus();
}
function fxAcKeys(e, inp) {
  const ac = fxAc;
  if (!ac || ac.classList.contains('hidden') || ac._inp !== inp || !ac._rows.length) return false;
  const move = d => { ac._on = (ac._on + d + ac._rows.length) % ac._rows.length; $$('.ac-row', ac).forEach((el, i) => el.classList.toggle('on', i === ac._on)); };
  if (e.key === 'ArrowDown') { e.preventDefault(); move(1); return true; }
  if (e.key === 'ArrowUp') { e.preventDefault(); move(-1); return true; }
  if (e.key === 'Tab' || (e.key === 'Enter' && ac._on >= 0)) { e.preventDefault(); fxAcAccept(ac._on < 0 ? 0 : ac._on); return true; }
  if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); hideFxAc(); return true; }
  return false;
}

// ------------------------------------------------------------------ how many posts match
function countQuery() {
  const s = fsite(), m = FS.set.mode;
  if (m === 'import' || m === 'share') return null;
  const inc = [], exc = [];
  for (const t of toks('include')) { if (t.startsWith('-') && t.length > 1) exc.push(t.slice(1)); else inc.push(t); }
  for (const t of toks('exclude')) exc.push(bare(t));
  const q = [];
  if (m === 'favorites') {
    const u = (FS.info.accounts[s.key] || {}).user;
    if (s.kind.startsWith('gelbooru') || !u) return null;
    q.push(s.kind === 'moebooru' ? 'vote:3:' + u : 'fav:' + u);
  }
  let partial = false;
  if (s.kind === 'danbooru') {
    const lim = +FS.set.danbooruLimit || 2;
    for (const t of inc) { if (q.length < lim) q.push(t); else partial = true; }
    for (const t of exc) { if (q.length < lim) q.push('-' + t); else partial = true; }
  } else { inc.forEach(t => q.push(t)); exc.forEach(t => q.push('-' + t)); }
  return { site: s.key, tags: q, partial };
}
// ------------------------------------------------------------------ the number at the top: how many files will really be downloaded
// 1) the site's own count of posts matching the tags (quick)
// 2) a quiet run through the results (no pictures) with all of BooruWare's own filters: what is skipped, what is
//    already in the folder, what you unticked - so the big number is what a download will actually get
const EXACT_MAX = 1000;      // posts read for the exact number; above that it says "at least"
function requestCount() {
  clearTimeout(FS.countT);
  const el = $('#fxCount'); if (!el) return;
  const cq = countQuery();
  FS.siteCount = null;
  if (cq) {
    const key = cq.site + '|' + cq.tags.join(' ');
    FS.countKey = key;
    if (FS.countCache.has(key)) FS.siteCount = Object.assign({ partial: cq.partial }, FS.countCache.get(key));
    else FS.countT = setTimeout(async () => {
      let r;
      try { r = await api.post('/api/fetch/count', { site: cq.site, tags: cq.tags }); } catch { r = { ok: false }; }
      if (r.ok) FS.countCache.set(key, r);
      if (FS.countKey === key) { FS.siteCount = Object.assign({ partial: cq.partial }, r); drawCount(); }
    }, 700);
  } else FS.countKey = '';
  requestExact();
  drawCount();
}
function exactKey() {
  const st = FS.set;
  return JSON.stringify([st.site, st.mode, st.include, st.exclude, st.root, st.folder, st.safe, st.questionable, st.explicit, st.images, st.gifs, st.videos,
    st.blacklistAll, (st.blacklist || {})[st.site], st.skipKnown, st.mode === 'import' ? FS.importText.length : 0]);
}
function requestExact() {
  clearTimeout(FS.exactT);
  const key = exactKey();
  if (FS.exact && FS.exact.key === key && !FS.exact.failed) { drawCount(); return; }
  const seq = ++FS.exactSeq;
  FS.exact = { key, loading: true, total: 0, done: false };
  if ((FS.set.mode === 'import' && !FS.importText.trim()) || FS.set.mode === 'share') { FS.exact = null; drawCount(); return; }
  FS.exactT = setTimeout(async () => {
    await saveFetch(true);
    if (seq !== FS.exactSeq) return;
    let r;
    try { r = await api.post('/api/fetch/preview/start', { count: true, importText: FS.set.mode === 'import' ? FS.importText : '' }); } catch { r = { ok: false }; }
    if (seq !== FS.exactSeq) return;
    if (!r.ok) { FS.exact = { key, failed: true, error: r.error || '' }; drawCount(); return; }
    FS.exact.id = r.id;
    while (seq === FS.exactSeq) {
      let m;
      try { m = await api.get(`/api/fetch/preview/more?id=${r.id}&items=0&from=${FS.exact.total}&n=400`); } catch { m = { ok: false }; }
      if (seq !== FS.exactSeq) return;
      if (!m.ok) { FS.exact.failed = true; FS.exact.loading = false; break; }
      Object.assign(FS.exact, { total: m.total, have: m.have, unticked: m.unticked, hidden: m.hidden || {}, done: m.done });
      if (m.done || m.total >= EXACT_MAX) { FS.exact.loading = false; drawCount(); break; }
      drawCount();
    }
  }, 1200);
}
// after unticking in the preview or a download: the counts of what is unticked / already there change
async function refreshExact() {
  const ex = FS.exact; if (!ex || !ex.id || ex.loading) return;
  let m; try { m = await api.get(`/api/fetch/preview/more?id=${ex.id}&items=0&from=0&n=10`); } catch { return; }
  if (!m.ok || FS.exact !== ex) { if (!m.ok) { FS.exact = null; requestExact(); } return; }
  Object.assign(ex, { have: m.have, unticked: m.unticked, total: m.total, hidden: m.hidden || {}, done: m.done });
  drawCount();
}
// what a download will get, from the exact count (null = not known yet)
function willDownload() {
  const ex = FS.exact;
  if (!ex || ex.failed || ex.total == null || (ex.loading && !ex.total)) return null;
  const fresh = Math.max(0, ex.total - (ex.have || 0) - (ex.unticked || 0));
  const max = +FS.set.maxFiles || 0;
  return { n: max > 0 ? Math.min(max, fresh) : fresh, fresh, capped: max > 0 && fresh > max, exact: ex.done, loading: ex.loading };
}
function drawCount() {
  const el = $('#fxCount'); if (!el) return;
  if (FS.set.mode === 'share') { el.innerHTML = shareCountHtml(); return; }
  const sc = FS.siteCount, ex = FS.exact, w = willDownload(), s = fsite();
  if (sc && sc.blocked) { el.innerHTML = '<span>A tag is on the safety block list</span>'; return; }
  const siteTxt = sc && sc.ok ? `${sc.partial ? 'up to ' : ''}${fmt(+sc.count || 0)}${sc.plus && !sc.partial ? '+' : ''} match on ${esc(s.name)}` : '';
  if (!w) {
    const big = sc && sc.ok ? `${fmt(+sc.count || 0)}${sc.plus ? '+' : ''}` : '…';
    el.innerHTML = `<b>${big}</b><span>${sc && sc.ok ? `post${+sc.count === 1 ? '' : 's'} match on ${esc(s.name)}` : 'counting…'}</span>`
      + `<small>${ex && ex.failed ? 'Couldn\'t work out how many are new' : FS.set.mode === 'import' && !FS.importText.trim() ? 'Load your files to see how many' : 'checking which ones are new…'}</small>`;
    return;
  }
  const hid = Object.values(ex.hidden || {}).reduce((a, n) => a + n, 0);
  const bits = [];
  if (siteTxt) bits.push(siteTxt);
  if (hid) bits.push(`${fmt(hid)} skipped by your filters`);
  if (ex.have) bits.push(`${fmt(ex.have)} already in this folder`);
  if (ex.unticked) bits.push(`${fmt(ex.unticked)} unticked`);
  const more = !w.exact;
  el.innerHTML = `<b>${more && !w.capped ? fmt(w.n) + '+' : fmt(w.n)}</b>`
    + `<span>${w.n === 1 ? 'file' : 'files'} will be downloaded${w.capped ? ` (“How many” is ${fmt(+FS.set.maxFiles)})` : ''}${w.loading ? ' · counting…' : ''}</span>`
    + `<small title="${esc(Object.entries(ex.hidden || {}).filter(([, n]) => n).map(([k, n]) => fmt(n) + ' ' + (HIDDEN_WHY[k] || k)).join(', '))}">${bits.join(' · ')}${w.capped ? ` · ${fmt(w.fresh)}${more ? '+' : ''} new in total` : ''}${more && !w.loading ? ` · counted the first ${fmt(ex.total)} posts` : ''}</small>`;
}
function knownCountText() {
  const w = willDownload();
  if (w && w.exact) return fmt(w.n);
  if (w) return 'at least ' + fmt(w.n);
  const cq = countQuery(); if (!cq) return '';
  const r = FS.countCache.get(cq.site + '|' + cq.tags.join(' '));
  if (!r || !r.ok) return '';
  return (cq.partial ? 'Up to ' : '') + fmt(+r.count || 0) + (r.plus ? '+' : '');
}

// ------------------------------------------------------------------ saved pages / link lists
async function loadImportFiles(files) {
  for (const f of files) {
    if (f.size > 60 * 1024 * 1024) { toast(f.name + ' is too big'); continue; }
    try { const t = await f.text(); FS.importFiles.push({ name: f.name, size: f.size, text: t }); } catch { toast('Could not read ' + f.name); }
  }
  $('#fxFileIn').value = '';
  drawImportFiles();
}
function drawImportFiles() {
  const el = $('#fxFiles'); if (!el) return;
  FS.importText = FS.importFiles.map(f => f.text).join('\n');
  el.innerHTML = FS.importFiles.length ? FS.importFiles.map(f => `<div class="fx-file">${esc(f.name)} <span>${fmt(Math.round(f.size / 1024))} KB</span></div>`).join('') : '<div class="fx-note">No files loaded yet.</div>';
  $('#fxClearFiles').classList.toggle('hidden', !FS.importFiles.length);
  requestCount();
}
async function copyHelper() {
  try {
    const js = await fetch('/fetch-helper.txt', { cache: 'no-store' }).then(r => r.text());
    await navigator.clipboard.writeText(js);
    toast('Browser helper copied - paste it in the Console on your favorites page');
  } catch { toast('Could not copy the helper'); }
}

// ------------------------------------------------------------------ start / stop / progress
function askModal(title, html, okLabel) {
  return new Promise(resolve => {
    const m = modal(`<h2>${esc(title)}</h2><div class="fx-ask">${html}</div><div class="actions"><button class="btn" id="aNo">Cancel</button><button class="btn primary" id="aOk">${esc(okLabel)}</button></div>`);
    modalCancel = () => resolve(false);
    $('#aOk', m).onclick = () => { modalCancel = null; closeModal(); resolve(true); };
    $('#aNo', m).onclick = () => closeModal();
    $('#aNo', m).focus();
  });
}
async function startFetch(estimate, fromPreview) {
  commitChipInputs();
  await saveFetch(true);
  const s = fsite(), m = FS.set.mode;
  if (m === 'import' && !FS.importText.trim()) { toast('Load the saved pages or .txt files first'); return; }
  if (m === 'search' && !fromPreview && !toks('include').length && !toks('exclude').length) {
    if (!await askModal('Download without tags?', `<p>No tags are set, so this gets the newest posts on ${esc(s.name)} (up to “How many”).</p>`, 'Go ahead')) return;
  }
  if (!estimate && !fromPreview && !(+FS.set.maxFiles > 0)) {
    const known = knownCountText();
    const head = known ? `<b>${known}</b> new file${known === '1' ? '' : 's'} will be downloaded from ${esc(s.name)} (posts that are skipped by your filters, already in the folder or unticked are not counted).`
      : `BooruWare doesn't know yet how many new files this search has on ${esc(s.name)}.`;
    if (!await askModal(known ? `Download ${known} files?` : 'Download everything?',
      `<p>“How many” is set to 0, which means: download everything.</p><p>${head}</p><p>That can take a long time and use a lot of disk space - use <b>Estimate size</b> first if you're not sure how big it is.</p>`,
      known ? `Download ${known}` : 'Download everything')) return;
  }
  try {
    const st0 = await api.get('/api/fetch/status?since=999999999');
    FS.since = st0.next; FS.pollSeq++;
  } catch { }
  $('#fxLog').innerHTML = '';
  let r;
  const w = willDownload();
  try { r = await api.post('/api/fetch/start', { estimate, importText: m === 'import' ? FS.importText : '', expected: w && w.exact ? w.n : 0 }); }
  catch { toast('Could not start'); return; }
  if (!r.ok) { askModal(estimate ? 'Can\'t estimate yet' : 'Can\'t download yet', `<p>${esc(r.error || 'Something went wrong.')}</p>`, 'OK'); return; }
  FS.wasRunning = true;
  $('#fxEst').textContent = '';
  pollFetch();
}
async function startRepair() {
  commitChipInputs();
  await saveFetch(true);
  const what = FS.set.folder ? `the folder “${esc(FS.set.folder)}”` : 'the whole downloads folder (every collection folder)';
  const ok = await askModal('Repair tags?', `<p>For ${what}, this will:</p><ul class="small-steps"><li>look up tag info for downloaded files that have none</li><li>fill in tag types (artist, character, copyright, general, meta…)</li><li>remove index entries for files you have deleted</li><li>make missing .txt tag files (if that option is on)</li></ul><p>Nothing is downloaded and none of your pictures are touched. Big folders can take a while - you can press Stop and run it again later; it continues where it left off.</p>`, 'Repair tags');
  if (!ok) return;
  try { const st0 = await api.get('/api/fetch/status?since=999999999'); FS.since = st0.next; FS.pollSeq++; } catch { }
  $('#fxLog').innerHTML = '';
  const r = await api.post('/api/fetch/repair', {}).catch(() => ({ ok: false, error: 'Could not start' }));
  if (!r.ok) { askModal('Can\'t repair yet', `<p>${esc(r.error || 'Something went wrong.')}</p>`, 'OK'); return; }
  FS.wasRunning = true;
  pollFetch();
}

async function pollFetch() {
  clearTimeout(FS.pollT);
  if (!S.local) return;
  const seq = ++FS.pollSeq;
  let st;
  try { st = await api.get('/api/fetch/status?since=' + FS.since); }
  catch { if (seq === FS.pollSeq) FS.pollT = setTimeout(pollFetch, 4000); return; }
  if (seq !== FS.pollSeq) return;          // an older request that came back late
  FS.since = st.next;
  FS.last = st;
  appendLog(st.log || []);
  drawProgress(st);
  renderAppSwitch();
  updateFetchSideJob();
  if (st.running) {
    FS.wasRunning = true;
    FS.pollT = setTimeout(pollFetch, document.body.classList.contains('fv') ? 600 : 2000);
  } else if (FS.wasRunning) {
    FS.wasRunning = false;
    fetchFinished(st);
  }
}
async function fetchFinished(st) {
  if (st.kind === 'estimate') { toast(st.estText ? 'Estimate: ' + st.estText : 'Estimate ready'); return; }
  toast(st.kind === 'repair' ? 'Repair finished' : (st.summary || 'Download finished'));
  // new files into the library (not while a picture is open or pictures are selected); shared folders get their posts
  const shares = (prefs().pendingShares || []).length > 0;
  if (shares || (S.viewer < 0 && !S.selected.size)) await reloadLibrary();
  if (shares) { applyShares(true); drawShareBlock(); }
  if (document.body.classList.contains('fv')) loadFetchInfo().then(drawFolders).catch(() => { });
  refreshPreviewHave();
  if (FS.exact) { FS.exact = null; requestCount(); }
}
function appendLog(lines) {
  const box = $('#fxLog'); if (!box || !lines.length) return;
  const near = box.scrollHeight - box.scrollTop - box.clientHeight < 60;
  const html = lines.map(l => {
    const cls = /ERROR|Could not|couldn't|failed|WARNING|denied|too fast/i.test(l) ? 'bad' : /^\[[\d:]+\] Saved /.test(l) ? 'dim' : /Finished|ESTIMATE|Estimate/.test(l) ? 'good' : '';
    return `<div class="${cls}">${esc(l)}</div>`;
  }).join('');
  box.insertAdjacentHTML('beforeend', html);
  while (box.childElementCount > 1500) box.firstElementChild.remove();
  if (near) box.scrollTop = box.scrollHeight;
}
function drawProgress(st) {
  if (!$('#fxProgress')) return;
  const running = !!(st && st.running);
  $('#fxStart').disabled = running; $('#fxEstimate').disabled = running; $('#fxRepair').disabled = running;
  if ($('#pvGo')) drawPvStats();
  $('#fxStop').disabled = !running || st.stopping;
  $('#fxStop').textContent = st && st.stopping ? 'Stopping…' : 'Stop';
  if (!st) return;
  $('#fxStatus').textContent = running ? (st.status || 'Working…') : (st.summary ? 'Last download: ' + st.summary + '.' : st.kind ? 'Done.' : 'Ready.');
  $('#fxEst').textContent = st.estText || '';
  const bar = $('#fxBar');
  const goal = st.kind !== 'download' ? 0 : st.expected > 0 ? st.expected : st.max > 0 && st.max < 1e9 ? st.max : 0;
  const limited = goal > 0;
  bar.classList.toggle('busy', running && !limited);
  bar.classList.toggle('on', running);
  $('i', bar).style.width = running && limited ? Math.min(100, st.downloaded / goal * 100).toFixed(1) + '%' : running ? '' : '0%';
  const n = [];
  if (st.kind === 'download' || st.kind === 'estimate') {
    n.push(`<span><b>${fmt(st.downloaded)}</b> ${st.kind === 'estimate' ? 'new files' : 'downloaded'}${limited ? ' of ' + fmt(goal) : ''}</span>`);
    n.push(`<span><b>${fmt(st.skipped)}</b> already there</span>`, `<span><b>${fmt(st.filtered)}</b> filtered out</span>`);
    if (st.running && st.inFlight > 1) n.push(`<span><b>${st.inFlight}</b> downloading at once</span>`);
    if (st.failed) n.push(`<span class="bad"><b>${fmt(st.failed)}</b> failed</span>`);
    if (st.blocked) n.push(`<span><b>${fmt(st.blocked)}</b> hidden by the safety filter</span>`);
  }
  $('#fxNums').innerHTML = n.join('');
}

// ------------------------------------------------------------------ Settings › Site accounts
SET_TABS.splice(1, 0, ['accounts', 'Site accounts', true]);
const ACCOUNT_HELP = {
  danbooru: 'Username + API key. On danbooru.donmai.us: <b>My Account</b> › API Key › <b>View</b> (or Generate). Leave the permissions and IP fields empty. Gold/Platinum lets you search more tags at once.',
  e621: 'Username + API key. On e621.net: <b>Account</b> › <b>Manage API Access</b>, generate a key and copy it.',
  gelbooru: '<b>Needed to download.</b> User ID + API key from <b>My Account › Options › API Access Credentials</b> (a line like <code>&amp;api_key=…&amp;user_id=…</code>). You can paste that whole line into the API key box.',
  rule34: '<b>Needed to download.</b> User ID + API key from <b>My Account › Options › API Access Credentials</b> on rule34.xxx (generate one if there is none). You can paste the whole <code>&amp;api_key=…&amp;user_id=…</code> line into the API key box.',
  hypnohub: 'No key needed. For your favorites: your numeric user ID (the number at the end of your profile page address, <code>id=…</code>).',
  safebooru: 'No key needed. For your favorites: your numeric user ID (the number at the end of your profile page address).',
  censored: 'No key needed. For your favorites: your numeric user ID (the number at the end of your profile page address).',
  realbooru: 'No key needed. For your favorites: your numeric user ID (the number at the end of your profile page address).',
  yandere: 'No key needed. For your favorites: your username.',
  konachan: 'No key needed. For your favorites: your username.',
};
// stands in for a saved key, so the box shows dots of about the right length; the real key never leaves the engine
const KEY_SAVED = '\u0001'.repeat(40);
SET_RENDER.accounts = async function (m) {
  if (!S.local) { m.innerHTML = settingsShell('<h2>Site accounts</h2><p>Only on the PC itself.</p>'); return; }
  await loadFetchInfo();
  const info = FS.info;
  const row = s => {
    const a = info.accounts[s.key] || {};
    const keyless = !['danbooru', 'e621', 'gelbooru', 'rule34'].includes(s.key);
    return `<details class="acct" data-site="${s.key}" ${a.user ? '' : ''}>
      <summary><span class="acct-name">${esc(s.name)}</span><span class="acct-state">${a.user ? '● ' + esc(a.user) + (a.hasKey ? ' · key saved' : '') : (s.key === 'gelbooru' || s.key === 'rule34') ? '<span class="warn">needs an API key</span>' : 'not set'}</span></summary>
      <p class="small">${ACCOUNT_HELP[s.key] || ''}</p>
      <div class="row"><input type="text" data-f="user" placeholder="${esc(s.idLabel)}" value="${esc(a.user || '')}" spellcheck="false" autocomplete="off">
      ${keyless ? '' : `<span class="key-wrap"><input type="password" data-f="key" placeholder="API key" value="${a.hasKey ? KEY_SAVED.slice(0, Math.max(8, a.keyLength || 16)) : ''}" autocomplete="new-password" spellcheck="false" title="${a.hasKey ? 'A key is saved (it is never shown). Click and type to replace it.' : ''}">${a.hasKey ? '<i class="key-ok" title="API key saved">✓</i>' : ''}</span>`}</div>
      <div class="row"><button class="btn primary" data-act="save">Save</button><button class="btn" data-act="test">Test</button>${a.hasKey ? '<button class="btn" data-act="forget">Remove key</button>' : ''}<span class="acct-msg small" style="flex:1"></span></div>
      <div class="acct-out small"></div>
    </details>`;
  };
  m.innerHTML = settingsShell(`<h2>Site accounts</h2>
    <p class="small">Most sites work without an account. Gelbooru and Rule34 need an API key; for favorites add your username or user ID. API keys are stored encrypted, so they only work for your Windows account on this PC, and are never shown to phones.</p>
    <div class="acct-list">${info.sites.map(row).join('')}</div>
    <div class="section">
      <div class="set-label">Bring over from BooruFetcher</div>
      <p class="small">Copies BooruFetcher's accounts, blacklists and options, and adds its downloads folder to the library. BooruFetcher itself isn't changed.</p>
      <div class="row"><input type="text" id="impPath" placeholder="BooruFetcher's folder, e.g. F:\\BooruFetcher"><button class="btn" id="impPick">Browse…</button><button class="btn" id="impGo">Bring over</button></div>
      <div class="small" id="impMsg"></div>
    </div>`);
  const det = await api.get('/api/fetch/detect').catch(() => ({}));
  if (det.fetcher) $('#impPath', m).value = det.fetcher;
  $('#impPick', m).onclick = async () => { const r = await api.post('/api/pickfolder', { kind: 'fetcher', start: $('#impPath', m).value }).catch(() => ({})); if (r.path) $('#impPath', m).value = r.path; };
  $('#impGo', m).onclick = async () => {
    const r = await api.post('/api/fetch/import', { path: $('#impPath', m).value.trim() }).catch(() => ({ ok: false, message: 'Could not reach BooruWare' }));
    $('#impMsg', m).textContent = r.message || '';
    if (r.ok) { FS.info = null; setTimeout(() => openSettings('accounts'), 1600); }
  };
  $$('.acct [data-f=key]', m).forEach(k => k.addEventListener('focus', () => { if (k.value.startsWith('\u0001')) k.select(); }));
  $$('.acct', m).forEach(d => {
    const site = d.dataset.site;
    const msg = t => { $('.acct-msg', d).textContent = t; };
    const save = async forget => {
      const user = $('[data-f=user]', d).value.trim();
      const kEl = $('[data-f=key]', d);
      let key = kEl ? kEl.value.trim() : '';
      if (key.startsWith('\u0001')) key = '';      // the saved key's dots: keep it
      let u = user;
      // the whole "&api_key=...&user_id=..." line from Gelbooru / Rule34
      const mk = key.match(/api_key=([^&\s]+)/), mu = key.match(/user_id=(\d+)/);
      if (mk) { key = mk[1]; if (mu) u = mu[1]; }
      const keep = !forget && !key && (info.accounts[site] || {}).hasKey;
      const r = await api.post('/api/fetch/account', { site, user: u, key: forget ? '' : key, keepKey: keep }).catch(() => null);
      if (!r || !r.ok) { msg('Could not save'); return false; }
      info.accounts = r.accounts; if (FS.info) FS.info.accounts = r.accounts;
      $('[data-f=user]', d).value = u;
      if (kEl) {
        const ak = r.accounts[site];
        kEl.value = ak.hasKey ? KEY_SAVED.slice(0, Math.max(8, ak.keyLength || 16)) : '';
        const wrap = kEl.parentElement; let ok = $('.key-ok', wrap);
        if (ak.hasKey && !ok) wrap.insertAdjacentHTML('beforeend', '<i class="key-ok" title="API key saved">✓</i>');
        if (!ak.hasKey && ok) ok.remove();
      }
      const a = r.accounts[site];
      $('.acct-state', d).innerHTML = a.user ? '● ' + esc(a.user) + (a.hasKey ? ' · key saved' : '') : 'not set';
      msg(forget ? 'Key removed.' : 'Saved.');
      return true;
    };
    d.addEventListener('click', async e => {
      const b = e.target.closest('[data-act]'); if (!b) return;
      if (b.dataset.act === 'save') save(false);
      else if (b.dataset.act === 'forget') { if (await save(true)) b.remove(); }
      else if (b.dataset.act === 'test') {
        if ($('[data-f=user]', d).value.trim() || ($('[data-f=key]', d) && $('[data-f=key]', d).value.trim())) { if (!await save(false)) return; }
        msg('Testing…'); b.disabled = true;
        const r = await api.post('/api/fetch/test', { site }).catch(() => ({ ok: false, lines: ['Could not reach BooruWare'] }));
        b.disabled = false; msg(r.ok ? 'Works.' : 'Problem - see below.');
        $('.acct-out', d).innerHTML = (r.lines || [r.error || '']).map(l => `<div class="${r.ok ? '' : 'bad'}">${esc(l)}</div>`).join('');
        if (r.danLimit && FS.set) FS.set.danbooruLimit = r.danLimit;
      }
    });
  });
};

// ------------------------------------------------------------------ help (Settings › Help › Troubleshooting)
function FETCH_TROUBLE() {
  return `<div class="help-group">Downloading</div>
  ${trouble('Test says “Access denied (HTTP 401 / 403)”', `<p>Danbooru and e621 need your exact username (not your e-mail) plus an API key. Gelbooru and Rule34 need your numeric user ID (not your username) plus an API key - both are on the site's account Options page. On Danbooru, if your API key has limited permissions or IP restrictions, allow posts and tags (or remove the limits). Then press Test again in Settings › Site accounts.</p>`)}
  ${trouble('Danbooru only searches 2 tags at a time', `<p>Free Danbooru accounts may only search 2 tags at once. With Gold (6) or Platinum (12), add your account and press Test - the limit is set by itself. Extra tags are still checked after fetching, so the results are right either way, just slower.</p>`)}
  ${trouble('Rule34 / Gelbooru favorites don\'t work', `<p>These sites block programs from reading favorites pages. Choose <b>Saved pages / links</b> on the Download page, press <b>Copy browser helper</b>, open your favorites page in your browser, press F12 › Console, paste and press Enter. It saves a .txt list to your Downloads folder; load it with <b>Load files…</b>. If the helper stops partway the site is slowing you down: wait a few minutes and run it again from the page it told you.</p>`)}
  ${trouble('A tag has a dashed outline', `<p>The site has no tag with that exact name. Check the spelling, or hover over it. Spaces become _ by themselves. Double-click a tag to edit it.</p>`)}
  ${trouble('“The site says we are going too fast (HTTP 429)”', `<p>Raise <b>Wait between downloads</b> in the Download page's options (for example to 1-2 seconds).</p>`)}
  ${trouble('“25 pages in a row had nothing new that matched your filters”', `<p>Everything left is filtered out or already in the folder. The “Why posts were filtered” line in the log says which filter (rating, file type, blacklist, missing tag or no file link).</p>`)}
  ${trouble('Censoredbooru and Realbooru are slow', `<p>These sites have no API, so every post page is opened to find the full-size file. That is normal. They also have no tag suggestions or tag types.</p>`)}
  ${trouble('Older downloads have no tags or tag colours', `<p>Pick the folder under <b>Save into</b> and press <b>Repair tags</b> (the main downloads folder repairs every folder at once). Nothing is downloaded and your pictures aren't touched.</p>`)}
  ${trouble('A site doesn\'t load at all in my country', `<p>BooruWare connects exactly like your browser does. If a site blocks your country or asks for age verification, it is blocked for BooruWare too, and BooruWare doesn't get around that.</p>`)}`;
}

// app.js calls fetchStart() once it knows whether this is the PC: a download that was started before the
// window was opened (or from the tray) still shows its progress
function fetchStart() { renderAppSwitch(); if (S.local) pollFetch(); }

// ------------------------------------------------------------------ Preview: see what a search would download, untick what you don't want
const PV = { id: '', items: [], total: 0, done: false, loading: false, last: -1, obs: null, view: -1, site: '' };
const pvUrl = (i, big) => `/api/fetch/thumb?id=${PV.id}&i=${i}${big ? '&big=1' : ''}`;
const HIDDEN_WHY = { excluded: 'your blacklist', missing: 'missing one of your tags', rating: 'rating not ticked', type: 'file type not ticked', nofile: 'no file on the site', blocked: 'the safety filter' };
const PV_AUTO = 2000;      // up to this many posts are read straight away, so the numbers are exact

async function startPreview() {
  commitChipInputs();
  await saveFetch(true);
  if (FS.set.mode === 'import' && !FS.importText.trim()) { toast('Load the saved pages or .txt files first'); return; }
  const box = $('#fxPv');
  box.classList.remove('hidden');
  box.innerHTML = `<div class="pv-head"><div class="pv-title"><b>Preview</b><span>Reading ${esc(fsite().name)}…</span></div></div><div class="pv-loading"><div class="fx-bar on busy"><i></i></div></div>`;
  box.scrollIntoView({ behavior: 'smooth', block: 'start' });
  let r;
  try { r = await api.post('/api/fetch/preview/start', { importText: FS.set.mode === 'import' ? FS.importText : '' }); }
  catch { r = { ok: false, error: 'BooruWare did not answer' }; }
  if (!r.ok) { box.innerHTML = `<div class="pv-head"><div class="pv-title"><b>Preview</b><span class="bad">${esc(r.error || 'Could not start the preview')}</span></div><button class="btn" id="pvClose">Close</button></div>`; $('#pvClose').onclick = closePreview; return; }
  Object.assign(PV, { id: r.id, items: [], total: 0, done: false, loading: false, view: -1, site: r.site, notes: r.notes || [], remembered: r.remembered || 0, stats: null });
  drawPreviewShell();
  await morePreview();
}
function closePreview() {
  PV.id = '';
  if (PV.obs) { PV.obs.disconnect(); PV.obs = null; }
  const box = $('#fxPv'); if (box) { box.classList.add('hidden'); box.innerHTML = ''; }
  closePvViewer();
}
function drawPreviewShell() {
  const box = $('#fxPv');
  box.innerHTML = `
    <div class="pv-head">
      <div class="pv-title"><b>Preview</b><span id="pvStats">Loading…</span></div>
      <div class="pv-tools">
        <button class="btn ghost" id="pvAllOn" title="Tick every post shown">Tick all</button>
        <button class="btn ghost" id="pvAllOff" title="Untick every post shown">Untick all</button>
        <button class="btn" id="pvClose">Close</button>
        <button class="big-btn" id="pvGo">Download</button>
      </div>
    </div>
    ${PV.notes.length ? `<div class="pv-notes">${PV.notes.map(n => `<div>${esc(n.replace(/^\[[\d:]+\]\s*/, ''))}</div>`).join('')}</div>` : ''}
    ${PV.remembered ? `<div class="pv-notes"><div>✕ ${fmt(PV.remembered)} post${PV.remembered === 1 ? '' : 's'} you unticked before in this search ${PV.remembered === 1 ? 'is' : 'are'} unticked again. Click ${PV.remembered === 1 ? 'it' : 'them'} to tick again.</div></div>` : ''}
    <p class="fx-note pv-help">Click a post to untick it (it won't be downloaded) and click again to tick it. <kbd>Shift</kbd>+click does everything in between. <kbd>Ctrl</kbd>+click or the ⤢ button opens it bigger. Unticked posts are remembered for this search, also when you press the normal Download button.</p>
    <div class="pv-grid" id="pvGrid"></div>
    <div class="pv-more" id="pvMore"></div>`;
  $('#pvClose').onclick = closePreview;
  $('#pvGo').onclick = downloadPreview;
  $('#pvAllOn').onclick = () => setSkip(PV.items.filter(x => x.skip && !x.have), false);
  $('#pvAllOff').onclick = () => setSkip(PV.items.filter(x => !x.skip && !x.have), true);
  const grid = $('#pvGrid');
  grid.addEventListener('click', e => {
    const t = e.target.closest('.pv-tile'); if (!t) return;
    const i = +t.dataset.i, it = PV.items[i]; if (!it) return;
    if (e.target.closest('.pv-zoom') || e.ctrlKey || e.metaKey) { openPvViewer(i); return; }
    if (it.have) { openPvViewer(i); return; }
    if (e.shiftKey && PV.last >= 0) {
      const a = Math.min(PV.last, i), b = Math.max(PV.last, i), to = !it.skip;
      setSkip(PV.items.slice(a, b + 1).filter(x => !x.have && x.skip !== to), to);
    } else setSkip([it], !it.skip);
    PV.last = i;
  });
  grid.addEventListener('contextmenu', e => { const t = e.target.closest('.pv-tile'); if (t) { e.preventDefault(); openPvViewer(+t.dataset.i); } });
  if (PV.obs) PV.obs.disconnect();
  PV.obs = new IntersectionObserver(es => { if (es.some(x => x.isIntersecting)) morePreview(); }, { root: $('#main'), rootMargin: '900px' });
  PV.obs.observe($('#pvMore'));
}
function tileHtml(it) {
  const badge = it.type === 'video' ? '<span class="pv-type">VIDEO</span>' : it.type === 'gif' ? '<span class="pv-type">GIF</span>' : '';
  const r = { safe: 's', questionable: 'q', explicit: 'e' }[it.rating];
  return `<div class="pv-tile ${it.skip ? 'skip' : ''} ${it.have ? 'have' : ''}" data-i="${it.i}" title="${esc(fsiteName() + ' #' + it.id + (it.have ? ' · already downloaded' : it.skip ? ' · unticked: this one won\'t be downloaded' : ''))}">
    ${it.thumb ? `<img loading="lazy" decoding="async" src="${pvUrl(it.i)}" alt="" onerror="this.replaceWith(Object.assign(document.createElement('div'),{className:'pv-noimg',textContent:'no preview'}))">` : '<div class="pv-noimg">no preview</div>'}
    ${badge}${r ? `<i class="pv-rate" style="background:var(--r-${r})"></i>` : ''}
    <button class="pv-zoom" title="Open bigger">⤢</button>
    ${it.have ? '<span class="pv-have">✓ have</span>' : ''}
    <span class="pv-x" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6L6 18"/></svg></span>
  </div>`;
}
function fsiteName() { const s = FS.info && FS.info.sites.find(x => x.key === PV.site); return s ? s.name : ''; }
function drawPvStats() {
  const st = PV.stats; if (!st || !$('#pvStats')) return;
  const unt = PV.items.filter(x => x.skip && !x.have).length, have = PV.items.filter(x => x.have).length;
  let keep = PV.items.length - unt - have;
  const max = +FS.set.maxFiles || 0;
  const capped = max > 0 && keep > max;
  if (capped) keep = max;
  const hid = Object.entries(st.hidden || {}).filter(([, n]) => n > 0);
  const hidN = hid.reduce((a, [, n]) => a + n, 0);
  const all = PV.done;
  const parts = [`<b class="keep">${all ? '' : 'at least '}${fmt(keep)} will be downloaded</b>${capped ? ` (“How many” is ${fmt(max)})` : ''}`];
  if (unt) parts.push(`<span class="bad">${fmt(unt)} unticked</span>`);
  if (have) parts.push(`${fmt(have)} already downloaded`);
  $('#pvStats').innerHTML = `${fmt(PV.items.length)} post${PV.items.length === 1 ? '' : 's'}${all ? '' : ' shown so far'} · ` + parts.join(' · ')
    + (hidN ? `<span class="pv-why">${fmt(hidN)} more match${hidN === 1 ? 'es' : ''} on the site but ${hidN === 1 ? 'is' : 'are'} skipped because of ${hid.map(([w, n]) => `${HIDDEN_WHY[w] || w} (${fmt(n)})`).join(', ')}. A normal download skips ${hidN === 1 ? 'it' : 'them'} too.</span>` : '');
  $('#pvGo').textContent = all ? (keep ? `Download ${fmt(keep)}` : 'Download') : 'Download all';
  $('#pvGo').title = all ? '' : 'Downloads everything this search finds (also posts not loaded here yet), except the ones you unticked';
  $('#pvGo').disabled = (all && !keep) || !!(FS.last && FS.last.running);
  const more = $('#pvMore');
  if (more) more.innerHTML = PV.done ? (st.total ? '<span>That is everything for this search.</span>' : `<span>Nothing found for this search.${st.raw ? ' The site replied: ' + esc(st.raw.slice(0, 200)) : ''}</span>`)
    : PV.loading ? '<div class="fx-bar on busy"><i></i></div><span>Loading more…</span>' : '<button class="btn" id="pvLoad">Load more</button>';
  const lb = $('#pvLoad'); if (lb) lb.onclick = morePreview;
}
async function morePreview() {
  if (!PV.id || PV.loading || PV.done) return;
  PV.loading = true; drawPvStats();
  const id = PV.id;
  let r;
  try { r = await api.get(`/api/fetch/preview/more?id=${id}&from=${PV.items.length}&n=60`); } catch { r = { ok: false, error: 'BooruWare did not answer' }; }
  if (PV.id !== id) return;
  PV.loading = false;
  if (!r.ok) { if (r.error === 'gone') { closePreview(); return; } toast(r.error || 'Could not load more'); drawPvStats(); return; }
  const grid = $('#pvGrid');
  for (const it of r.items) { if (it.i !== PV.items.length) continue; PV.items.push(it); grid.insertAdjacentHTML('beforeend', tileHtml(it)); }
  PV.done = r.done; PV.stats = r;
  if (r.error) toast(r.error);
  drawPvStats();
  // read on by itself (up to PV_AUTO posts) so the numbers are exact; pictures only load when scrolled to
  const more = $('#pvMore');
  if (!PV.done && (PV.items.length < PV_AUTO || (more && more.getBoundingClientRect().top < innerHeight + 600))) setTimeout(morePreview, 30);
}
async function setSkip(list, skip) {
  if (!list.length) return;
  list.forEach(it => { it.skip = skip; const el = $(`#pvGrid .pv-tile[data-i="${it.i}"]`); if (el) el.classList.toggle('skip', skip); });
  if (PV.stats) PV.stats.unticked = PV.items.filter(x => x.skip).length;
  drawPvStats();
  if (PV.view >= 0) drawPvViewer();
  try { await api.post('/api/fetch/preview/skip', { id: PV.id, ids: list.map(x => x.id), skip }); } catch { toast('Could not save that'); }
  refreshExact();
}
// downloads the whole search (also what isn't loaded in the preview yet), minus the unticked posts
async function downloadPreview() {
  await startFetch(false, true);
  if (FS.wasRunning) $('#fxProgress').scrollIntoView({ behavior: 'smooth', block: 'start' });
}
// after a download: posts that are now in the folder get their ✓
async function refreshPreviewHave() {
  if (!PV.id || !PV.items.length) return;
  for (let start = 0; start < PV.items.length; start += 200) {
    let r; try { r = await api.get(`/api/fetch/preview/more?id=${PV.id}&from=${start}&n=200`); } catch { return; }
    if (!r.ok) return;
    for (const it of r.items) {
      const old = PV.items[it.i]; if (!old || old.have === it.have) continue;
      old.have = it.have;
      const el = $(`#pvGrid .pv-tile[data-i="${it.i}"]`); if (el) el.outerHTML = tileHtml(old);
    }
    PV.stats = Object.assign(PV.stats || {}, { have: r.have, unticked: r.unticked, total: r.total, hidden: r.hidden });
  }
  drawPvStats();
}

// a bigger look at one post
function openPvViewer(i) {
  PV.view = i;
  let v = $('#pvViewer');
  if (!v) {
    v = document.createElement('div'); v.id = 'pvViewer'; v.className = 'pv-viewer';
    document.body.appendChild(v);
    v.addEventListener('click', e => { if (e.target === v || e.target.closest('.pvv-close')) closePvViewer(); });
    document.addEventListener('keydown', e => {
      if (PV.view < 0) return;
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closePvViewer(); }
      else if (e.key === 'ArrowRight' || e.key === 'd') stepPv(1);
      else if (e.key === 'ArrowLeft' || e.key === 'a') stepPv(-1);
      else if (e.key === 'x' || e.key === ' ') { e.preventDefault(); const it = PV.items[PV.view]; if (it && !it.have) setSkip([it], !it.skip); }
    }, true);
  }
  v.classList.remove('hidden');
  drawPvViewer();
}
function stepPv(d) { const n = PV.view + d; if (n >= 0 && n < PV.items.length) { PV.view = n; drawPvViewer(); if (n > PV.items.length - 5) morePreview(); } }
function closePvViewer() { PV.view = -1; const v = $('#pvViewer'); if (v) { v.classList.add('hidden'); v.innerHTML = ''; } }
function drawPvViewer() {
  const v = $('#pvViewer'), it = PV.items[PV.view]; if (!v || !it) return;
  v.innerHTML = `<div class="pvv-box">
    <div class="pvv-img ${it.skip ? 'skip' : ''}">
      <img src="${pvUrl(it.i, true)}" alt="" onerror="this.src='${pvUrl(it.i)}'">
      ${it.type === 'video' ? '<span class="pv-type big">VIDEO · the preview shows a still picture</span>' : ''}
      <span class="pv-x big"><svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6L6 18"/></svg></span>
      <button class="pvv-nav prev" ${PV.view > 0 ? '' : 'disabled'}>‹</button><button class="pvv-nav next">›</button>
    </div>
    <div class="pvv-side">
      <div class="pvv-top"><b>${esc(fsiteName())} #${it.id}</b><button class="icon-btn pvv-close" title="Close (Esc)">✕</button></div>
      <div class="pvv-state">${it.have ? '<span class="ok">✓ Already downloaded</span>' : it.skip ? '<span class="bad">✕ Unticked: this one won\'t be downloaded</span>' : '<span class="ok">Will be downloaded</span>'}</div>
      ${it.have ? '' : `<button class="btn ${it.skip ? 'primary' : 'danger'}" id="pvvToggle">${it.skip ? 'Tick it again' : 'Untick (don\'t download)'}</button>`}
      <button class="btn" id="pvvSite">Open on the site</button>
      <div class="pvv-tags">${(it.tags || []).map(t => `<span class="tt-${(S.siteTypes.get(PV.site) && S.siteTypes.get(PV.site).get(t)) || 'general'}">${esc(nice(t))}</span>`).join('')}${it.nt > (it.tags || []).length ? `<span class="dim">+${it.nt - it.tags.length} more</span>` : ''}</div>
      <p class="fx-note">Keys: <kbd>←</kbd><kbd>→</kbd> next/previous · <kbd>X</kbd> tick/untick · <kbd>Esc</kbd> close</p>
    </div></div>`;
  $('.pvv-nav.prev', v).onclick = e => { e.stopPropagation(); stepPv(-1); };
  $('.pvv-nav.next', v).onclick = e => { e.stopPropagation(); stepPv(1); };
  const tg = $('#pvvToggle'); if (tg) tg.onclick = () => setSkip([it], !it.skip);
  $('#pvvSite').onclick = () => openUrl(it.post);
}

// ------------------------------------------------------------------ Share folder: a BooruWare folder as a list a friend can download
const SHARE_BASE = {
  danbooru: 'https://danbooru.donmai.us/posts/', e621: 'https://e621.net/posts/',
  gelbooru: 'https://gelbooru.com/index.php?page=post&s=view&id=', rule34: 'https://rule34.xxx/index.php?page=post&s=view&id=',
  hypnohub: 'https://hypnohub.net/index.php?page=post&s=view&id=', safebooru: 'https://safebooru.org/index.php?page=post&s=view&id=',
  censored: 'https://censored.booru.org/index.php?page=post&s=view&id=', realbooru: 'https://realbooru.com/index.php?page=post&s=view&id=',
  yandere: 'https://yande.re/post/show/', konachan: 'https://konachan.com/post/show/',
};
const SHARE_HOSTS = { 'danbooru.donmai.us': 'danbooru', 'e621.net': 'e621', 'e926.net': 'e621', 'gelbooru.com': 'gelbooru', 'rule34.xxx': 'rule34', 'api.rule34.xxx': 'rule34',
  'hypnohub.net': 'hypnohub', 'safebooru.org': 'safebooru', 'censored.booru.org': 'censored', 'realbooru.com': 'realbooru', 'yande.re': 'yandere', 'konachan.com': 'konachan', 'konachan.net': 'konachan' };
const shareSafe = n => String(n).replace(/[>\[\]\r\n]/g, ' ').replace(/\s+/g, ' ').trim() || 'Folder';

// right-click a folder › Share folder…
function shareFolder(f) {
  const lines = [], counts = {}; let total = 0, own = 0, nFolders = 0;
  const walk = (folder, path) => {
    nFolders++;
    lines.push('', '[' + path.join(' > ') + ']');
    for (const k of folder.items) {
      const it = S.byKey.get(k); if (!it) continue;
      const p = it.posts.find(x => x.id && SHARE_BASE[x.site]);
      if (!p) { own++; continue; }
      lines.push(SHARE_BASE[p.site] + p.id);
      counts[p.site] = (counts[p.site] || 0) + 1; total++;
    }
    for (const c of childrenOf(folder.id)) walk(c, path.concat(shareSafe(c.name)));
  };
  walk(f, [shareSafe(f.name)]);
  if (!total) { askModal('Nothing to share', `<p>“${esc(f.name)}” has no posts from booru sites${own ? ` (only ${fmt(own)} of your own files, which can't be shared)` : ''}.</p>`, 'OK'); return; }
  const siteList = Object.entries(counts).map(([s, n]) => `${siteInfo(s).name} ${fmt(n)}`).join(', ');
  const head = ['# BooruWare shared folder. Load it in BooruWare: Fetcher > Shared folder.', '# name: ' + shareSafe(f.name),
    `# ${total} posts${nFolders > 1 ? ' in ' + nFolders + ' folders' : ''} (${siteList})`, '# made: ' + new Date().toISOString().slice(0, 10)];
  const file = shareSafe(f.name).replace(/[\\/:*?"<>|]/g, '_') + '.bwlist';
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob([head.concat(lines).join('\r\n') + '\r\n'], { type: 'text/plain' }));
  a.download = file;
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 4000);
  askModal('Folder shared', `<p>Saved <b>${esc(file)}</b> to your Downloads folder: ${fmt(total)} post${total === 1 ? '' : 's'}${nFolders > 1 ? ` in ${nFolders} folders` : ''} (${esc(siteList)}).</p>`
    + (own ? `<p>${fmt(own)} of your own files (not from a booru site) can't be shared and were left out.</p>` : '')
    + `<p>Send the file to a friend. In BooruWare they choose <b>Fetcher › Shared folder</b>, load it and press Download: the posts go into a folder called “${esc(f.name)}”.</p>`, 'OK');
}

// reading a shared folder file
function parsePostLine(l) {
  let m = l.match(/^([a-z0-9]+)\s*[:#\s]\s*(\d+)$/i);
  if (m && SHARE_BASE[m[1].toLowerCase()]) return { site: m[1].toLowerCase(), id: m[2] };
  try {
    const u = new URL(l);
    const site = SHARE_HOSTS[u.hostname.replace(/^www\./, '')]; if (!site) return null;
    m = l.match(/[?&]id=(\d+)/) || l.match(/\/posts?\/(?:show\/)?(\d+)/);
    return m ? { site, id: m[1] } : null;
  } catch { return null; }
}
function parseShare(text, fileName) {
  let name = ''; const folders = []; let cur = null;
  const base = String(fileName || 'Shared folder').replace(/\.[^.]+$/, '');
  for (const raw of String(text).split(/\r?\n/)) {
    const l = raw.trim(); if (!l) continue;
    if (l.startsWith('#')) { const m = l.match(/^#\s*name:\s*(.+)$/i); if (m) name = m[1].trim(); continue; }
    const h = l.match(/^\[(.+)\]$/);
    if (h) { cur = { path: h[1].split('>').map(x => x.trim()).filter(Boolean), posts: [] }; folders.push(cur); continue; }
    const p = parsePostLine(l);
    if (p) { if (!cur) { cur = { path: [name || base], posts: [] }; folders.push(cur); } cur.posts.push(p); }
  }
  name = name || (folders[0] && folders[0].path[0]) || base;
  // the folder names follow the shared name (in case the file was renamed)
  for (const f of folders) if (f.path.length) f.path[0] = name;
  return { name, folders: folders.filter(f => f.path.length) };
}
// what a shared folder brings: posts already in the library are only put in the folder, the rest is downloaded
function shareSummary(sh) {
  const lib = new Map();
  for (const it of S.items) for (const p of it.posts) if (p.id) lib.set(p.site + '|' + p.id, it.k);
  const seen = new Set(), groups = {}, perSite = {};
  let total = 0, have = 0;
  for (const f of sh.folders) for (const p of f.posts) {
    const k = p.site + '|' + p.id; if (seen.has(k)) continue; seen.add(k); total++;
    perSite[p.site] = (perSite[p.site] || 0) + 1;
    if (lib.has(k)) { have++; continue; }
    (groups[p.site] = groups[p.site] || []).push(+p.id);
  }
  return { total, have, toGet: total - have, groups, perSite };
}
async function loadShareFile(file) {
  if (!file) return;
  let text; try { text = await file.text(); } catch { toast('Could not read ' + file.name); return; }
  const sh = parseShare(text, file.name);
  if (!sh.folders.some(f => f.posts.length)) { askModal('Not a shared folder', `<p>No booru post links were found in <b>${esc(file.name)}</b>.</p>`, 'OK'); return; }
  FS.share = sh;
  drawShareBlock();
  drawCount();
}
function drawShareBlock() {
  const el = $('#fxShareInfo'); if (!el) return;
  const sh = FS.share;
  if (!sh) { el.innerHTML = '<div class="fx-note">No shared folder loaded yet.</div>'; return; }
  const sm = shareSummary(sh), nf = sh.folders.length;
  const ri = FS.info.roots.length > 1 ? (+FS.set.root || 0) : 0;
  el.innerHTML = `<div class="sh-card"><div class="sh-name">📁 ${esc(sh.name)}</div>
    <div class="fx-note">${fmt(sm.total)} post${sm.total === 1 ? '' : 's'}${nf > 1 ? ` in ${nf} folders` : ''} · ${Object.entries(sm.perSite).map(([s, n]) => `${esc(siteInfo(s).name)} ${fmt(n)}`).join(', ')}</div>
    <div class="fx-note">${sm.have ? `${fmt(sm.have)} already in your library (just put in the folder) · ` : ''}<b>${fmt(sm.toGet)}</b> to download into <b>${esc((FS.info.roots[ri] || '') + '\\' + sh.name)}</b></div></div>`;
}
function shareCountHtml() {
  const sh = FS.share;
  if (!sh) return '<span>Load a shared folder</span>';
  const sm = shareSummary(sh);
  return `<b>${fmt(sm.toGet)}</b><span>${sm.toGet === 1 ? 'file' : 'files'} will be downloaded</span><small>${fmt(sm.total)} posts in “${esc(sh.name)}”${sm.have ? ` · ${fmt(sm.have)} already in your library` : ''}</small>`;
}
async function startShare() {
  const sh = FS.share;
  if (!sh) { toast('Load a shared folder first'); return; }
  await saveFetch(true);
  const sm = shareSummary(sh);
  // remembered until the download is done: which posts go in which BooruWare folder
  const pend = { name: sh.name, at: Date.now(), folders: sh.folders.map(f => ({ path: f.path, posts: f.posts.map(p => p.site + '|' + p.id) })) };
  const prefsShares = prefs().pendingShares || (prefs().pendingShares = []);
  prefsShares.push(pend);
  saveData();
  applyShares(false);           // what is already in the library goes in the folder right away
  if (!sm.toGet) { applyShares(true); toast(`Everything was already in your library - it is all in “${sh.name}” now`); return; }
  try { const st0 = await api.get('/api/fetch/status?since=999999999'); FS.since = st0.next; FS.pollSeq++; } catch { }
  $('#fxLog').innerHTML = '';
  let r;
  try { r = await api.post('/api/fetch/share', { name: sh.name, groups: sm.groups }); } catch { r = { ok: false, error: 'BooruWare did not answer' }; }
  if (!r.ok) { askModal('Can\'t download yet', `<p>${esc(r.error || 'Something went wrong.')}</p>`, 'OK'); return; }
  FS.wasRunning = true;
  pollFetch();
}
// puts shared posts into BooruWare folders of the same name (and subfolders); "done" = the download has finished
function applyShares(done) {
  const list = prefs().pendingShares; if (!list || !list.length) return;
  const lib = new Map();
  for (const it of S.items) for (const p of it.posts) if (p.id) lib.set(p.site + '|' + p.id, it.k);
  let added = 0;
  for (const sh of list) for (const f of sh.folders) {
    let parent = null, folder = null;
    for (const name of f.path) {
      folder = S.data.folders.find(x => (x.parent || null) === parent && x.name.toLowerCase() === name.toLowerCase());
      if (!folder) { folder = { id: newId(), name, parent, items: [], open: true, created: Date.now() }; S.data.folders.push(folder); }
      parent = folder.id;
    }
    const have = new Set(folder.items);
    for (const pk of f.posts) { const k = lib.get(pk); if (k && !have.has(k)) { folder.items.push(k); have.add(k); added++; } }
  }
  if (done) {
    const names = list.map(x => x.name);
    prefs().pendingShares = [];
    if (added || names.length) toast(`Shared folder${names.length > 1 ? 's' : ''} ready: “${names.join('”, “')}”`);
  }
  foldersChanged();
}
(ADDON_EVENTS['library-loaded'] = ADDON_EVENTS['library-loaded'] || []).push(() => applyShares(false));
