/* Censor - addon for BooruWare
   Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.

   Censors the explicit parts of pictures (drawn / anime art) with mosaic, blur or black bars. BooruWare itself
   censors the pictures before sending them (grid, viewer, previews, Goon Controller, phones), so it can't be
   skipped inside BooruWare. The detector (deepghs anime_censor_detection, MIT licence) runs here, in BooruWare's
   window on the PC, and checks each picture once in the background. */
'use strict';
BB.addon('censor', bb => {
  const esc = bb.esc;
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
  const ICON = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="18" height="18" rx="3"/><path d="M3 9h18M3 15h18M9 3v18M15 3v18"/></svg>';
  const get = u => fetch(u, { headers: { 'X-BB': '1' }, cache: 'no-store' }).then(r => r.json());
  const post = (u, b) => fetch(u, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body: JSON.stringify(b || {}) }).then(r => r.json());
  const n = x => Number(x).toLocaleString();
  const DEF = { on: false, style: 'mosaic', labels: [true, true, true], threshold: 0.24, pad: 15, unchecked: 'blur', moving: 'show', thorough: true };
  const LABELS = ['Nipples', 'Penises', 'Vulvas'];
  let c = Object.assign({}, DEF);
  let st = null;

  async function status() { try { st = await get('/api/censor/status'); } catch { st = null; } return st; }
  async function saveCfg(reload) {
    await bb.data.save(c);
    document.body.classList.toggle('cz-moving', c.on && c.moving === 'blur');
    if (reload) { bb.toast('Applying…'); setTimeout(() => location.reload(), 600); }
  }

  // ---------------------------------------------------------------- the window
  async function open() {
    await status();
    const m = bb.modal('<div class="cz" id="czPanel"></div>');
    $('#modal').classList.add('wide');
    draw(m);
  }
  function draw(m) {
    const p = $('#czPanel', m); if (!p || !st) { if (p) p.innerHTML = '<p>Could not reach BooruWare.</p>'; return; }
    const pc = bb.local;
    const head = `<div class="cz-head"><span class="cz-ico">${ICON}</span><div><h2>Censor</h2>
      <div class="small">Covers the explicit parts of pictures (made for drawn and anime art) with mosaic, blur or black bars. Also in thumbnails, previews, Goon Controller and on phones.</div></div></div>`;
    if (!st.ready) {
      const parts = st.parts.filter(x => !x.have), models = st.models;
      const total = sel => parts.reduce((a, x) => a + +x.mb, 0) + (models.find(x => x.id === sel && !x.have) ? +models.find(x => x.id === sel).mb : 0);
      p.innerHTML = head + `
        <div class="cz-sec"><h3>One-time download</h3>
        <p class="small">Censor needs two parts, downloaded once and kept in <b>${esc(st.folder)}</b> (${esc((st.folder || '').slice(0, 2))} drive):</p>
        <ul class="small cz-list">${parts.map(x => `<li>${esc(x.name)}: about <b>${esc(x.mb)} MB</b></li>`).join('')}
          <li>The detector, choose one:
            <label class="check"><input type="radio" name="czModel" value="fast" checked> Fast: about <b>${esc(models.find(x => x.id === 'fast').mb)} MB</b> (good for most PCs)</label>
            <label class="check"><input type="radio" name="czModel" value="accurate"> More accurate: about <b>${esc(models.find(x => x.id === 'accurate').mb)} MB</b> (a bit slower)</label></li></ul>
        <p class="small">From cdn.jsdelivr.net (Microsoft's ONNX Runtime Web) and huggingface.co (deepghs, anime_censor_detection). Total: about <b id="czTotal">${total('fast').toFixed(0)} MB</b>.</p>
        <div class="cz-row">${pc ? `<button class="btn primary" id="czGet" ${st.busy ? 'disabled' : ''}>Download</button>` : '<span class="small">Set it up on the PC.</span>'}<span class="small" id="czMsg">${esc(st.msg || '')}</span></div></div>
        <div class="actions"><button class="btn" id="czClose">Close</button></div>`;
      $$('input[name=czModel]', m).forEach(r => r.onchange = () => { $('#czTotal', m).textContent = total(r.value).toFixed(0); });
      const g = $('#czGet', m);
      if (g) g.onclick = async () => {
        g.disabled = true;
        await post('/api/censor/setup', { model: ($('input[name=czModel]:checked', m) || {}).value || 'fast' });
        const wait = async () => { await status(); if (!$('#czPanel', m)) return; if (st.busy) { $('#czMsg', m).textContent = st.msg; setTimeout(wait, 1000); } else draw(m); };
        wait();
      };
      $('#czClose', m).onclick = () => bb.closeModal();
      return;
    }
    const pct = st.total ? Math.round(st.checked / st.total * 100) : 100;
    p.innerHTML = head + `
      <div class="cz-row cz-onrow"><span class="switch ${c.on ? 'on' : ''}" id="czOn" role="switch" tabindex="0"><i></i></span><b>${c.on ? 'Censoring is on' : 'Censoring is off'}</b></div>
      <div class="cz-sec"><h3>How</h3>
        <div class="cz-row"><div class="seg" id="czStyle"><button data-v="mosaic">Mosaic</button><button data-v="blur">Blur</button><button data-v="bars">Black bars</button></div></div>
        <div class="cz-row">${LABELS.map((l, i) => `<label class="check"><input type="checkbox" data-l="${i}" ${c.labels[i] ? 'checked' : ''}> ${l}</label>`).join('')}</div>
        <div class="cz-grid">
          <label>Sensitivity</label><span><input type="range" id="czTh" min="0.12" max="0.6" step="0.01" value="${c.threshold}"> <span class="small" id="czThV"></span></span>
          <label>Extra margin</label><span><input type="range" id="czPad" min="0" max="50" step="1" value="${c.pad}"> <span class="small" id="czPadV">${c.pad}%</span></span>
          <label>Not checked yet</label><span><select id="czUn"><option value="blur">Blur the whole picture until it's checked</option><option value="show">Show it as it is until it's checked</option></select></span>
          <label>Videos and GIFs</label><span><select id="czMov"><option value="show">Show them (they aren't censored in parts yet)</option><option value="blur">Blur them completely</option></select></span>
        </div>
      </div>
      <div class="cz-sec"><h3>Checking</h3>
        <p class="small">Each picture is checked once, here on the PC, while BooruWare's window is open. What's on screen goes first.</p>
        <div class="cz-row"><div class="seg" id="czDepth"><button data-v="1">Thorough</button><button data-v="0">Quick</button></div>
          <span class="small">${c.thorough !== false ? 'Each picture is also looked at in four parts: finds more, takes about 5 times as long.' : 'One look per picture: fastest, misses more small spots.'}</span></div>
        <div class="cz-bar"><i style="width:${pct}%"></i></div>
        <div class="cz-row"><span class="small"><b>${n(st.checked)}</b> of <b>${n(st.total)}</b> pictures checked${st.checked < st.total ? (paused() ? ' · paused' : running ? ' · checking…' : '') : ' · all done'}</span>
          <span class="cz-gap"></span>${pc ? `<button class="btn" id="czPause">${paused() ? 'Continue checking' : 'Pause checking'}</button><button class="btn" id="czAgain">Check all again…</button>` : ''}</div>
        <p class="small" id="czErr">${esc(lastError)}</p>
      </div>
      <div class="actions"><button class="btn" id="czClose">Close</button></div>`;
    $('#czUn', m).value = c.unchecked; $('#czMov', m).value = c.moving;
    const thv = () => $('#czThV', m).textContent = c.threshold < 0.2 ? 'covers the most (more mistakes)' : c.threshold < 0.3 ? 'balanced' : c.threshold > 0.42 ? 'only clear cases' : 'fewer mistakes';
    thv();
    if (!pc) { $$('#czPanel input, #czPanel select, #czPanel .seg button, #czOn', m).forEach(x => { x.disabled = true; x.style.pointerEvents = 'none'; }); }
    $('#czOn', m).onclick = () => { c.on = !c.on; saveCfg(true); };
    $$('#czStyle button', m).forEach(b => { b.classList.toggle('on', b.dataset.v === c.style); b.onclick = () => { c.style = b.dataset.v; saveCfg(c.on); draw(m); }; });
    $$('input[data-l]', m).forEach(x => x.onchange = () => { c.labels[+x.dataset.l] = x.checked; saveCfg(c.on); });
    $('#czTh', m).oninput = e => { c.threshold = +e.target.value; thv(); };
    $('#czTh', m).onchange = () => saveCfg(c.on);
    $('#czPad', m).oninput = e => { c.pad = +e.target.value; $('#czPadV', m).textContent = c.pad + '%'; };
    $('#czPad', m).onchange = () => saveCfg(c.on);
    $('#czUn', m).onchange = e => { c.unchecked = e.target.value; saveCfg(c.on); };
    $('#czMov', m).onchange = e => { c.moving = e.target.value; saveCfg(c.on); };
    $$('#czDepth button', m).forEach(b => { b.classList.toggle('on', (b.dataset.v === '1') === (c.thorough !== false)); b.onclick = () => { c.thorough = b.dataset.v === '1'; bb.data.save(c); draw(m); }; });
    const pz = $('#czPause', m); if (pz) pz.onclick = () => { setPaused(!paused()); if (!paused()) kick(); draw(m); };
    const ag = $('#czAgain', m); if (ag) ag.onclick = async () => {
      if (!confirm('Check every picture again? Do this after updating Censor, switching detector, or switching between Thorough and Quick.')) return;
      await post('/api/censor/forget'); await status(); kick(); draw(m);
    };
    $('#czClose', m).onclick = () => bb.closeModal();
    clearInterval(drawT);
    drawT = setInterval(async () => { if (!$('#czPanel', m)) { clearInterval(drawT); return; } if (document.activeElement && /INPUT|SELECT/.test(document.activeElement.tagName)) return; await status(); draw(m); }, 4000);
  }
  let drawT = 0;

  // ---------------------------------------------------------------- the checker (PC only)
  const paused = () => { try { return localStorage.getItem('cz-paused') === '1'; } catch { return false; } };
  const setPaused = v => { try { localStorage.setItem('cz-paused', v ? '1' : '0'); } catch { } };
  let session = null, loading = null, running = false, lastError = '';
  const SIZE = 640;

  function loadScript(src) {
    return new Promise((res, rej) => { const s = document.createElement('script'); s.src = src; s.onload = res; s.onerror = () => rej(new Error('could not load ' + src)); document.head.appendChild(s); });
  }
  async function getSession() {
    if (session) return session;
    if (loading) return loading;
    loading = (async () => {
      if (!window.ort) await loadScript(bb.fileUrl('runtime/ort.wasm.min.js'));
      ort.env.wasm.numThreads = 1;
      ort.env.wasm.proxy = false;
      ort.env.wasm.wasmPaths = bb.fileUrl('runtime/');
      session = await ort.InferenceSession.create(bb.fileUrl(st.model), { executionProviders: ['wasm'], graphOptimizationLevel: 'all' });
      return session;
    })();
    try { return await loading; } finally { loading = null; }
  }
  const canvas = document.createElement('canvas'); canvas.width = SIZE; canvas.height = SIZE;
  const cx = canvas.getContext('2d', { willReadFrequently: true });

  // one picture -> the spots found: [x1, y1, x2, y2 (0 to 1), kind, score]
  // The detector sees 640 x 640. A tall or wide picture (a comic strip of several panels) or a very big one is also
  // looked at in overlapping square pieces, so small details aren't lost when it's squeezed into that square.
  async function detect(blob) {
    const bmp = await createImageBitmap(blob);
    const W = bmp.width, H = bmp.height;
    const all = await pass(bmp, 0, 0, W, H, W, H);           // the whole picture
    const side = Math.min(W, H), long = Math.max(W, H);
    if (c.thorough !== false && long / side <= 1.5 && side <= 1800 && side >= 500) {
      // thorough: also four overlapping quarters (each about 60% of the picture), for small or partly hidden spots
      const tw = Math.round(W * 0.6), th = Math.round(H * 0.6);
      for (const [x, y] of [[0, 0], [W - tw, 0], [0, H - th], [W - tw, H - th]]) {
        if (paused()) break;
        (await pass(bmp, x, y, tw, th, W, H)).forEach(b => all.push(b));
      }
    }
    if (long / side > 1.5 || side > 1800) {
      // squares as big as the short side (or smaller for very big pictures), overlapping by a quarter
      const t = Math.max(512, Math.min(side, 1600)), step = Math.round(t * 0.75);
      const xs = [], ys = [];
      for (let x = 0; ; x += step) { xs.push(Math.min(x, W - t)); if (x + t >= W) break; }
      for (let y = 0; ; y += step) { ys.push(Math.min(y, H - t)); if (y + t >= H) break; }
      let pieces = 0;
      for (const y of ys) for (const x of xs) {
        if (pieces++ >= 40) break;                             // at most 40 pieces (about 8 panels tall at full detail)
        if (paused()) break;
        (await pass(bmp, Math.max(0, x), Math.max(0, y), Math.min(t, W), Math.min(t, H), W, H)).forEach(b => all.push(b));
      }
    }
    bmp.close && bmp.close();
    return merge(all);
  }
  // one look: a part of the picture (sx, sy, sw, sh) fitted into 640 x 640 with its shape kept (grey borders, like the
  // detector was trained); boxes come back as parts of the whole picture
  async function pass(bmp, sx, sy, sw, sh, W, H) {
    const sc = SIZE / Math.max(sw, sh), dw = sw * sc, dh = sh * sc, ox = (SIZE - dw) / 2, oy = (SIZE - dh) / 2;
    cx.fillStyle = 'rgb(114,114,114)';
    cx.fillRect(0, 0, SIZE, SIZE);
    cx.drawImage(bmp, sx, sy, sw, sh, ox, oy, dw, dh);
    const px = cx.getImageData(0, 0, SIZE, SIZE).data, A = SIZE * SIZE;
    const data = new Float32Array(3 * A);
    for (let i = 0, j = 0; i < A; i++, j += 4) { data[i] = px[j] / 255; data[A + i] = px[j + 1] / 255; data[2 * A + i] = px[j + 2] / 255; }
    const s = await getSession();
    const out = (await s.run({ [s.inputNames[0]]: new ort.Tensor('float32', data, [1, 3, SIZE, SIZE]) }))[s.outputNames[0]];
    const cl = v => Math.max(0, Math.min(1, v));
    return post_(out.data, out.dims).map(b => [cl((sx + (b[0] - ox) / sc) / W), cl((sy + (b[1] - oy) / sc) / H), cl((sx + (b[2] - ox) / sc) / W), cl((sy + (b[3] - oy) / sc) / H), b[4], b[5]])
      .filter(b => b[2] - b[0] > 0.0005 && b[3] - b[1] > 0.0005);
  }
  // the same spot found in several pieces: the best one stays
  function merge(list) {
    list.sort((a, b) => b[5] - a[5]);
    const keep = [];
    for (const b of list) { if (keep.length >= 60) break; if (keep.every(k => iou(k, b) <= 0.45 && !inside(b, k))) keep.push(b); }
    return keep.map(b => b.map((v, i) => i === 4 ? v : Math.round(v * 10000) / 10000));
  }
  // a box almost completely inside another one (a piece's cut-off view of the same spot)
  function inside(a, b) {
    const ix = Math.max(0, Math.min(a[2], b[2]) - Math.max(a[0], b[0])), iy = Math.max(0, Math.min(a[3], b[3]) - Math.max(a[1], b[1]));
    const area = (a[2] - a[0]) * (a[3] - a[1]);
    return area > 0 && ix * iy / area > 0.85;
  }
  // YOLO output: [1, 4 + classes, boxes] (or [1, boxes, 4 + classes]); boxes are centre x, y, width, height in 640 space
  function post_(o, dims) {
    const C = 3;
    let N, at;
    if (dims[1] === 4 + C) { N = dims[2]; at = (f, i) => o[f * N + i]; }
    else { N = dims[1]; at = (f, i) => o[i * (4 + C) + f]; }
    const found = [];
    for (let i = 0; i < N; i++) {
      let best = -1, sc = 0;
      for (let k = 0; k < C; k++) { const v = at(4 + k, i); if (v > sc) { sc = v; best = k; } }
      if (sc < 0.12) continue;                         // kept from 0.12, so the sensitivity can be changed later without checking again
      const x = at(0, i), y = at(1, i), w = at(2, i), h = at(3, i);
      found.push([x - w / 2, y - h / 2, x + w / 2, y + h / 2, best, sc]);
    }
    // overlapping boxes: the best one stays
    found.sort((a, b) => b[5] - a[5]);
    const keep = [];
    for (const b of found) {
      if (keep.length >= 40) break;
      if (keep.every(k => iou(k, b) <= 0.5)) keep.push(b);
    }
    return keep;
  }
  function iou(a, b) {
    const ix = Math.max(0, Math.min(a[2], b[2]) - Math.max(a[0], b[0])), iy = Math.max(0, Math.min(a[3], b[3]) - Math.max(a[1], b[1]));
    const inter = ix * iy, u = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter;
    return u > 0 ? inter / u : 0;
  }

  async function run() {
    if (running || !bb.local) return;
    running = true;
    try {
      while (true) {
        if (paused() || document.hidden || document.body.classList.contains('bb-overlay')) break;
        if (!st || !st.ready) break;
        const first = bb.visibleKeys().slice(0, 40).join(',');
        let todo;
        try { todo = (await get('/api/censor/todo?n=6&first=' + encodeURIComponent(first))).keys || []; } catch { break; }
        if (!todo.length) break;
        for (const k of todo) {
          if (paused() || document.hidden) break;
          let boxes;
          try {
            const r = await fetch('/api/censor/raw?k=' + encodeURIComponent(k), { headers: { 'X-BB': '1' }, cache: 'no-store' });
            if (!r.ok) continue;
            boxes = await detect(await r.blob());
          } catch (e) {
            lastError = 'Last problem: ' + (e && e.message ? e.message : e);
            if (!session) { bb.log('Censor could not start the detector: ' + lastError); throw e; }
            boxes = [[0, 0, 1, 1, 0, 1], [0, 0, 1, 1, 1, 1], [0, 0, 1, 1, 2, 1]];    // a picture that can't be read is covered completely
          }
          await post('/api/censor/result', { k, boxes });
          bb.refreshThumb(k);
          await new Promise(res => setTimeout(res, 25));
        }
      }
    } catch { }
    running = false;
  }
  function kick() { if (!running) run(); }

  // ---------------------------------------------------------------- start
  bb.data.get().then(async d => {
    if (d && typeof d === 'object') c = Object.assign({}, DEF, d, { labels: Array.isArray(d.labels) && d.labels.length === 3 ? d.labels : DEF.labels });
    document.body.classList.toggle('cz-moving', c.on && c.moving === 'blur');
    bb.addTopButton({ title: 'Censor', icon: ICON, onClick: open });
    await status();
    if (bb.local && st && st.ready) {
      setTimeout(kick, 4000);
      setInterval(kick, 30000);
      document.addEventListener('visibilitychange', () => { if (!document.hidden) setTimeout(kick, 1500); });
      bb.on('library-loaded', () => setTimeout(kick, 3000));
    }
  }).catch(() => { });

  bb.addHelp({
    title: 'Censor',
    html: `<p><b>What it does:</b> covers nipples, penises and vulvas in pictures with mosaic, blur or black bars (choose which, and how). BooruWare censors the pictures itself before showing them anywhere: the grid, the viewer, previews, Goon Controller and phones.</p>
      <p><b>How it knows where:</b> a detector made for drawn and anime art (deepghs anime_censor_detection) checks each picture once, on the PC, in the background while BooruWare's window is open. Pictures still waiting can be shown blurred until they're checked. Real photos are recognised less well.</p>
      <p><b>Videos and GIFs</b> aren't censored in parts yet: show them, or blur them completely.</p>
      <p><b>Setting up:</b> the first time, Censor downloads the AI runtime (about 11 MB) and the detector (about 12 or 45 MB) into data\\addons\\censor.</p>`
  });
});
