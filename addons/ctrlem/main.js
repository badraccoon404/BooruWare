/* CtrlEm - addon for BooruWare
   Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.

   Sends a post to someone on CtrlEm (ctrlem.com) with CtrlEm's own API: as a popup image, a wallpaper,
   a video overlay or a live wallpaper. What is sent is the post's link on the site it came from (CtrlEm's
   program on their side downloads it from there); nothing is uploaded. Your API key stays on the PC (encrypted).
   The other person decides: CtrlEm only delivers to people who allow API commands, and only the commands they allow. */
'use strict';
BB.addon('ctrlem', bb => {
  if (!bb.local) return;                 // sending only works on the PC (the key never leaves it)
  const esc = bb.esc;
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
  const post = (u, b) => fetch(u, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body: JSON.stringify(b || {}) }).then(r => r.json());
  const ICON = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="13" rx="2.5"/><path d="M8 21h8M12 17v4"/><path d="M9.5 10.5 12 8l2.5 2.5M12 8v5.5"/></svg>';

  const COMMANDS = {
    popupImage: { name: 'Popup image', title: 'Pops the picture up on their screen' },
    changeWallpaper: { name: 'Wallpaper', title: 'Sets it as their desktop wallpaper' },
    videoOverlay: { name: 'Video overlay', title: 'Plays the video as a popup over their screen' },
    liveWallpaper: { name: 'Live wallpaper', title: 'A GIF or looping video behind their desktop icons (Windows)' },
  };
  // links from these sites stop working after a while, so they can't be sent
  const SHORT_LIVED = new Set(['redgifs', 'hypnotube', 'pornhub']);
  const EXPIRING = /[?&](e|exp|expires|expiry|validto|validfrom|token|sig|signature|hash|policy|key-pair-id)=/i;
  const FILE_EXT = /\.(jpe?g|png|gif|webp|mp4|webm|m4v|mov)(?:[?#]|$)/i;

  let o = { people: [], last: { code: '', cmd: '' }, lastTo: [] };
  let loaded = false, hasKey = false;
  async function load() {
    if (loaded) return;
    try { const d = await bb.data.get(); if (d && d.opts) o = Object.assign(o, d.opts); } catch { }
    try { hasKey = !!(await post('/api/ctrlem/status')).hasKey; } catch { }
    loaded = true;
  }
  const save = () => bb.data.save({ opts: o }).catch(() => { });

  // the post's own web address: the file itself (not a page), from a site whose links last
  function linkFor(p) {
    for (const l of p.links || []) {
      if (SHORT_LIVED.has(l.site)) continue;
      for (const u of [l.fileurl, l.source]) {
        if (!u || !/^https?:\/\//i.test(u) || EXPIRING.test(u) || !FILE_EXT.test(u)) continue;
        return u;
      }
    }
    return '';
  }
  function commandsFor(p, url) {
    const ext = ((url.split(/[?#]/)[0].match(/\.([a-z0-9]+)$/i) || [])[1] || p.ext || '').toLowerCase();
    if (/^(mp4|webm|m4v|mov)$/.test(ext)) return ['videoOverlay', 'liveWallpaper'];      // CtrlEm's popup for a video is the video overlay
    if (ext === 'gif') return ['popupImage', 'liveWallpaper', 'changeWallpaper'];
    return ['popupImage', 'changeWallpaper'];
  }

  // CtrlEm's user data, read loosely (its names can differ a little)
  const pick = (u, ...ks) => { for (const k of ks) if (u && u[k] != null && u[k] !== '') return u[k]; return ''; };
  function normUser(u) {
    if (u && typeof u === 'object' && u.user && typeof u.user === 'object') u = u.user;
    if (u && typeof u === 'object' && u.data && typeof u.data === 'object' && !Array.isArray(u.data)) u = u.data;
    if (!u || typeof u !== 'object') return null;
    const code = String(pick(u, 'controlCode', 'control_code', 'code')).toUpperCase();
    return {
      code, name: String(pick(u, 'username', 'displayName', 'name') || code),
      online: typeof u.isOnline === 'boolean' ? u.isOnline : typeof u.online === 'boolean' ? u.online : undefined,
      allowApi: typeof u.allowApiCommands === 'boolean' ? u.allowApiCommands : undefined,
      likes: String(pick(u, 'profileLikes', 'likes')), limits: String(pick(u, 'profileLimits', 'limits')), notes: String(pick(u, 'profileNotes', 'notes')),
    };
  }
  function listOf(d) {
    if (Array.isArray(d)) return d;
    if (d && typeof d === 'object') for (const k of ['users', 'data', 'items', 'results', 'online']) if (Array.isArray(d[k])) return d[k];
    return [];
  }
  // which of our commands their devices allow (null = we can't tell, so all are tried)
  function allowed(enabled) {
    const devs = enabled && Array.isArray(enabled.devices) ? enabled.devices : null;
    if (!devs || !devs.length) return null;
    const set = new Set();
    for (const d of devs) {
      if (!d || d.enabledCommands == null) return null;        // a device that allows every command
      if (Array.isArray(d.enabledCommands)) d.enabledCommands.forEach(c => set.add(String(c)));
    }
    return set;
  }
  const info = {};       // code -> { user, allow, at }
  async function lookUp(code, force) {
    const c = info[code];
    if (c && !force && Date.now() - c.at < 60e3) return c;
    const r = await post('/api/ctrlem/user', { code });
    if (!r.ok) throw new Error(r.error || 'Could not look them up.');
    return info[code] = { user: normUser(r.user) || { code, name: code }, allow: allowed(r.enabled), at: Date.now() };
  }

  function keyRow() {
    return `<div class="ce-row"><label class="ce-lbl">API key</label>
      <input type="password" id="ceKey" class="ce-wide" placeholder="${hasKey ? 'Saved (type to replace it)' : 'Your CtrlEm API key (ctrlem.com › Dashboard › API Key)'}" autocomplete="new-password" spellcheck="false">
      <button class="btn" id="ceKeySave">Save</button><a href="#" id="ceKeyHelp" class="small">Where is it?</a></div>`;
  }
  function bindKey(m, after) {
    $('#ceKeySave', m).onclick = async () => {
      const v = $('#ceKey', m).value.trim();
      const r = await post('/api/ctrlem/key', { key: v });
      if (!r.ok) { msg(m, r.error || 'Could not save the key.'); return; }
      hasKey = !!r.hasKey; bb.toast(v ? 'CtrlEm API key saved' : 'CtrlEm API key removed'); after();
    };
    $('#ceKeyHelp', m).onclick = e => { e.preventDefault(); bb.toast('On ctrlem.com: log in with Discord › Dashboard › API Key › Copy. Keep it secret: it lets anyone send as you.'); bb.openUrl('https://ctrlem.com/'); };
  }
  function msg(m, t, ok) { const e = $('#ceMsg', m); if (e) { e.textContent = t; e.classList.toggle('ok', !!ok); } }
  const dot = on => `<span class="ce-dot ${on ? 'online' : ''}" title="${on === undefined ? '' : on ? 'Online' : 'Offline'}"></span>`;
  function about(u) {
    const parts = [];
    if (u.allowApi === false) parts.push('<b>They don\'t allow API commands right now</b>, so nothing will arrive.');
    if (u.online === false) parts.push('Offline right now.');
    if (u.likes) parts.push('<b>Likes:</b> ' + esc(u.likes));
    if (u.limits) parts.push('<b>Limits:</b> ' + esc(u.limits));
    if (u.notes) parts.push('<b>Notes:</b> ' + esc(u.notes));
    return parts.length ? `<div class="ce-about">${parts.join('\n')}</div>` : '';
  }

  // ---------------- the main window (top button): mass sending, and your people + key
  let tab = 'send';
  async function openMain(which) {
    await load();
    if (which) tab = which;
    if (!hasKey) tab = 'people';
    const m = bb.modal(`<div class="ce">
      <div class="ce-head"><span class="ce-ico">${ICON}</span><div><h2>CtrlEm</h2>
        <div class="small">Send posts to people on CtrlEm. They choose what arrives: only people who allow API commands get anything.</div></div></div>
      <div class="ce-row"><div class="seg" id="ceTabs"><button data-t="send">Send many</button><button data-t="people">People &amp; key</button></div></div>
      <div id="ceBody"></div>
      <div id="ceMsg" class="ce-msg"></div>
      <div class="actions"><button class="btn" id="ceClose">Close</button></div></div>`);
    m.classList.add('wide');
    mainModal = m;
    $('#ceClose', m).onclick = () => bb.closeModal();
    const draw = () => {
      $$('#ceTabs button', m).forEach(b => { b.classList.toggle('on', b.dataset.t === tab); b.onclick = () => { tab = b.dataset.t; msg(m, ''); draw(); }; });
      if (tab === 'people') drawPeople(m); else drawMass(m);
    };
    draw();
  }
  const openPeople = () => openMain('people');

  // ---------------- choosing who: your people as chips (click to pick), Clear, and "+ Add" (a control code, or search who's online)
  let onlineCache = null;
  async function onlineUsers(force) {
    if (onlineCache && !force && Date.now() - onlineCache.at < 60e3) return onlineCache.users;
    const r = await post('/api/ctrlem/users');
    if (!r.ok) throw new Error(r.error || 'Could not ask CtrlEm who is online.');
    onlineCache = { at: Date.now(), users: listOf(r.data).map(normUser).filter(u => u && u.code) };
    return onlineCache.users;
  }
  function addPerson(code, name) { if (!o.people.some(x => x.code === code)) { o.people.push({ code, name: name || code }); save(); } }
  // box: where it draws; sel: a Set of control codes; onChange: called after the picks change
  function whoPicker(box, sel, onChange) {
    let open = false, find = '';
    const changed = () => { o.lastTo = Array.from(sel); save(); if (onChange) onChange(); };
    const draw = () => {
      box.innerHTML = `<div class="ce-chips">${o.people.map(x => `<button class="ce-chip ${sel.has(x.code) ? 'on' : ''}" data-c="${esc(x.code)}" title="${esc(x.code)}">${dot(info[x.code] && info[x.code].user.online)}${esc(x.name)}</button>`).join('')}
          <button class="ce-chip ce-add" data-a="add">${open ? '− Close' : '+ Add someone'}</button>${sel.size ? `<button class="ce-chip ce-clear" data-a="clear">Clear (${sel.size})</button>` : ''}</div>
        ${open ? `<div class="ce-addbox"><div class="ce-row"><input class="ce-wide" id="ceFind" placeholder="Search who's online by name, or type a control code" spellcheck="false" maxlength="40">
          <button class="btn ce-small" data-a="code">Add this code</button></div><div class="ce-list" id="ceFound"><div class="small">Loading who's online…</div></div></div>` : ''}`;
      $$('[data-c]', box).forEach(b => b.onclick = () => { const c = b.dataset.c; sel.has(c) ? sel.delete(c) : sel.add(c); b.classList.toggle('on', sel.has(c)); drawClear(); changed(); });
      $('[data-a="add"]', box).onclick = () => { open = !open; draw(); };
      const cl = $('[data-a="clear"]', box); if (cl) cl.onclick = () => { sel.clear(); draw(); changed(); };
      if (open) {
        const inp = $('#ceFind', box); inp.value = find; inp.focus();
        const list = async force => {
          const fb = $('#ceFound', box); if (!fb) return;
          let users;
          try { users = await onlineUsers(force); } catch (e) { fb.innerHTML = `<div class="small ce-bad">${esc(e.message)}</div>`; return; }
          const f = find.trim().toLowerCase();
          const hits = users.filter(u => !f || u.name.toLowerCase().includes(f) || u.code.toLowerCase().includes(f)).slice(0, 40);
          fb.innerHTML = hits.length ? '' : `<div class="small">${f ? 'Nobody online matches. If you have their control code, type it and press Add this code.' : 'Nobody online right now.'}</div>`;
          hits.forEach(u => {
            const row = document.createElement('div');
            row.className = 'ce-person';
            const have = o.people.some(x => x.code === u.code);
            row.innerHTML = `${dot(u.online !== false)}<span class="ce-name">${esc(u.name)}</span><span class="ce-code">${esc(u.code)}</span>${u.allowApi === false ? '<span class="small">doesn\'t allow API</span>' : ''}<span class="grow"></span><button class="btn ce-small">${have ? (sel.has(u.code) ? 'Picked' : 'Pick') : 'Add'}</button>`;
            $('button', row).onclick = () => { addPerson(u.code, u.name); sel.add(u.code); info[u.code] = info[u.code] || { user: u, allow: null, at: 0 }; draw(); changed(); };
            row.onclick = e => { if (e.target.closest('button')) return; if (!row.nextElementSibling || !row.nextElementSibling.classList.contains('ce-about')) row.insertAdjacentHTML('afterend', about(u) || '<div class="ce-about">No profile notes.</div>'); };
            fb.appendChild(row);
          });
        };
        inp.oninput = () => { find = inp.value; list(false); };
        const addCode = async () => {
          const code = find.trim().toUpperCase();
          if (!/^[A-Z0-9]{3,12}$/.test(code)) { bb.toast('A control code is 3-12 letters and numbers.'); return; }
          try { const r = await lookUp(code, true); addPerson(code, r.user.name); sel.add(code); find = ''; draw(); changed(); }
          catch (e) { bb.toast(e.message); }
        };
        $('[data-a="code"]', box).onclick = addCode;
        inp.onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); addCode(); } };
        list(false);
      }
      // online dots, one quick look each
      o.people.forEach(x => { if (!info[x.code]) lookUp(x.code, false).then(() => { const d = $(`[data-c="${x.code}"] .ce-dot`, box); if (d) d.classList.toggle('online', !!info[x.code].user.online); if (onChange) onChange(); }).catch(() => { }); });
    };
    const drawClear = () => { const cl = $('[data-a="clear"]', box); if (cl) { if (!sel.size) cl.remove(); else cl.textContent = `Clear (${sel.size})`; } else if (sel.size) draw(); };
    draw();
  }
  const startTo = () => new Set((o.lastTo || []).filter(c => o.people.some(x => x.code === c)));

  // ---------------- sending pace: CtrlEm allows 20 commands a minute, for all tabs together (one every 3 s at most)
  let lastAny = 0, chain = Promise.resolve();
  const sleep = (ms_, job) => new Promise(res => { const end = Date.now() + ms_; const tick = () => (job && job.stop) || Date.now() >= end ? res() : setTimeout(tick, 200); tick(); });
  function slot(job) {
    const p = chain.then(async () => { const w = 3100 - (Date.now() - lastAny); if (w > 0) await sleep(w, job); lastAny = Date.now(); });
    chain = p.catch(() => { });
    return p;
  }
  // one command to one person (waits for its turn); retries once when CtrlEm says to slow down
  async function sendOne(code, cmd, url, job) {
    await slot(job);
    if (job && job.stop) return { ok: false, error: 'Stopped.', stopped: true };
    let r = await post('/api/ctrlem/send', { code, command: cmd, url }).catch(() => ({ ok: false, error: 'Could not reach BooruWare.' }));
    const rate = !r.ok && /Try again in (\d+)/.exec(r.error || '');
    if (rate) {
      if (job) { job.wait = 'CtrlEm limit: waiting ' + rate[1] + ' s'; refresh(); }
      await sleep((+rate[1] + 1) * 1000, job);
      if (job) job.wait = '';
      if (!(job && job.stop)) { await slot(job); r = await post('/api/ctrlem/send', { code, command: cmd, url }).catch(() => ({ ok: false, error: 'Could not reach BooruWare.' })); }
    }
    return r;
  }

  // ---------------- mass sending: one tab per way of sending, each with its own search, ticked posts and progress
  const fits = (p, cmd) => { const u = linkFor(p); return !!u && commandsFor(p, u).includes(cmd); };
  const TABS = Object.keys(COMMANDS);
  const st = {};
  TABS.forEach(c => st[c] = { q: '', order: 'random', results: [], pick: new Map(), shown: 150, searched: false, job: null });
  const shared = { sites: null, to: null, pause: 5, cmd: 'popupImage' };
  function sendable() { return bb.sites().filter(s => s.site !== 'local' && !SHORT_LIVED.has(s.site)); }
  const busy = () => TABS.filter(c => st[c].job && st[c].job.running);
  let mainModal = null;
  // everything that shows progress: the open window (its tabs and the current tab's bar) and the little status in the corner
  function refresh() {
    const m = mainModal && document.body.contains(mainModal) && $('#ceCmd', mainModal) ? mainModal : null;
    if (m) {
      $$('#ceCmd button', m).forEach(b => {
        const j = st[b.dataset.c].job, run = !!(j && j.running);
        b.classList.toggle('busy', run);
        const badge = $('.ce-badge', b);
        const txt = j ? (run ? `${j.sent + j.failed}/${j.total}` : '✓') : '';
        if (badge) badge.textContent = txt;
      });
      drawJob(m);
    }
    drawFloat();
  }
  function drawFloat() {
    let f = document.getElementById('ceFloat');
    const run = busy();
    const recent = TABS.filter(c => st[c].job && !st[c].job.running && Date.now() - st[c].job.ended < 8000);
    if (!run.length && !recent.length) { if (f) f.remove(); return; }
    if (!f) {
      f = document.createElement('button'); f.id = 'ceFloat'; f.title = 'CtrlEm: open the sending window';
      f.onclick = () => openMain('send');
      document.body.appendChild(f);
    }
    f.classList.toggle('done', !run.length);
    f.innerHTML = `<span class="ce-float-ico">${ICON}</span>` + run.concat(recent).map(c => { const j = st[c].job; return `<span class="ce-float-job"><b>${COMMANDS[c].name}</b> ${j.running ? `${j.sent + j.failed}/${j.total}` : 'done'}</span>`; }).join('');
    if (!run.length) setTimeout(drawFloat, 8200);
  }
  function drawMass(m) {
    const body = $('#ceBody', m);
    if (!hasKey) { body.innerHTML = '<div class="small ce-hint">First save your API key under <b>People &amp; key</b>.</div>'; return; }
    const sites = sendable();
    if (!shared.to) shared.to = startTo();
    const cmd = shared.cmd, s = st[cmd];
    const siteOn = x => !shared.sites || shared.sites.has(x);
    body.innerHTML = `
      <div class="ce-row"><div class="seg ce-tabs" id="ceCmd">${TABS.map(c => `<button data-c="${c}" title="${esc(COMMANDS[c].title)}">${COMMANDS[c].name}<span class="ce-badge"></span></button>`).join('')}</div></div>
      <div class="ce-row"><label class="ce-lbl">Sites</label><div class="ce-chips">${sites.length ? sites.map(x => `<button class="ce-chip ${siteOn(x.site) ? 'on' : ''}" data-s="${esc(x.site)}">${esc(x.name)} <span>${x.count}</span></button>`).join('') : '<span class="small">No posts from sites with lasting links yet.</span>'}</div></div>
      <div class="ce-row"><label class="ce-lbl">Search</label><input id="ceQ" class="ce-wide" placeholder="Tags, like the library search (empty = everything)" spellcheck="false">
        <select id="ceOrder"><option value="random">Random</option><option value="lib">Library order</option></select><button class="btn" id="ceGo">Search</button></div>
      <div class="ce-row ce-top"><label class="ce-lbl">To</label><div id="ceTo" class="ce-who"></div></div>
      <div class="ce-row"><label class="ce-lbl">Pause</label><span class="small">one send every</span>
        <input type="number" id="cePause" min="3" max="600" class="ce-num"> <span class="small">seconds</span><span style="flex:1"></span>
        <button class="btn primary" id="ceStart">Send ${esc(COMMANDS[cmd].name.toLowerCase())}s</button><button class="btn hidden" id="ceStop">Stop</button></div>
      <div id="ceJob" class="ce-job hidden"></div>
      <div id="ceRes"></div>`;
    $$('#ceCmd button', m).forEach(b => { b.classList.toggle('on', b.dataset.c === cmd); b.onclick = () => { shared.cmd = b.dataset.c; msg(m, ''); drawMass(m); }; });
    $$('.ce-chips [data-s]', m).forEach(b => b.onclick = () => {
      if (!shared.sites) shared.sites = new Set(sites.map(x => x.site));
      shared.sites.has(b.dataset.s) ? shared.sites.delete(b.dataset.s) : shared.sites.add(b.dataset.s);
      b.classList.toggle('on', shared.sites.has(b.dataset.s));
    });
    whoPicker($('#ceTo', m), shared.to, () => drawCount(m));
    const q = $('#ceQ', m); q.value = s.q; q.oninput = () => s.q = q.value;
    try { bb.tagSuggest(q); } catch { }
    q.onkeydown = e => { if (e.key === 'Enter' && !e.defaultPrevented) { e.preventDefault(); search(m); } };
    const od = $('#ceOrder', m); od.value = s.order; od.onchange = () => { s.order = od.value; if (s.searched) search(m); };
    const pz = $('#cePause', m); pz.value = shared.pause; pz.onchange = () => { shared.pause = Math.max(3, Math.min(600, Math.round(+pz.value) || 3)); pz.value = shared.pause; };
    $('#ceGo', m).onclick = () => search(m);
    $('#ceStart', m).onclick = () => startJob(m, cmd);
    $('#ceStop', m).onclick = () => { if (st[cmd].job) { st[cmd].job.stop = true; refresh(); } };
    drawResults(m); refresh();
  }
  function search(m) {
    const cmd = shared.cmd, s = st[cmd];
    const sites = sendable().map(x => x.site).filter(x => !shared.sites || shared.sites.has(x));
    if (!sites.length) { msg(m, 'Pick at least one site.'); return; }
    let res = bb.search({ scope: 'all', query: s.q.trim(), sites }).filter(p => fits(p, cmd));
    if (s.order === 'random') for (let i = res.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [res[i], res[j]] = [res[j], res[i]]; }
    s.results = res; s.shown = 150; s.searched = true;       // what's ticked stays ticked across searches
    msg(m, '');
    drawResults(m);
  }
  function drawCount(m) {
    const c = $('#ceCount', m); if (!c) return;
    const s = st[shared.cmd], n = s.pick.size, people = shared.to ? shared.to.size : 0;
    c.textContent = `${s.results.length} found · ${n} ticked to send${people > 1 && n ? ' to each of ' + people + ' people (' + n * people + ' sends)' : ''}`;
  }
  function drawResults(m) {
    const box = $('#ceRes', m); if (!box) return;
    const cmd = shared.cmd, s = st[cmd];
    const head = `<div class="ce-row"><span id="ceCount" class="small"></span><span style="flex:1"></span>${s.searched && s.results.length ? '<button class="btn ce-small" id="ceAll">Tick all shown</button>' : ''}${s.pick.size ? `<button class="btn ce-small" id="ceNone">Untick all (${s.pick.size})</button>` : ''}</div>`;
    if (!s.searched) box.innerHTML = head + '<div class="small ce-hint">Search to see the posts that can be sent this way, then click the ones you want to tick them (Shift+click ticks a range). Each tab keeps its own ticked posts, so you can line up popups and a wallpaper at the same time.</div>';
    else if (!s.results.length) box.innerHTML = head + `<div class="small ce-hint">Nothing found that can be sent as ${esc(COMMANDS[cmd].name.toLowerCase())}. ${cmd === 'videoOverlay' ? 'Video overlay needs videos.' : cmd === 'liveWallpaper' ? 'Live wallpaper needs GIFs or videos.' : cmd === 'changeWallpaper' ? 'Wallpaper needs pictures.' : ''}</div>`;
    else box.innerHTML = head + `<div class="ce-grid">${s.results.slice(0, s.shown).map((p, i) => `<div class="ce-tile ${s.pick.has(p.key) ? 'on' : ''}" data-i="${i}"><img src="${esc(p.thumb)}" loading="lazy" alt="">${p.type !== 'image' ? `<span class="ce-type">${p.type === 'video' ? 'VIDEO' : 'GIF'}</span>` : ''}<span class="ce-check">✓</span></div>`).join('')}</div>
      ${s.results.length > s.shown ? `<div class="ce-row"><button class="btn" id="ceMore">Show more (${s.results.length - s.shown} left)</button></div>` : ''}`;
    let lastI = -1;
    const grid = $('.ce-grid', box);
    if (grid) grid.onclick = e => {
      const tile = e.target.closest('.ce-tile'); if (!tile) return;
      const i = +tile.dataset.i, tick = !s.pick.has(s.results[i].key);
      const from = e.shiftKey && lastI >= 0 ? Math.min(lastI, i) : i, to = e.shiftKey && lastI >= 0 ? Math.max(lastI, i) : i;
      for (let k = from; k <= to; k++) { const p = s.results[k]; tick ? s.pick.set(p.key, p) : s.pick.delete(p.key); const el = $(`.ce-tile[data-i="${k}"]`, box); if (el) el.classList.toggle('on', tick); }
      lastI = i; drawCount(m);
      const nb = $('#ceNone', box);
      if (s.pick.size && !nb) drawResults(m); else if (nb) { if (!s.pick.size) nb.remove(); else nb.textContent = `Untick all (${s.pick.size})`; }
    };
    const all = $('#ceAll', box); if (all) all.onclick = () => { s.results.slice(0, s.shown).forEach(p => s.pick.set(p.key, p)); drawResults(m); };
    const none = $('#ceNone', box); if (none) none.onclick = () => { s.pick.clear(); drawResults(m); };
    const more = $('#ceMore', box); if (more) more.onclick = () => { s.shown += 150; drawResults(m); };
    drawCount(m);
  }
  function drawJob(m) {
    const box = $('#ceJob', m); if (!box) return;
    const j = st[shared.cmd].job, running = !!(j && j.running);
    const sb = $('#ceStart', m), sp = $('#ceStop', m);
    if (sb) sb.classList.toggle('hidden', running); if (sp) sp.classList.toggle('hidden', !running);
    if (!j) { box.classList.add('hidden'); return; }
    box.classList.remove('hidden');
    const pct = j.total ? Math.round((j.sent + j.failed) / j.total * 100) : 0;
    box.innerHTML = `<div class="ce-jobline"><b>${running ? (j.stop ? 'Stopping…' : 'Sending ' + esc(COMMANDS[shared.cmd].name.toLowerCase()) + 's…') : j.stopped ? 'Stopped' : 'Done'}</b> ${j.sent} sent${j.failed ? ', ' + j.failed + ' not sent' : ''} of ${j.total}${j.wait ? ' · ' + esc(j.wait) : ''}</div>
      <div class="ce-bar ${running ? 'run' : ''}"><i style="width:${pct}%"></i></div>${j.note ? `<div class="small ce-note">${esc(j.note)}</div>` : ''}`;
  }
  async function startJob(m, cmd) {
    const s = st[cmd];
    if (s.job && s.job.running) return;
    const people = o.people.filter(x => shared.to && shared.to.has(x.code));
    if (!people.length) { msg(m, 'Pick who to send to.'); return; }
    const list = Array.from(s.pick.values());
    if (!list.length) { msg(m, s.searched ? 'Click the posts you want to send first.' : 'Search first.'); return; }
    msg(m, '');
    const gap = Math.max(3, shared.pause) * 1000;
    const job = s.job = { running: true, stop: false, stopped: false, sent: 0, failed: 0, total: list.length * people.length, note: '', wait: '', dropped: new Set(), ended: 0 };
    s.pick.clear();                // they're on their way; this tab is free to line up the next batch
    drawResults(m); refresh();
    let last = 0;
    outer: for (const p of list) {
      const url = linkFor(p);
      for (const who of people) {
        if (job.stop) break outer;
        if (job.dropped.has(who.code)) { job.total--; refresh(); continue; }
        const wait = gap - (Date.now() - last);
        if (last && wait > 0) { job.wait = 'next in ' + Math.ceil(wait / 1000) + ' s'; refresh(); await sleep(wait, job); job.wait = ''; }
        if (job.stop) break outer;
        const r = await sendOne(who.code, cmd, url, job);
        if (r.stopped) break outer;
        last = Date.now();
        if (r.ok) job.sent++;
        else {
          job.failed++; job.note = who.name + ': ' + (r.error || 'not sent');
          // a key problem stops everything; someone who doesn't allow it is skipped from now on
          if (/API key/i.test(r.error || '')) job.stop = true;
          else if (/not allowed|don't allow|wasn't found|switched off/i.test(r.error || '')) { job.dropped.add(who.code); job.note += ' (skipped from now on)'; }
        }
        refresh();
      }
    }
    job.stopped = job.stop; job.running = false; job.wait = ''; job.ended = Date.now();
    o.last = { code: people[0].code, cmd }; save();
    refresh();
    bb.toast(`CtrlEm ${COMMANDS[cmd].name.toLowerCase()}s: ${job.sent} sent${job.failed ? ', ' + job.failed + ' not sent' : ''}`);
  }

  function drawPeople(m) {
    const body = $('#ceBody', m);
    body.innerHTML = keyRow() + (hasKey ? `
      <div class="ce-sec"><h3>Your people</h3>
        <div class="ce-list" id="ceMine">${o.people.length ? '' : '<div class="small">Nobody yet. Add someone by their control code, or from who\'s online.</div>'}</div>
        <div class="ce-row"><input id="ceAdd" class="ce-wide" placeholder="Their control code" spellcheck="false" maxlength="12"><button class="btn" id="ceAddBtn">Add</button></div></div>
      <div class="ce-sec"><h3>Online on CtrlEm</h3><div class="ce-row"><button class="btn" id="ceOnline">Show who's online</button></div><div class="ce-list" id="ceList"></div></div>` : '');
    bindKey(m, () => drawPeople(m));
    if (!hasKey) return;
    const mine = $('#ceMine', m);
    o.people.forEach((p, i) => {
      const row = document.createElement('div');
      row.className = 'ce-person';
      row.innerHTML = `${dot(info[p.code] && info[p.code].user.online)}<span class="ce-name">${esc(p.name)}</span><span class="ce-code">${esc(p.code)}</span><span class="grow"></span><button class="ce-x" title="Remove">✕</button>`;
      row.onclick = async e => {
        if (e.target.closest('.ce-x')) { o.people.splice(i, 1); save(); drawPeople(m); return; }
        msg(m, 'Looking them up...', true);
        try { const r = await lookUp(p.code, true); row.insertAdjacentHTML('afterend', about(r.user) || '<div class="ce-about">No profile notes.</div>'); row.onclick = null; msg(m, ''); }
        catch (er) { msg(m, er.message); }
      };
      mine.appendChild(row);
    });
    const add = async () => {
      const code = $('#ceAdd', m).value.trim().toUpperCase();
      if (!/^[A-Z0-9]{3,12}$/.test(code)) { msg(m, 'A control code is 3-12 letters and numbers.'); return; }
      if (o.people.some(p => p.code === code)) { msg(m, 'Already in your list.'); return; }
      msg(m, 'Looking them up...', true);
      try { const r = await lookUp(code, true); o.people.push({ code, name: r.user.name || code }); save(); drawPeople(m); msg(m, 'Added ' + (r.user.name || code) + '.', true); }
      catch (er) { msg(m, er.message); }
    };
    $('#ceAddBtn', m).onclick = add;
    $('#ceAdd', m).onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); add(); } };
    $('#ceOnline', m).onclick = async () => {
      msg(m, 'Asking CtrlEm...', true);
      const r = await post('/api/ctrlem/users').catch(() => ({ ok: false, error: 'Could not reach BooruWare.' }));
      if (!r.ok) { msg(m, r.error); return; }
      const users = listOf(r.data).map(normUser).filter(u => u && u.code);
      msg(m, users.length + ' online.', true);
      const list = $('#ceList', m); list.innerHTML = '';
      users.forEach(u => {
        const row = document.createElement('div');
        row.className = 'ce-person';
        const have = o.people.some(p => p.code === u.code);
        row.innerHTML = `${dot(u.online !== false)}<span class="ce-name">${esc(u.name)}</span><span class="ce-code">${esc(u.code)}</span>${u.allowApi === false ? '<span class="small">no API</span>' : ''}<span class="grow"></span>${have ? '<span class="small">in your list</span>' : '<button class="btn ce-small">Add</button>'}`;
        const b = $('button', row);
        if (b) b.onclick = e => { e.stopPropagation(); o.people.push({ code: u.code, name: u.name }); save(); drawPeople(m); };
        row.onclick = e => { if (e.target.closest('button')) return; if (!row.nextElementSibling || !row.nextElementSibling.classList.contains('ce-about')) row.insertAdjacentHTML('afterend', about(u) || '<div class="ce-about">No profile notes.</div>'); };
        list.appendChild(row);
      });
    };
  }

  // ---------------- sending one post (viewer button, right-click): who, and how (only the ways that fit this post)
  async function openSend(p) {
    await load();
    const url = linkFor(p);
    if (!url) { bb.toast('This post has no lasting web link to send (local file, or a site whose links expire).'); return; }
    const cmds = commandsFor(p, url);
    let cmd = cmds.includes(o.last.cmd) ? o.last.cmd : cmds[0];
    const sel = startTo();
    const m = bb.modal(`<div class="ce">
      <div class="ce-head"><span class="ce-ico">${ICON}</span><div><h2>Send to CtrlEm</h2>
        <div class="small">Only arrives for people who allow API commands and this one.</div></div></div>
      <div class="ce-preview"><img src="${esc(p.thumb)}" alt=""><div><div class="small"><b>${p.type === 'video' ? 'Video' : p.type === 'gif' ? 'GIF' : 'Picture'}</b></div><div class="ce-link" title="What CtrlEm will download">${esc(url)}</div></div></div>
      <div id="ceBody"></div>
      <div id="ceMsg" class="ce-msg"></div>
      <div class="actions"><button class="btn" id="ceClose">Close</button><button class="btn primary" id="ceSend">Send</button></div></div>`);
    $('#ceClose', m).onclick = () => bb.closeModal();
    const sendBtn = $('#ceSend', m);
    const drawCmds = () => {
      const box = $('#ceHow', m); if (!box) return;
      // what their CtrlEm allows (when everyone picked has said); a way nobody picked allows is greyed out
      const allows = Array.from(sel).map(c => info[c] && info[c].allow).filter(a => a);
      const off = c => allows.length > 0 && allows.length === sel.size && allows.every(a => !a.has(c));
      box.innerHTML = cmds.map(c => `<button data-c="${c}" class="${c === cmd ? 'on' : ''} ${off(c) ? 'off' : ''}" title="${esc(COMMANDS[c].title)}${off(c) ? ' (switched off on their side)' : ''}">${COMMANDS[c].name}</button>`).join('');
      $$('button', box).forEach(b => b.onclick = () => { cmd = b.dataset.c; drawCmds(); });
      sendBtn.disabled = !sel.size;
      sendBtn.textContent = sel.size > 1 ? `Send to ${sel.size} people` : 'Send';
      const ab = $('#ceAbout', m);
      if (ab) ab.innerHTML = sel.size === 1 && info[Array.from(sel)[0]] ? about(info[Array.from(sel)[0]].user) : '';
    };
    const draw = () => {
      const body = $('#ceBody', m);
      if (!hasKey) { body.innerHTML = keyRow(); bindKey(m, draw); sendBtn.disabled = true; return; }
      body.innerHTML = `<div class="ce-row ce-top"><label class="ce-lbl">To</label><div id="ceTo" class="ce-who"></div></div>
        <div id="ceAbout"></div>
        <div class="ce-row"><label class="ce-lbl">As</label><div class="seg ce-cmds" id="ceHow"></div></div>`;
      whoPicker($('#ceTo', m), sel, drawCmds);
      drawCmds();
    };
    sendBtn.onclick = async () => {
      const people = o.people.filter(x => sel.has(x.code));
      if (!people.length) { msg(m, 'Pick who to send to.'); return; }
      sendBtn.disabled = true; msg(m, 'Sending...', true);
      const done = [], bad = [];
      for (const who of people) {
        const r = await sendOne(who.code, cmd, url, null);
        (r.ok ? done : bad).push(who.name + (r.ok ? '' : ': ' + (r.error || 'not sent')));
      }
      sendBtn.disabled = false;
      o.last = { code: people[0].code, cmd }; save();
      if (bad.length) msg(m, (done.length ? 'Sent to ' + done.join(', ') + '. ' : '') + 'Not sent: ' + bad.join('; '));
      else { msg(m, 'Sent to ' + done.join(', ') + ' as ' + COMMANDS[cmd].name.toLowerCase() + '.', true); bb.toast('Sent to ' + (done.length > 1 ? done.length + ' people' : done[0])); }
    };
    draw();
  }

  bb.addTopButton({ title: 'CtrlEm: send posts to people on CtrlEm', icon: ICON, onClick: () => openMain() });
  bb.addPostAction({
    label: 'Send to CtrlEm…', title: 'Send to CtrlEm', icon: ICON,
    show: p => !!linkFor(p),
    run: p => openSend(p),
  });
  bb.addHelp({
    title: 'CtrlEm',
    html: `<p><b>What it does:</b> sends a post to someone on <b>CtrlEm</b> as a popup image, wallpaper, video overlay or live wallpaper, from the viewer (the screen button) or a post's right-click menu. Only on the PC.</p>
      <p><b>Sending many:</b> the CtrlEm window has a tab for each way of sending (popup image, wallpaper, video overlay, live wallpaper). Pick the sites, search with tags like the library search, pick who to send to, and click the posts you want to tick them (Shift+click for a range). Each tab keeps its own ticked posts and its own progress, so popups and a wallpaper can go out at the same time; a tab that's sending glows. It runs in the background: close the window and keep browsing, a small status in the corner shows how far it is (click it to open the window). All tabs together stay under CtrlEm's limit of 20 commands a minute. Someone who doesn't allow it is skipped for the rest.</p>
      <p><b>Setting up:</b> on ctrlem.com, log in with Discord, open your Dashboard and copy your <b>API key</b>. Paste it in the CtrlEm window (the top-bar button). It's kept encrypted on this PC and only ever sent to CtrlEm. Treat it like a password; if it was ever shown somewhere, press Regenerate on CtrlEm and save the new one. Then add people by their control code, or from who's online.</p>
      <p><b>They decide:</b> CtrlEm only delivers to people who have switched on API/script access, and only the commands they allow. Their likes, limits and notes show before you send. CtrlEm allows 20 commands a minute.</p>
      <p><b>Which posts:</b> CtrlEm downloads the post from the site it came from, so nothing of yours is uploaded. That means a post needs a lasting web link: booru downloads have one (Danbooru, Gelbooru, Rule34, e621 and so on), and Get Real downloads from Wallhaven, Civitai, EliteBabes and PMVHaven made from now on. Your own local files, and Redgifs, Hypnotube and Pornhub posts (their links expire), can't be sent, so the button doesn't show for them. Posts kept closed by Paywall can't be sent. With Censor on, what's sent is the original post. Pictures may need to be under about 5 MB for a popup.</p>`,
  });
});
