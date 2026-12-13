/* Goon Controller - addon for BooruWare
   Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.

   Timed sessions: a background slideshow and popups (pictures, GIFs, videos, text)
   from a BooruWare folder, a tag search or chosen sites, with five modes and
   narrators (audio clips in data\addons\goon-controller\Narrators\<name>\), and optional subliminals:
   a spiral overlay plus text / picture flashes with sounds (packs in data\addons\goon-controller\Subliminals\<name>\). */
'use strict';
BB.addon('goon-controller', bb => {
  const esc = bb.esc;
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
  const rand = (a, b) => a + Math.random() * (b - a);
  const pick = arr => arr[Math.floor(Math.random() * arr.length)];

  // ---------------------------------------------------------------- modes
  // spawn: seconds between popups · max: popups on screen · life: seconds a popup stays
  // size: popup size (share of the screen) · bg: seconds between background changes
  // talk: seconds of quiet between narrator clips · video/gif: chance of each popup type
  // textEvery: seconds between text popups (they come on top of the picture/video popups, one at a time)
  const MODES = {
    calm:    { name: 'Calm',    spawn: [7, 12],  max: 2,  life: [9, 13], size: [0.28, 0.40], bg: 22, talk: [40, 80], video: 0.08, gif: 0.15, textEvery: [30, 45] },
    normal:  { name: 'Normal',  spawn: [4, 7],   max: 4,  life: [8, 12], size: [0.30, 0.46], bg: 15, talk: [25, 50], video: 0.18, gif: 0.20, textEvery: [20, 32] },
    spicy:   { name: 'Spicy',   spawn: [2, 4],   max: 7,  life: [7, 11], size: [0.32, 0.52], bg: 10, talk: [15, 35], video: 0.28, gif: 0.24, textEvery: [14, 24] },
    intense: { name: 'Intense', spawn: [0.8, 2], max: 12, life: [6, 10], size: [0.34, 0.58], bg: 6,  talk: [8, 20],  video: 0.38, gif: 0.26, textEvery: [9, 16] },
  };
  const MODE_KEYS = ['calm', 'normal', 'spicy', 'intense', 'custom'];
  const SLIDE_SECS = { calm: 15, normal: 10, spicy: 6, intense: 3.5 };   // slideshow: seconds per picture
  // at most this many video / GIF popups at once, and videos with sound. Light mode (phones, tablets, slower PCs) uses less.
  const FULL_LIMITS = { video: 3, gif: 4, sound: 2, popups: 99 };
  const LIGHT_LIMITS = { video: 2, gif: 2, sound: 1, popups: 6 };
  const LOW_DEVICE = !bb.local || (navigator.deviceMemory && navigator.deviceMemory <= 4) || matchMedia('(hover: none)').matches;
  let LIMITS = FULL_LIMITS;
  // light mode is chosen per device (the PC and a phone can differ); not chosen yet = follow the device
  const lightOn = () => { let v = null; try { v = localStorage.getItem('gc-light'); } catch { } return v === null ? !!LOW_DEVICE : v === '1'; };
  const DEFAULT_CUSTOM = { every: 5, max: 5, size: 45, video: 20, gif: 20, textEvery: 20, bg: 14, talk: 35, life: 10 };
  const defaults = {
    kind: 'popups',                         // 'popups' | 'slideshow' | 'video'
    videoKey: '', useVideoLength: false,
    advance: 'auto',                        // slideshow: 'auto' | 'manual' (you go to the next one yourself)
    lenMode: 'minutes', untilTime: '',      // 'until' = the session ends at a clock time
    source: 'folder', folder: 'fav', subfolders: true, tags: '', sites: [],
    mode: 'normal', minutes: 10, customMinutes: 15, narrator: 'random',
    fullscreen: true, videoSound: true, duck: true, volume: 0.8, ratings: ['e', 'q', 's', 'u'], custom: Object.assign({}, DEFAULT_CUSTOM),
    imgClose: 'mode', imgSecs: 10,          // pictures/GIFs: 'mode' (the mode decides) | 'after' | 'never'
    vidClose: 'mode', vidSecs: 15,          // videos: 'mode' | 'after' | 'end' (when the video has played once) | 'never'
    skipOdd: true,                          // slideshow: leave out posts far too tall or wide for the screen
    closeBtn: false, locked: false, lockSecs: 30, blur: 0, panicClose: false,
    throne: true, throneNoticeSeen: false,  // open the creator's Throne page after a completed session
    sub: null,                              // subliminals (see DEFAULT_SUB)
  };
  // subliminals: a spiral over the session and quick text / picture flashes (with a sound) from a pack
  const DEFAULT_SUB = {
    on: false, warned: false, pack: '',
    spiral: true, style: 'classic', color: '#ff5f8f', opacity: 30, turn: 8, dir: 'cw', pulse: true,
    text: true, images: true, imgFrom: 'pack', flashMs: 250, every: 'mode', everySecs: 6,
    sound: 'pack', soundVol: 0.9,
    bgAudio: 'pack', bgVol: 0.35,           // subliminal audio through the whole session: 'pack' | 'hum' | 'off'
  };
  let cfg = Object.assign({}, defaults);
  bb.data.get().then(d => { cfg = Object.assign({}, defaults, d.cfg || {}); cfg.custom = Object.assign({}, DEFAULT_CUSTOM, cfg.custom || {}); cfg.sub = Object.assign({}, DEFAULT_SUB, cfg.sub || {}); }).catch(() => { });
  cfg.sub = Object.assign({}, DEFAULT_SUB);
  const saveCfg = () => bb.data.save({ cfg }).catch(() => { });

  function modeParams(key) {
    if (key !== 'custom') return MODES[key] || MODES.normal;
    const c = cfg.custom;
    return {
      name: 'Custom', spawn: [c.every * 0.7, c.every * 1.3], max: c.max, life: [c.life * 0.8, c.life * 1.2],
      size: [c.size / 100 * 0.75, c.size / 100], bg: c.bg, talk: [c.talk * 0.6, c.talk * 1.4],
      video: c.video / 100, gif: c.gif / 100, textEvery: c.textEvery > 0 ? [c.textEvery * 0.8, c.textEvery * 1.2] : null,
    };
  }
  // "until a time": the next moment the clock shows hh:mm (today, or tomorrow if that has passed)
  function endAtFrom(hhmm) {
    const m = /^(\d{1,2}):(\d{2})$/.exec(hhmm || ''); if (!m) return 0;
    const d = new Date(); d.setHours(+m[1], +m[2], 0, 0);
    if (d.getTime() <= Date.now() + 30000) d.setDate(d.getDate() + 1);
    return d.getTime();
  }
  const needMs = () => cfg.lenMode === 'until' ? endAtFrom(cfg.untilTime) - Date.now() : cfg.minutes * 60000;
  const inWords = ms => { const t = Math.round(ms / 60000); return t >= 60 ? Math.floor(t / 60) + ' h ' + (t % 60) + ' min' : t + ' min'; };
  const fmtDur = sec => { sec = Math.round(sec); return Math.floor(sec / 60) + ':' + String(sec % 60).padStart(2, '0'); };

  // ---------------------------------------------------------------- narrators
  const AUDIO = /\.(mp3|ogg|oga|opus|wav|m4a|aac|flac)$/i;
  const IMAGE = /\.(png|jpe?g|jfif|gif|webp|avif|bmp)$/i;
  async function loadNarrators() {
    const files = await bb.files('Narrators');
    const list = {};
    // files directly in the Narrators folder are shared: used with every narrator (and with none)
    const shared = { lineFiles: [], closeFiles: [], startImg: [], goodbyeImg: [], lockImg: [] };
    for (const f of files) {
      const parts = f.p.split('/');           // Narrators/<name>/[mode/]file
      if (parts.length === 2) {
        const low = f.name.toLowerCase(), url = bb.fileUrl(f.p);
        if (/\.txt$/.test(low)) (/^close/.test(low) ? shared.closeFiles : shared.lineFiles).push(url);
        else if (IMAGE.test(low)) {
          if (/^start/.test(low)) shared.startImg.push(url);
          else if (/^(goodbye|bye|end)/.test(low)) shared.goodbyeImg.push(url);
          else if (/^lock/.test(low)) shared.lockImg.push(url);
        }
        continue;
      }
      if (parts.length < 3) continue;
      const name = parts[1];
      const n = list[name] = list[name] || { name, start: [], goodbye: [], clips: [], cues: [], locked: [], startImg: [], goodbyeImg: [], lockImg: [], lineFiles: [], closeFiles: [] };
      const sub = parts.length > 3 ? parts[2].toLowerCase() : '';
      const mode = MODE_KEYS.includes(sub) ? sub : '';
      const low = f.name.toLowerCase();
      const url = bb.fileUrl(f.p);
      if (AUDIO.test(low)) {
        const cue = low.match(/^(\d+)\s*(s|sec|secs|second|seconds|m|min|mins|minute|minutes)(?=[\s_\-.]|$)/);
        if (/^start/.test(low)) n.start.push({ url, mode });
        else if (/^(goodbye|bye|end)/.test(low)) n.goodbye.push({ url, mode });
        else if (/^lock/.test(low)) n.locked.push({ url, mode });
        else if (cue) n.cues.push({ url, mode, at: +cue[1] * (cue[2][0] === 'm' ? 60 : 1) });   // "10sec_1" = plays when 10 seconds are left
        else {
          const m = low.match(/^([1-5])[\s_\-.]/);
          n.clips.push({ url, mode, weight: [16, 8, 4, 2, 1][(m ? +m[1] : 1) - 1] });
        }
      } else if (IMAGE.test(low)) {
        if (/^start/.test(low)) n.startImg.push(url);
        else if (/^(goodbye|bye|end)/.test(low)) n.goodbyeImg.push(url);
        else if (/^lock/.test(low)) n.lockImg.push(url);
      } else if (/\.txt$/.test(low)) (/^close/.test(low) ? n.closeFiles : n.lineFiles).push(url);
    }
    const out = Object.values(list).sort((a, b) => a.name.localeCompare(b.name));
    out.shared = shared;
    return out;
  }
  async function readLines(urls) {
    const lines = [];
    for (const u of urls) {
      // \n (or /n) inside a line starts a new line in the popup
      try { (await (await fetch(u)).text()).split(/\r?\n/).map(x => x.trim().replace(/\s*(\\n|\/n)\s*/g, '\n')).filter(x => x.trim()).forEach(x => lines.push(x)); } catch { }
    }
    return lines;
  }

  // ---------------------------------------------------------------- subliminals
  // seconds between flashes per mode (locked mode: more often). Never more than 2 flashes a second.
  const FLASH_EVERY = { calm: [10, 16], normal: [6, 10], spicy: [3.5, 6], intense: [1.5, 3], custom: [6, 10] };
  const FLASH_GAP_MIN = 500;
  const BUILTIN_WORDS = ['Relax', 'Deeper', 'Let go', 'Breathe', 'Focus', 'Sink', 'Watch the spiral', "Don't think", 'Good', 'Drop', 'Give in', 'Empty', 'Melt', 'Keep going'];
  // arms: how many spiral arms · turns: stripes from the middle to the edge · thin: thinner stripes
  const SPIRAL_STYLES = { classic: { arms: 2, turns: 7, thin: 0 }, single: { arms: 1, turns: 9, thin: 0 }, swirl: { arms: 4, turns: 6, thin: 0.35 } };
  // Subliminals/<pack>/: .txt = text flashes, pictures = picture flashes, audio = flash sounds
  // (audio starting with "text" only plays with text flashes, "image"/"img"/"pic" only with picture flashes)
  async function loadSubPacks() {
    const files = await bb.files('Subliminals');
    const list = {};
    for (const f of files) {
      const parts = f.p.split('/');            // Subliminals/<pack>/[...]/file
      if (parts.length < 3) continue;
      const name = parts[1];
      const p = list[name] = list[name] || { name, lineFiles: [], images: [], loops: [], sounds: { text: [], image: [], any: [] } };
      const low = f.name.toLowerCase(), url = bb.fileUrl(f.p);
      // subliminal audio for the whole session: a name starting with "loop", "background" or "ambient", or a "background" folder
      const inBg = parts.slice(2, -1).some(x => /^(background|loops?|ambient)$/i.test(x));
      if (AUDIO.test(low) && (inBg || /^(loop|background|bg[\s_\-.]|ambient)/.test(low))) p.loops.push(url);
      else if (/\.txt$/.test(low)) p.lineFiles.push(url);
      else if (IMAGE.test(low)) p.images.push(url);
      else if (AUDIO.test(low)) (/^text/.test(low) ? p.sounds.text : /^(image|img|pic)/.test(low) ? p.sounds.image : p.sounds.any).push(url);
    }
    return Object.values(list).sort((a, b) => a.name.localeCompare(b.name));
  }
  const packInfo = p => {
    const n = p.sounds.text.length + p.sounds.image.length + p.sounds.any.length;
    return `${p.lineFiles.length} text file${p.lineFiles.length === 1 ? '' : 's'} · ${p.images.length} picture${p.images.length === 1 ? '' : 's'} · ${n} flash sound${n === 1 ? '' : 's'} · ${p.loops.length} subliminal audio track${p.loops.length === 1 ? '' : 's'}`;
  };
  // the spiral is drawn once (pixel by pixel, with soft edges) and then only turned by the graphics card
  function drawSpiral(cv, px, style, color) {
    const sp = SPIRAL_STYLES[style] || SPIRAL_STYLES.classic;
    cv.width = cv.height = px;
    const ctx = cv.getContext('2d'), img = ctx.createImageData(px, px), d = img.data;
    const m = /^#?([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(color || '') || [0, 'ff', '5f', '8f'];
    const R = parseInt(m[1], 16), G = parseInt(m[2], 16), B = parseInt(m[3], 16);
    const c = px / 2, period = c / sp.turns, k = period / (2 * Math.PI) * 0.9, w = 2 * Math.PI / period;
    for (let y = 0, i = 0; y < px; y++) {
      const dy = y - c + 0.5;
      for (let x = 0; x < px; x++, i += 4) {
        const dx = x - c + 0.5, r = Math.sqrt(dx * dx + dy * dy);
        let a = (Math.sin(sp.arms * Math.atan2(dy, dx) + r * w) - sp.thin) * k + 0.5;
        a = a < 0 ? 0 : a > 1 ? 1 : a;
        if (r < period) a *= r / period;           // a soft middle instead of a noisy point
        d[i] = R; d[i + 1] = G; d[i + 2] = B; d[i + 3] = a * 255;
      }
    }
    ctx.putImageData(img, 0, 0);
  }
  // built-in sounds (in the addon's "sounds" folder): finger snap, click (both with a soft echo) and the hypnotic hum
  const SND = name => '/addons/goon-controller/sounds/' + name;
  let AC = null;
  const BUF = {};
  function audioCtx() {
    AC = AC || new (window.AudioContext || window.webkitAudioContext)();
    if (AC.state === 'suspended') AC.resume().catch(() => { });
    return AC;
  }
  function loadBuf(name) {
    if (!BUF[name]) BUF[name] = fetch(SND(name)).then(r => r.arrayBuffer()).then(b => audioCtx().decodeAudioData(b)).catch(e => { delete BUF[name]; throw e; });
    return BUF[name];
  }
  async function playBuiltin(kind, vol) {
    try {
      const buf = await loadBuf(kind === 'snap' ? 'snap.mp3' : 'click.mp3');
      const c = audioCtx(), src = c.createBufferSource(), g = c.createGain();
      src.buffer = buf; g.gain.value = vol * 1.4;
      src.connect(g); g.connect(c.destination);
      src.start();
    } catch { }
  }

  // ---------------------------------------------------------------- packs (the same packs as the GoonController program)
  // Packs\<pack>\popups\images|videos|text, popups\close.txt, wallpaper, audio, startstop, loading, goodbye
  // They come from the addon's own Packs folder and from any pack folders chosen in Settings › Goon Controller.
  const VIDEO = /\.(mp4|webm|m4v|mov)$/i;
  const PACK_DIRS = ['popups', 'wallpaper', 'audio', 'startstop', 'loading', 'goodbye', 'default'];
  let PACKS = [];
  const CUE_RX = /^(\d+)\s*(s|sec|secs|second|seconds|m|min|mins|minute|minutes)(?=[\s_\-.]|$)/;
  function addPackFiles(files, urlOf, rootName, where, packs) {
    const byName = {};
    for (const f of files) {
      const segs = f.rel.split('/');
      let name, sub;
      if (PACK_DIRS.includes(segs[0].toLowerCase())) { name = rootName; sub = segs; }      // the folder is one pack itself
      else { name = segs[0]; sub = segs.slice(1); }                                         // a folder full of packs
      if (sub.length < 2) continue;
      const key = where + '|' + name;
      const p = byName[key] = byName[key] || {
        id: key, name, where, items: [], lineFiles: [], closeFiles: [],
        narr: { name, start: [], stop: [], goodbye: [], clips: [], cues: [], locked: [], startImg: [], goodbyeImg: [], lockImg: [], lineFiles: [], closeFiles: [] },
      };
      const n = p.narr, dir = sub[0].toLowerCase(), low = f.name.toLowerCase(), url = urlOf(f.p);
      const item = type => p.items.push({ key: 'pack:' + url, type, url, preview: url, previewSmall: url, thumb: type === 'video' ? 'data:,' : url, file: name + '/' + sub.join('/'), wall: dir === 'wallpaper' });
      if (dir === 'popups') {
        const kind = sub.length > 2 ? sub[1].toLowerCase() : '';
        if (/special/.test(low)) continue;                       // the GoonController's "special" end popup isn't used here
        if (kind === 'images' && IMAGE.test(low)) item(/\.gif$/.test(low) ? 'gif' : 'image');
        else if (kind === 'videos' && VIDEO.test(low)) item('video');
        else if (kind === 'text' && /\.txt$/.test(low)) n.lineFiles.push(url);
        else if (sub.length === 2 && /^close.*\.txt$/.test(low)) n.closeFiles.push(url);
      } else if (dir === 'wallpaper' && IMAGE.test(low)) item('image');
      else if (dir === 'audio' && AUDIO.test(low)) {
        const m = low.match(/^([1-5])[\s_\-.]/);
        n.clips.push({ url, mode: '', weight: [16, 8, 4, 2, 1][(m ? +m[1] : 1) - 1] });
      } else if (dir === 'startstop' && AUDIO.test(low)) {
        const cue = low.match(CUE_RX), mk = low.match(/^(calm|normal|spicy|intense|custom)/);
        if (/^start/.test(low)) n.start.push({ url, mode: '' });
        else if (/^stop/.test(low)) n.stop.push(url);
        else if (/^(goodbye|bye|end)/.test(low)) n.goodbye.push({ url, mode: '' });
        else if (/^lock/.test(low)) n.locked.push({ url, mode: '' });
        else if (mk) n.start.push({ url, mode: mk[1] });           // a mode's own start sound
        else if (cue) n.cues.push({ url, mode: '', at: +cue[1] * (cue[2][0] === 'm' ? 60 : 1) });
      } else if (dir === 'loading' && IMAGE.test(low)) n.startImg.push(url);
      else if (dir === 'goodbye') {
        if (IMAGE.test(low)) n.goodbyeImg.push(url);
        else if (AUDIO.test(low)) n.goodbye.push({ url, mode: '' });
      }
    }
    for (const p of Object.values(byName)) if (p.items.length) packs.push(p);
  }
  async function loadPacks() {
    const packs = [];
    try {
      const files = (await bb.files('Packs')).map(f => Object.assign({}, f, { rel: f.p.split('/').slice(1).join('/') }));
      addPackFiles(files, p => bb.fileUrl(p), 'Packs', 'BooruWare', packs);
    } catch { }
    let folders = [];
    try { folders = await bb.extFolders(); } catch { }
    for (let i = 0; i < folders.length; i++) {
      if (!folders[i].exists) continue;
      try {
        const files = (await bb.extFiles(i)).map(f => Object.assign({}, f, { rel: f.p }));
        addPackFiles(files, p => bb.extUrl(i, p), folders[i].name, folders[i].name, packs);
      } catch { }
    }
    // the same pack name in two folders: show where each comes from
    const seen = {};
    packs.forEach(p => { seen[p.name] = (seen[p.name] || 0) + 1; });
    packs.forEach(p => { p.label = seen[p.name] > 1 ? `${p.name} (${p.where})` : p.name; });
    packs.sort((a, b) => a.label.localeCompare(b.label));
    return (PACKS = packs);
  }
  const packById = id => PACKS.find(p => p.id === id) || null;
  function packInfoText(p) {
    const n = { image: 0, gif: 0, video: 0, wall: 0 };
    p.items.forEach(i => { if (i.wall) n.wall++; else n[i.type]++; });
    const a = p.narr;
    return [`${n.image} pictures`, `${n.gif} GIFs`, `${n.video} videos`, n.wall ? `${n.wall} wallpapers` : '', a.clips.length ? `${a.clips.length} sounds` : '',
      a.start.length + a.goodbye.length + a.cues.length + a.locked.length ? 'start / end sounds' : '', a.lineFiles.length ? 'text popups' : ''].filter(Boolean).join(' · ');
  }

  // ---------------------------------------------------------------- content
  // content type: e = explicit, q = questionable, s = safe (and general), u = no rating
  const rateKey = r => r === 'e' || r === 'q' ? r : r === 's' || r === 'g' ? 's' : 'u';
  let RANDOM_PACK = null;
  function gatherItems(c) {
    let items;
    if (c.source === 'pack') {
      const p = c.pack === 'random' ? (RANDOM_PACK = RANDOM_PACK || (PACKS.length ? pick(PACKS) : null)) : packById(c.pack);
      return p ? p.items : [];                // packs have no ratings: everything in the pack is used
    }
    if (c.source === 'tags') items = bb.search({ scope: 'all', query: c.tags || '', allRatings: true });
    else if (c.source === 'sites') items = c.sites.length ? bb.search({ scope: 'all', sites: c.sites, allRatings: true }) : [];
    else {
      const scope = c.folder === 'fav' ? 'fav' : c.folder === 'all' ? 'all' : 'folder:' + c.folder;
      items = bb.search({ scope, subfolders: c.subfolders, allRatings: true });
    }
    return items.filter(i => c.ratings.includes(rateKey(i.rating)));
  }
  function countText(items) {
    const n = { image: 0, gif: 0, video: 0 };
    items.forEach(i => n[i.type]++);
    return `${items.length.toLocaleString()} posts · ${n.image} pictures · ${n.gif} GIFs · ${n.video} videos`;
  }

  // ---------------------------------------------------------------- the setup window
  async function openSetup() {
    let narrators = [];
    try { narrators = await loadNarrators(); } catch { }
    let packs = [];
    try { packs = await loadSubPacks(); } catch { }
    try { await loadPacks(); } catch { }
    RANDOM_PACK = null;
    const sc = cfg.sub;
    const folders = bb.folders();
    const hasUnrated = bb.search({ scope: 'all', allRatings: true }).some(i => !i.rating);
    const sites = bb.sites();
    const PRESETS = [1, 2, 5, 10, 20];
    function defaultUntil() { const d = new Date(Date.now() + 30 * 60000); return String(d.getHours()).padStart(2, '0') + ':' + String(Math.ceil(d.getMinutes() / 5) * 5 % 60).padStart(2, '0'); }
    const seg = (id, opts, val) => `<div class="seg gc-seg" id="${id}">${opts.map(([v, l]) => `<button data-v="${v}" class="${String(v) === String(val) ? 'on' : ''}">${l}</button>`).join('')}</div>`;
    const slider = (k, label, min, max, step, unit) => `<label class="gc-slider"><span>${label}</span><input type="range" data-c="${k}" min="${min}" max="${max}" step="${step}" value="${cfg.custom[k]}"><b data-v="${k}">${cfg.custom[k]}${unit}</b></label>`;
    const m = bb.modal(`<div class="gc-setup">
      <h2><span class="gc-logo">${ICON}</span> Goon Controller</h2>
      ${cfg.throneNoticeSeen ? '' : `<div class="gc-notice" id="gcNotice"><b>Good to know:</b> after every <b>completed</b> session (the timer reaches zero and the goodbye has finished), Goon Controller opens my support page on Throne in your browser. It never opens when you end a session early or use panic. You can switch this off at the bottom of this window, under <i>Session</i>.<div class="row" style="margin-top:8px"><button class="btn" id="gcNoticeOk">Got it</button></div></div>`}
      <div class="set-label">Session type</div>
      ${seg('gcKind', [['popups', 'Popups'], ['slideshow', 'Slideshow'], ['video', 'Video']], cfg.kind)}
      <p class="small gc-kind-help" id="gcKindHelp"></p>
      <div class="section"><div class="set-label">Content</div>
      ${seg('gcSource', [['folder', 'Folder'], ['tags', 'Tags'], ['sites', 'Sites'], ['pack', 'Pack']], cfg.source)}
      <div class="gc-src" data-src="folder">
        <div class="row"><select id="gcFolder">
          <option value="fav">♥ Favorites</option><option value="all">All posts</option>
          ${folders.map(f => `<option value="${esc(f.id)}">${esc(f.path)} (${f.count})</option>`).join('')}
        </select></div>
        <label class="check"><input type="checkbox" id="gcSub" ${cfg.subfolders ? 'checked' : ''}> Include the folders inside it</label>
      </div>
      <div class="gc-src" data-src="tags">
        <div class="row"><input type="text" id="gcTags" placeholder="e.g. red_hair -comic rating:e (same as the search box)" value="${esc(cfg.tags)}"></div>
      </div>
      <div class="gc-src" data-src="sites">
        <div class="gc-sites">${sites.map(x => `<label class="check"><input type="checkbox" value="${esc(x.site)}" ${cfg.sites.includes(x.site) ? 'checked' : ''}> <i style="background:${bb.siteInfo(x.site).color}"></i>${esc(x.name)} <span class="small">(${x.count})</span></label>`).join('')}</div>
      </div>
      <div class="gc-src" data-src="pack">
        <div class="row"><select id="gcPack">
          ${PACKS.length > 1 ? '<option value="random">Random pack</option>' : ''}
          ${PACKS.map(p => `<option value="${esc(p.id)}">${esc(p.label)}</option>`).join('')}
        </select>${bb.local ? '<button class="btn" id="gcPackFolders">Pack folders…</button>' : ''}</div>
        <p class="small" id="gcPackInfo"></p>
      </div>
      <div class="gc-opt" style="margin-top:10px" id="gcRatesRow"><span>Content type</span>
        <div class="gc-rates" id="gcRates">
          ${[['e', 'Explicit'], ['q', 'Questionable'], ['s', 'Safe'], ['u', 'No rating']].filter(([k]) => k !== 'u' || hasUnrated).map(([k, l]) => `<button data-r="${k}" class="rt ${cfg.ratings.includes(k) ? 'on' : ''}"><i></i>${l}</button>`).join('')}
        </div></div>
      <p class="small gc-count" id="gcCount"></p>
      </div>

      <div class="section" data-kind="video"><div class="set-label">Video</div>
        <p class="small">Pick the video that plays through the whole session (from the content above).</p>
        <div class="gc-vids" id="gcVids"></div>
        <p class="small" id="gcVidInfo"></p>
        <label class="check"><input type="checkbox" id="gcUseLen" ${cfg.useVideoLength ? 'checked' : ''}> Use the video's length as the session length</label>
      </div>

      <div class="section"><div class="set-label">Mode</div>
        ${seg('gcMode', MODE_KEYS.map(k => [k, k === 'custom' ? 'Custom' : MODES[k].name]), cfg.mode)}
        <div class="gc-custom ${cfg.mode === 'custom' ? '' : 'hidden'}" id="gcCustom">
          ${slider('every', 'New popup every', 0.5, 20, 0.5, ' s')}
          ${slider('max', 'Popups on screen (max)', 1, 20, 1, '')}
          ${slider('life', 'Popups stay for', 2, 30, 1, ' s')}
          ${slider('size', 'Popup size', 15, 80, 1, ' %')}
          ${slider('video', 'Videos', 0, 100, 1, ' %')}
          ${slider('gif', 'GIFs', 0, 100, 1, ' %')}
          ${slider('textEvery', 'Text popup about every (0 = off)', 0, 120, 1, ' s')}
          ${slider('bg', 'Background changes every', 2, 60, 1, ' s')}
          ${slider('talk', 'Narrator talks about every', 3, 120, 1, ' s')}
        </div>
      </div>

      <div class="section" id="gcLenSection"><div class="set-label">Session length</div>
        ${seg('gcMin', [[1, '1 min'], [2, '2 min'], [5, '5 min'], [10, '10 min'], [20, '20 min'], ['custom', 'Custom'], ['until', 'Until a time…']], cfg.lenMode === 'until' ? 'until' : PRESETS.includes(cfg.minutes) ? cfg.minutes : 'custom')}
        <div class="row ${cfg.lenMode !== 'until' && !PRESETS.includes(cfg.minutes) ? '' : 'hidden'}" id="gcMinRow" style="margin-top:8px"><input type="number" id="gcMinutes" min="1" max="600" value="${cfg.customMinutes}"><span>minutes</span></div>
        <div class="row ${cfg.lenMode === 'until' ? '' : 'hidden'}" id="gcUntilRow" style="margin-top:8px"><span style="flex:none">End at</span><input type="time" id="gcUntil" value="${esc(cfg.untilTime || defaultUntil())}"><span class="small" id="gcUntilInfo"></span></div>
        <p class="small ${cfg.lenMode === 'until' ? '' : 'hidden'}" id="gcUntilHelp">The countdown is set so the session ends at that time. Pausing doesn't move the end: the time you pause is taken off the countdown.</p>
      </div>

      <div class="section"><div class="set-label">Narrator</div>
        <div class="row"><select id="gcNarr">
          <option value="none">No narrator</option>
          <option value="pack">The pack's own sounds (with Pack content)</option>
          ${narrators.length ? `<option value="random">Random narrator</option>` : ''}
          ${narrators.map(n => `<option value="${esc(n.name)}">${esc(n.name)} (${n.clips.length + n.start.length + n.goodbye.length + n.cues.length + n.locked.length} clips)</option>`).join('')}
        </select>${bb.local ? '<button class="btn" id="gcOpenNarr">Open Narrators folder</button>' : ''}</div>
        ${narrators.length ? '' : '<p class="small">No narrators yet. Put audio in a folder per narrator inside the Narrators folder (see Settings › Goon Controller).</p>'}
        <label class="gc-slider"><span>Volume</span><input type="range" id="gcVol" min="0" max="1" step="0.05" value="${cfg.volume}"><b id="gcVolV">${Math.round(cfg.volume * 100)} %</b></label>
      </div>

      <div class="section" data-kind="popups"><div class="set-label">Popups</div>
        <div class="gc-opt"><span>Pictures & GIFs close</span>
          ${seg('gcImgClose', [['mode', 'As the mode decides'], ['after', 'After…'], ['never', 'Never (stay)']], cfg.imgClose)}
          <span class="gc-secs ${cfg.imgClose === 'after' ? '' : 'hidden'}" id="gcImgSecsBox"><input type="number" id="gcImgSecs" min="1" max="600" value="${cfg.imgSecs}"> seconds</span></div>
        <div class="gc-opt"><span>Videos close</span>
          ${seg('gcVidClose', [['mode', 'As the mode decides'], ['after', 'After…'], ['end', 'When the video ends'], ['never', 'Never (stay)']], cfg.vidClose)}
          <span class="gc-secs ${cfg.vidClose === 'after' ? '' : 'hidden'}" id="gcVidSecsBox"><input type="number" id="gcVidSecs" min="1" max="600" value="${cfg.vidSecs}"> seconds</span></div>
        <label class="check"><input type="checkbox" id="gcCloseBtn" ${cfg.closeBtn ? 'checked' : ''}> Close button on popups (bottom right)</label>
        <p class="small">Popups that never close stay until you close them (or the session ends). New popups only appear while there is room (the mode's “popups on screen”). At most ${FULL_LIMITS.video} videos and ${FULL_LIMITS.gif} GIFs are shown at once (${LIGHT_LIMITS.video} and ${LIGHT_LIMITS.gif} in light mode), and at most ${FULL_LIMITS.sound} videos play sound at the same time.</p>
      </div>

      <div class="section"><div class="set-label">Sound</div>
        <label class="check"><input type="checkbox" id="gcVSound" ${cfg.videoSound ? 'checked' : ''}> Videos play sound</label>
        <label class="check"><input type="checkbox" id="gcDuck" ${cfg.duck ? 'checked' : ''}> Make video sound quieter while the narrator talks</label>
      </div>

      <div class="section" data-kind="slideshow"><div class="set-label">Slideshow</div>
        ${seg('gcAdvance', [['auto', 'Automatic'], ['manual', 'Manual']], cfg.advance)}
        <p class="small">Manual: click or tap the screen (or press → or Enter) for the next picture or video. There is no going back. Videos repeat until you go on.</p>
        <label class="check"><input type="checkbox" id="gcSkipOdd" ${cfg.skipOdd ? 'checked' : ''}> Skip pictures and videos that are far too tall or too wide for the screen (they would only fill a thin strip)</label>
      </div>

      <div class="section"><div class="set-label">Subliminals</div>
        <label class="check"><input type="checkbox" id="gcSubOn" ${sc.on ? 'checked' : ''}> Subliminals: a hypnotic spiral and quick text / picture flashes on top of the session</label>
        <div class="gc-notice ${sc.on && !sc.warned ? '' : 'hidden'}" id="gcSubWarn"><b>⚠ Flashing and spinning effects.</b> Don't use subliminals if you, or anyone watching, has epilepsy or has ever had a seizure from flashing lights or patterns. Stop at once if you feel dizzy, sick or unwell. Flashes never come faster than 2 per second.<div class="row" style="margin-top:8px"><button class="btn" id="gcSubOk">I understand</button></div></div>
        <div id="gcSubBox" class="${sc.on ? '' : 'hidden'}">
          <div class="row" style="margin-top:6px"><select id="gcSubPack">
            <option value="">No pack (built-in words)</option>
            ${packs.length > 1 ? '<option value="random">Random pack</option>' : ''}
            ${packs.map(p => `<option value="${esc(p.name)}">${esc(p.name)}</option>`).join('')}
          </select>${bb.local ? '<button class="btn" id="gcOpenSub">Open Subliminals folder</button>' : ''}</div>
          <p class="small" id="gcSubPackInfo"></p>
          <div class="gc-subgrid">
            <div>
              <label class="check"><input type="checkbox" id="gcSpOn" ${sc.spiral ? 'checked' : ''}> Spiral overlay</label>
              ${seg('gcSpStyle', [['classic', 'Classic'], ['single', 'Single'], ['swirl', 'Swirl']], sc.style)}
              <div class="gc-colors"><span>Colour</span><input type="color" id="gcSpColor" value="${esc(sc.color)}">
                ${['#ff5f8f', '#8a6bff', '#ffffff', '#000000', '#3fd0ff'].map(c => `<button class="gc-sw" data-col="${c}" style="background:${c}" title="${c}"></button>`).join('')}</div>
              <label class="gc-slider"><span>Strength</span><input type="range" id="gcSpOp" min="5" max="70" step="1" value="${sc.opacity}"><b id="gcSpOpV">${sc.opacity} %</b></label>
              <label class="gc-slider"><span>One turn every</span><input type="range" id="gcSpTurn" min="2" max="20" step="0.5" value="${sc.turn}"><b id="gcSpTurnV">${sc.turn} s</b></label>
              ${seg('gcSpDir', [['cw', 'Clockwise'], ['ccw', 'Counter-clockwise']], sc.dir)}
              <label class="check"><input type="checkbox" id="gcSpPulse" ${sc.pulse ? 'checked' : ''}> Slowly fade in and out (breathing)</label>
            </div>
            <div class="gc-spiral-prev" id="gcSpPrev" title="Preview"><canvas></canvas></div>
          </div>
          <label class="check" style="margin-top:10px"><input type="checkbox" id="gcFlText" ${sc.text ? 'checked' : ''}> Text flashes</label>
          <label class="check"><input type="checkbox" id="gcFlImg" ${sc.images ? 'checked' : ''}> Picture flashes</label>
          <div class="gc-opt gc-indent" id="gcFlFromRow"><span>Pictures from</span>${seg('gcFlFrom', [['pack', 'The pack'], ['session', "This session's content"]], sc.imgFrom)}</div>
          <div class="gc-opt"><span>Each flash lasts</span>${seg('gcFlLen', [[100, 'Blink · 0.1 s'], [250, 'Short · 0.25 s'], [700, 'Readable · 0.7 s']], sc.flashMs)}</div>
          <div class="gc-opt"><span>How often</span>${seg('gcFlEvery', [['mode', 'As the mode decides'], ['custom', 'Every…']], sc.every)}
            <span class="gc-secs ${sc.every === 'custom' ? '' : 'hidden'}" id="gcFlSecsBox"><input type="number" id="gcFlSecs" min="0.5" max="120" step="0.5" value="${sc.everySecs}"> seconds</span></div>
          <div class="gc-opt"><span>Sound with each flash</span>${seg('gcFlSound', [['pack', 'From the pack'], ['click', 'Click'], ['snap', 'Finger snap'], ['none', 'None']], sc.sound)}
            <button class="btn" id="gcFlTest">▶ Try the sound</button></div>
          <label class="gc-slider"><span>Flash sound volume</span><input type="range" id="gcFlVol" min="0" max="1" step="0.05" value="${sc.soundVol}"><b id="gcFlVolV">${Math.round(sc.soundVol * 100)} %</b></label>
          <div class="gc-opt"><span>Subliminal audio (plays through the whole session)</span>${seg('gcBgAud', [['pack', 'From the pack'], ['hum', 'Hypnotic hum'], ['off', 'Off']], sc.bgAudio)}
            <button class="btn" id="gcBgTest">▶ Listen</button></div>
          <label class="gc-slider"><span>Subliminal audio volume</span><input type="range" id="gcBgVol" min="0" max="1" step="0.05" value="${sc.bgVol}"><b id="gcBgVolV">${Math.round(sc.bgVol * 100)} %</b></label>
          <p class="small" id="gcBgInfo"></p>
          <p class="small">The spiral is the same for every pack; the pack decides the words, pictures and sounds. Locked mode makes flashes come more often. <b>M</b> also mutes the flash sounds and the subliminal audio.</p>
        </div>
      </div>

      <div class="section" data-kind="popups"><div class="set-label">Background</div>
        <label class="gc-slider"><span>Background blur</span><input type="range" id="gcBlur" min="0" max="40" step="1" value="${cfg.blur}"><b id="gcBlurV">${cfg.blur} px</b></label>
      </div>

      <div class="section"><div class="set-label">Session</div>
        <label class="check"><input type="checkbox" id="gcFull" ${cfg.fullscreen ? 'checked' : ''}> Full screen</label>
        <label class="check"><input type="checkbox" id="gcLight" ${lightOn() ? 'checked' : ''}> Light mode: fewer videos and GIFs at once, at most ${LIGHT_LIMITS.popups} popups${LOW_DEVICE ? ' (recommended on this device)' : ' (for phones, tablets and slower PCs)'}</label>
        <label class="check gc-lockrow"><input type="checkbox" id="gcLocked" ${cfg.locked ? 'checked' : ''}> Locked mode: lock the last <input type="number" id="gcLockSecs" min="15" max="3600" value="${Math.max(15, cfg.lockSecs)}"> seconds</label>
        <p class="small" style="margin-top:-4px">When the lock starts, the timer turns red with a 🔒, close buttons disappear, pause and end stop working, and the narrator's “locked” clip plays (instead of a timed clip at the same moment).</p>
        <label class="check"><input type="checkbox" id="gcPanicClose" ${cfg.panicClose ? 'checked' : ''}> Panic (Esc) also closes the BooruWare window</label>
        <label class="check gc-quiet"><input type="checkbox" id="gcThrone" ${cfg.throne ? 'checked' : ''}> Open Badraccoon404's support page (Throne) after a completed session</label>
        <p class="small">During a session: <b>Space</b> pauses, <b>M</b> mutes the narrator, <b>Esc</b> is panic: everything disappears at once. Panic always works, even in a locked session. </p>
      </div>
      <div class="actions"><button class="btn" id="gcCancel">Cancel</button><button class="btn primary" id="gcStart">Start session</button></div>
    </div>`);

    $('#gcFolder', m).value = folders.some(f => f.id === cfg.folder) || ['fav', 'all'].includes(cfg.folder) ? cfg.folder : 'fav';
    $('#gcPack', m).value = PACKS.some(p => p.id === cfg.pack) || (cfg.pack === 'random' && PACKS.length > 1) ? cfg.pack : (PACKS[0] ? PACKS[0].id : '');
    $('#gcPack', m).onchange = () => { RANDOM_PACK = null; refreshCount(); };
    if ($('#gcPackFolders', m)) $('#gcPackFolders', m).onclick = () => { bb.closeModal(); bb.openSettingsTab(); };
    $('#gcNarr', m).value = cfg.narrator === 'pack' ? 'pack' : narrators.some(n => n.name === cfg.narrator) || (cfg.narrator === 'random' && narrators.length) || cfg.narrator === 'none' ? cfg.narrator : (narrators.length ? 'random' : 'none');

    const read = () => {
      cfg.kind = $('#gcKind .on', m).dataset.v;
      cfg.useVideoLength = $('#gcUseLen', m).checked;
      cfg.source = $('#gcSource .on', m).dataset.v;
      cfg.folder = $('#gcFolder', m).value;
      cfg.pack = $('#gcPack', m).value;
      cfg.subfolders = $('#gcSub', m).checked;
      cfg.tags = $('#gcTags', m).value.trim();
      cfg.sites = $$('.gc-sites input:checked', m).map(i => i.value);
      cfg.mode = $('#gcMode .on', m).dataset.v;
      const mv = $('#gcMin .on', m).dataset.v;
      cfg.customMinutes = Math.max(1, Math.min(600, +$('#gcMinutes', m).value || 15));
      cfg.lenMode = mv === 'until' ? 'until' : 'minutes';
      if (mv !== 'until') cfg.minutes = mv === 'custom' ? cfg.customMinutes : +mv;
      cfg.untilTime = $('#gcUntil', m).value;
      cfg.advance = $('#gcAdvance .on', m).dataset.v;
      cfg.skipOdd = $('#gcSkipOdd', m).checked;
      cfg.narrator = $('#gcNarr', m).value;
      cfg.volume = +$('#gcVol', m).value;
      cfg.fullscreen = $('#gcFull', m).checked;
      cfg.videoSound = $('#gcVSound', m).checked;
      cfg.duck = $('#gcDuck', m).checked;
      cfg.ratings = $$('#gcRates .rt.on', m).map(b => b.dataset.r);
      cfg.imgClose = $('#gcImgClose .on', m).dataset.v;
      cfg.vidClose = $('#gcVidClose .on', m).dataset.v;
      cfg.imgSecs = Math.max(1, Math.min(600, +$('#gcImgSecs', m).value || 10));
      cfg.vidSecs = Math.max(1, Math.min(600, +$('#gcVidSecs', m).value || 15));
      cfg.closeBtn = $('#gcCloseBtn', m).checked;
      cfg.locked = $('#gcLocked', m).checked;
      cfg.lockSecs = Math.max(15, Math.min(3600, Math.round(+$('#gcLockSecs', m).value || 30)));
      $('#gcLockSecs', m).value = cfg.lockSecs;
      cfg.panicClose = $('#gcPanicClose', m).checked;
      cfg.throne = $('#gcThrone', m).checked;
      const sc = cfg.sub;
      sc.on = $('#gcSubOn', m).checked;
      sc.pack = $('#gcSubPack', m).value;
      sc.spiral = $('#gcSpOn', m).checked;
      sc.style = $('#gcSpStyle .on', m).dataset.v;
      sc.color = $('#gcSpColor', m).value;
      sc.opacity = +$('#gcSpOp', m).value;
      sc.turn = +$('#gcSpTurn', m).value;
      sc.dir = $('#gcSpDir .on', m).dataset.v;
      sc.pulse = $('#gcSpPulse', m).checked;
      sc.text = $('#gcFlText', m).checked;
      sc.images = $('#gcFlImg', m).checked;
      sc.imgFrom = $('#gcFlFrom .on', m).dataset.v;
      sc.flashMs = +$('#gcFlLen .on', m).dataset.v;
      sc.every = $('#gcFlEvery .on', m).dataset.v;
      sc.everySecs = Math.max(0.5, Math.min(120, +$('#gcFlSecs', m).value || 6));
      sc.sound = $('#gcFlSound .on', m).dataset.v;
      sc.soundVol = +$('#gcFlVol', m).value;
      sc.bgAudio = $('#gcBgAud .on', m).dataset.v;
      sc.bgVol = +$('#gcBgVol', m).value;

      cfg.blur = +$('#gcBlur', m).value;
    };
    const KIND_HELP = {
      popups: 'Pictures, GIFs and videos pop up all over the screen on top of a background slideshow.',
      slideshow: 'One picture or video at a time, full screen. Text popups can still appear on top.',
      video: 'One video you choose plays through the whole session.',
    };
    let durations = {};            // video key -> length in seconds
    const videoList = () => gatherItems(cfg).filter(i => i.type === 'video');
    const drawVideos = () => {
      const vids = videoList().slice(0, 400);
      const box = $('#gcVids', m);
      box.innerHTML = vids.length ? vids.map(v => `<button class="gc-vid ${v.key === cfg.videoKey ? 'on' : ''}" data-k="${esc(v.key)}" title="${esc(v.file)}"><img src="${esc(v.thumb)}" loading="lazy" alt="" onerror="this.replaceWith(Object.assign(document.createElement('i'),{textContent:'VIDEO'}))"><span>${durations[v.key] ? fmtDur(durations[v.key]) : ''}</span></button>`).join('')
        : '<p class="small">No videos in this content. Choose another folder, tags or sites.</p>';
      $$('.gc-vid', box).forEach(b => b.onclick = () => { cfg.videoKey = b.dataset.k; $$('.gc-vid', box).forEach(x => x.classList.toggle('on', x === b)); measure(); });
      measure();
    };
    // how long is the chosen video? (read from the file, without playing it)
    const measure = () => {
      const info = $('#gcVidInfo', m);
      const v = videoList().find(x => x.key === cfg.videoKey);
      if (!v) { info.textContent = 'No video chosen yet.'; return; }
      const show = () => {
        const d = durations[v.key], need = needMs() / 1000;
        const b = $(`.gc-vid[data-k="${CSS.escape(v.key)}"] span`, m); if (b) b.textContent = fmtDur(d);
        if ($('#gcUseLen', m).checked) info.innerHTML = `Chosen video: <b>${fmtDur(d)}</b> long — the session lasts as long as the video.`;
        else if (d < need) info.innerHTML = `<span class="gc-warn">This video is ${fmtDur(d)} long, shorter than the session (${fmtDur(need)}). Choose a longer video, a shorter session, or tick “Use the video's length”.</span>`;
        else info.innerHTML = `Chosen video: <b>${fmtDur(d)}</b> long.`;
      };
      if (durations[v.key]) { show(); return; }
      info.textContent = 'Checking the video length…';
      const el = document.createElement('video'); el.preload = 'metadata'; el.muted = true;
      el.onloadedmetadata = () => { durations[v.key] = el.duration || 0; el.removeAttribute('src'); el.load(); show(); };
      el.onerror = () => { info.innerHTML = '<span class="gc-warn">This video could not be read.</span>'; };
      el.src = v.url;
    };
    const refreshCount = () => {
      read();
      $$('.gc-src', m).forEach(d => d.classList.toggle('hidden', d.dataset.src !== cfg.source));
      $$('[data-kind]', m).forEach(d => d.classList.toggle('hidden', !d.dataset.kind.split(' ').includes(cfg.kind)));
      $('#gcLenSection', m).classList.toggle('hidden', cfg.kind === 'video' && cfg.useVideoLength);
      $('#gcKindHelp', m).textContent = KIND_HELP[cfg.kind];
      if (cfg.lenMode === 'until') {
        const at = endAtFrom(cfg.untilTime);
        $('#gcUntilInfo', m).textContent = at ? `${new Date(at).getDate() !== new Date().getDate() ? 'tomorrow, ' : ''}in ${inWords(at - Date.now())}` : 'choose a time';
      }
      $('#gcRatesRow', m).classList.toggle('hidden', cfg.source === 'pack');
      const pk = cfg.source === 'pack' ? (cfg.pack === 'random' ? null : packById(cfg.pack)) : null;
      $('#gcPackInfo', m).textContent = !PACKS.length ? 'No packs found yet. Add the folder with your packs (for example the GoonController Packs folder) with “Pack folders…”, or in Settings › Goon Controller.'
        : cfg.pack === 'random' ? `One of your ${PACKS.length} packs is picked when the session starts.` : pk ? packInfoText(pk) : '';
      const items = gatherItems(cfg);
      const c = $('#gcCount', m);
      c.textContent = items.length ? countText(items.filter(i => !i.wall)) : cfg.source === 'pack' ? 'This pack has no pictures or videos.' : (cfg.ratings.length ? 'Nothing found for this choice.' : 'Choose at least one content type.');
      c.classList.toggle('warn', !items.length);
      if (cfg.kind === 'video') drawVideos();
    };
    $('#gcUseLen', m).onchange = refreshCount;
    $('#gcUntil', m).onchange = refreshCount;
    $$('.gc-seg', m).forEach(sg => $$('button', sg).forEach(b => b.onclick = () => {
      $$('button', sg).forEach(x => x.classList.toggle('on', x === b));
      if (sg.id === 'gcMode') $('#gcCustom', m).classList.toggle('hidden', b.dataset.v !== 'custom');
      if (sg.id === 'gcMin') {
        $('#gcMinRow', m).classList.toggle('hidden', b.dataset.v !== 'custom');
        $('#gcUntilRow', m).classList.toggle('hidden', b.dataset.v !== 'until');
        $('#gcUntilHelp', m).classList.toggle('hidden', b.dataset.v !== 'until');
      }
      if (sg.id === 'gcImgClose') $('#gcImgSecsBox', m).classList.toggle('hidden', b.dataset.v !== 'after');
      if (sg.id === 'gcVidClose') $('#gcVidSecsBox', m).classList.toggle('hidden', b.dataset.v !== 'after');
      if (sg.id === 'gcFlEvery') $('#gcFlSecsBox', m).classList.toggle('hidden', b.dataset.v !== 'custom');
      refreshCount();
      if (sg.id === 'gcSpStyle' || sg.id === 'gcSpDir') drawPreview();
      if (sg.id === 'gcBgAud') { bgInfo(); stopListen(); }
    }));
    $$('#gcRates .rt', m).forEach(b => b.onclick = () => { b.classList.toggle('on'); refreshCount(); });
    bb.tagSuggest($('#gcTags', m));
    let tagTimer = 0;
    $('#gcTags', m).oninput = () => { clearTimeout(tagTimer); tagTimer = setTimeout(refreshCount, 250); };
    ['#gcFolder', '#gcSub'].forEach(s => { $(s, m).onchange = refreshCount; });
    $$('.gc-sites input', m).forEach(i => { i.onchange = refreshCount; });
    $$('[data-c]', m).forEach(r => r.oninput = () => {
      cfg.custom[r.dataset.c] = +r.value;
      const lab = $(`[data-v="${r.dataset.c}"]`, m);
      lab.textContent = r.value + lab.textContent.replace(/^[\d.]+/, '');
    });
    $('#gcLight', m).onchange = () => { try { localStorage.setItem('gc-light', $('#gcLight', m).checked ? '1' : '0'); } catch { } };
    $('#gcBlur', m).oninput = () => { $('#gcBlurV', m).textContent = $('#gcBlur', m).value + ' px'; };
    $('#gcVol', m).oninput = () => { $('#gcVolV', m).textContent = Math.round($('#gcVol', m).value * 100) + ' %'; };
    if ($('#gcNoticeOk', m)) $('#gcNoticeOk', m).onclick = () => { cfg.throneNoticeSeen = true; saveCfg(); $('#gcNotice', m).remove(); };
    if ($('#gcOpenNarr', m)) $('#gcOpenNarr', m).onclick = () => bb.openFolder('Narrators');
    // subliminals
    $('#gcSubPack', m).value = packs.some(p => p.name === sc.pack) || (sc.pack === 'random' && packs.length > 1) ? sc.pack : '';
    const packText = () => {
      const v = $('#gcSubPack', m).value, p = packs.find(x => x.name === v);
      $('#gcSubPackInfo', m).textContent = v === 'random' ? `One of your ${packs.length} packs is picked for each session.`
        : p ? packInfo(p) + (p.lineFiles.length ? '' : ' · no .txt file, so the built-in words are used')
        : packs.length ? 'Built-in words, no pictures from a pack. Choose a pack for your own words, pictures and sounds.'
        : 'No packs yet: built-in words are used. Make your own in the Subliminals folder (see Settings › Goon Controller).';
    };
    // subliminal audio: what will play, and a short listen
    const chosenPack = () => packs.find(x => x.name === $('#gcSubPack', m).value) || null;
    const bgInfo = () => {
      const v = $('#gcBgAud .on', m).dataset.v, p = chosenPack();
      $('#gcBgInfo', m).textContent = v === 'off' ? '' : v === 'hum' ? 'A slow, deep hum with a gentle beat (best with headphones).'
        : $('#gcSubPack', m).value === 'random' ? "The chosen pack's audio tracks (or the hypnotic hum if it has none)."
        : p && p.loops.length ? `${p.loops.length} track${p.loops.length === 1 ? '' : 's'} from “${p.name}”, one after another, repeated.`
        : 'This pack has no subliminal audio tracks, so the hypnotic hum is used.';
    };
    let listen = null;
    const stopListen = () => { if (!listen) return; clearTimeout(listen.t); listen.a.pause(); listen.a.removeAttribute('src'); listen = null; $('#gcBgTest', m).textContent = '▶ Listen'; };
    $('#gcBgTest', m).onclick = () => {
      if (listen) { stopListen(); return; }
      const v = $('#gcBgAud .on', m).dataset.v, p = chosenPack();
      if (v === 'off') { bb.toast('Subliminal audio is off'); return; }
      const a = new Audio(v === 'pack' && p && p.loops.length ? pick(p.loops) : SND('hum.ogg'));
      a.volume = +$('#gcBgVol', m).value;
      a.play().catch(() => { });
      listen = { a, t: setTimeout(stopListen, 10000) };
      $('#gcBgTest', m).textContent = '■ Stop';
    };
    $('#gcBgVol', m).oninput = () => { $('#gcBgVolV', m).textContent = Math.round($('#gcBgVol', m).value * 100) + ' %'; if (listen) listen.a.volume = +$('#gcBgVol', m).value; };
    bb.onModalClose && bb.onModalClose(stopListen);
    packText();
    bgInfo();
    $('#gcSubPack', m).onchange = () => { packText(); bgInfo(); };
    if ($('#gcOpenSub', m)) $('#gcOpenSub', m).onclick = () => bb.openFolder('Subliminals');
    $('#gcSubOn', m).onchange = () => {
      const on = $('#gcSubOn', m).checked;
      $('#gcSubBox', m).classList.toggle('hidden', !on);
      $('#gcSubWarn', m).classList.toggle('hidden', !on || cfg.sub.warned);
      if (on) drawPreview();
    };
    $('#gcSubOk', m).onclick = () => { cfg.sub.warned = true; saveCfg(); $('#gcSubWarn', m).classList.add('hidden'); };
    const drawPreview = () => {
      const box = $('#gcSpPrev', m); if (!box || $('#gcSubBox', m).classList.contains('hidden')) return;
      drawSpiral($('canvas', box), 240, $('#gcSpStyle .on', m).dataset.v, $('#gcSpColor', m).value);
      styleSpiral(box, { opacity: +$('#gcSpOp', m).value, turn: +$('#gcSpTurn', m).value, dir: $('#gcSpDir .on', m).dataset.v, pulse: $('#gcSpPulse', m).checked });
    };
    $('#gcSpColor', m).oninput = drawPreview;
    $$('.gc-sw', m).forEach(b => b.onclick = () => { $('#gcSpColor', m).value = b.dataset.col; drawPreview(); });
    $('#gcSpOp', m).oninput = () => { $('#gcSpOpV', m).textContent = $('#gcSpOp', m).value + ' %'; drawPreview(); };
    $('#gcSpTurn', m).oninput = () => { $('#gcSpTurnV', m).textContent = $('#gcSpTurn', m).value + ' s'; drawPreview(); };
    $('#gcSpPulse', m).onchange = drawPreview;
    $('#gcFlVol', m).oninput = () => { $('#gcFlVolV', m).textContent = Math.round($('#gcFlVol', m).value * 100) + ' %'; };
    $('#gcFlTest', m).onclick = () => {
      read();
      const p = packs.find(x => x.name === cfg.sub.pack) || (cfg.sub.pack === 'random' ? pick(packs) : null);
      const list = p ? p.sounds.any.concat(p.sounds.text, p.sounds.image) : [];
      if (cfg.sub.sound === 'none') bb.toast('Flash sounds are off');
      else if (cfg.sub.sound === 'pack' && list.length) { const a = new Audio(pick(list)); a.volume = cfg.sub.soundVol; a.play().catch(() => { }); }
      else playBuiltin(cfg.sub.sound === 'snap' ? 'snap' : 'click', cfg.sub.soundVol);
      if (cfg.sub.sound === 'pack' && !list.length) bb.toast('This pack has no sounds: the built-in click is used');
    };
    drawPreview();
    $('#gcCancel', m).onclick = () => { stopListen(); bb.closeModal(); };
    $('#gcStart', m).onclick = () => {
      read();
      const items = gatherItems(cfg);
      if (!items.length) { bb.toast('Nothing to show: choose another folder, tags or sites'); return; }
      if (!(cfg.kind === 'video' && cfg.useVideoLength) && cfg.lenMode === 'until' && !endAtFrom(cfg.untilTime)) { bb.toast('Choose the time the session should end'); return; }
      if (cfg.sub.on && !cfg.sub.warned) { bb.toast('Read the note under Subliminals and press “I understand” first'); $('#gcSubWarn', m).scrollIntoView({ block: 'center', behavior: 'smooth' }); return; }
      let video = null;
      if (cfg.kind === 'video') {
        video = items.find(i => i.key === cfg.videoKey && i.type === 'video');
        if (!video) { bb.toast('Choose a video first'); return; }
        const d = durations[video.key];
        if (!d) { bb.toast('Still checking the video length, try again in a moment'); return; }
        if (!cfg.useVideoLength && d < needMs() / 1000) { bb.toast(`The video is only ${fmtDur(d)} long — choose a longer one or tick “Use the video's length”`); return; }
        video = Object.assign({}, video, { duration: d });
      }
      if (cfg.fullscreen && document.documentElement.requestFullscreen) {
        document.documentElement.requestFullscreen().then(() => {
          // so one press of Esc reaches the session (panic) instead of only leaving full screen
          if (navigator.keyboard && navigator.keyboard.lock) navigator.keyboard.lock(['Escape']).catch(() => { });
        }).catch(() => { });
      }
      cfg.throneNoticeSeen = true;
      saveCfg();
      stopListen();
      bb.closeModal();
      let narr = cfg.narrator === 'none' || cfg.narrator === 'pack' ? null : cfg.narrator === 'random' ? pick(narrators) : narrators.find(n => n.name === cfg.narrator);
      let shared = narrators.shared || { lineFiles: [], closeFiles: [], startImg: [], goodbyeImg: [], lockImg: [] };
      const pack = cfg.source === 'pack' ? (cfg.pack === 'random' ? RANDOM_PACK : packById(cfg.pack)) : null;
      if (pack) {
        // the pack's text popups always come along; its sounds and pictures when "the pack's own sounds" is chosen
        if (cfg.narrator === 'pack') narr = pack.narr;
        else shared = Object.assign({}, shared, { lineFiles: pack.narr.lineFiles.concat(shared.lineFiles), closeFiles: pack.narr.closeFiles.length ? pack.narr.closeFiles : shared.closeFiles,
          startImg: pack.narr.startImg.length ? pack.narr.startImg : shared.startImg, goodbyeImg: pack.narr.goodbyeImg.length ? pack.narr.goodbyeImg : shared.goodbyeImg });
        bb.log('Goon Controller pack: ' + pack.label);
      }
      startSession(items, narr || null, shared, video);
    };
    refreshCount();
  }

  // ---------------------------------------------------------------- the session
  let session = null;

  async function startSession(items, narr, shared, video) {
    const imgOf = key => (narr && narr[key].length ? narr[key] : shared[key] || []);
    if (session) return;
    const kind = cfg.kind;
    const useLen = kind === 'video' && cfg.useVideoLength;
    const endAt = !useLen && cfg.lenMode === 'until' ? endAtFrom(cfg.untilTime) : 0;
    const lengthMs = useLen ? Math.floor(video.duration * 1000) : endAt ? endAt - Date.now() : cfg.minutes * 60000;
    LIMITS = lightOn() ? LIGHT_LIMITS : FULL_LIMITS;
    const mode = Object.assign({}, modeParams(cfg.mode));
    mode.max = Math.min(mode.max, LIMITS.popups);
    const modeKey = cfg.mode;
    const forMode = list => { const a = list.filter(x => x.mode === modeKey); return a.length ? a : list.filter(x => !x.mode); };
    const walls = items.filter(i => i.wall);
    if (walls.length && walls.length < items.length) items = items.filter(i => !i.wall);
    const pool = { image: items.filter(i => i.type === 'image'), gif: items.filter(i => i.type === 'gif'), video: items.filter(i => i.type === 'video') };
    const bgPool = walls.length ? walls : pool.image.length ? pool.image : pool.gif;
    // text popups: the narrator's text files plus the shared ones; close buttons: close.txt (narrator's first)
    const lines = await readLines((narr ? narr.lineFiles : []).concat(shared.lineFiles));
    const closeLines = await readLines(narr && narr.closeFiles.length ? narr.closeFiles : shared.closeFiles);
    const clips = narr ? forMode(narr.clips) : [];
    // timed clips ("10sec_1", "30sec_2", "1min_1" …): one per mark, played when that much time is left
    const cueAt = {};
    if (narr) forMode(narr.cues).forEach(c => { (cueAt[c.at] = cueAt[c.at] || []).push(c); });
    const cues = Object.keys(cueAt).map(Number).filter(at => at * 1000 < lengthMs)
      .map(at => ({ at: at * 1000, url: pick(cueAt[at]).url, fired: false })).sort((a, b) => b.at - a.at);
    const lockedClips = narr ? forMode(narr.locked) : [];
    // locked mode: the last N seconds (at least 15) are locked; the lock clip replaces a timed clip at the same moment
    const lockAt = cfg.locked ? Math.min(Math.max(15, cfg.lockSecs) * 1000, lengthMs) : -1;
    if (lockAt > 0 && lockedClips.length) cues.forEach(c => { if (Math.abs(c.at - lockAt) <= 2000) c.fired = true; });
    const sub = cfg.sub.on ? await prepareSub(items) : null;

    const st = document.createElement('div');
    st.id = 'gcStage';
    st.innerHTML = `
      <div class="gc-bg">
        <div class="gc-bg-layer"><div class="gc-bg-fill"></div><div class="gc-bg-img"></div></div>
        <div class="gc-bg-layer"><div class="gc-bg-fill"></div><div class="gc-bg-img"></div></div>
      </div>
      <div class="gc-slide"></div>
      <div class="gc-pops"></div>
      <div class="gc-center"></div>
      <div class="gc-hud">
        <div class="gc-time"><span class="gc-t">${fmtTime(lengthMs)}</span><span class="gc-lock" title="Locked">🔒</span></div>
        <div class="gc-bar"><i></i></div>
        <div class="gc-meta">${{ popups: 'Popups', slideshow: 'Slideshow', video: 'Video' }[kind]} · ${esc(mode.name)}${narr ? ' · ' + esc(narr.name) : ''}${endAt ? ' · ends ' + new Date(endAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }) : ''}</div>
        <div class="gc-ctrl">
          <button data-a="pause" title="Pause (Space)">❚❚</button>
          <button data-a="mute" title="Mute narrator and subliminal sounds (M)">🔊</button>
          <button data-a="end" title="End now (Esc)">✕</button>
          ${kind === 'slideshow' && cfg.advance === 'manual' ? '<button data-a="next" title="Next (→ or Enter)">Next ›</button>' : ''}
        </div>
      </div>
      <div class="gc-paused hidden">Paused<br><span>Press Space or tap ▶ to continue</span></div>
      <div class="gc-locknote">🔒 Locked until the timer runs out</div>`;
    st.classList.toggle('will-lock', cfg.locked);
    st.classList.add('kind-' + kind);
    document.body.appendChild(st);
    bb.overlay(true);
    requestAnimationFrame(() => st.classList.add('on'));

    const voice = new Audio(); voice.volume = cfg.volume;
    st.style.setProperty('--blur', cfg.blur + 'px');
    const s = session = {
      st, mode, items, pool, bgPool, narr, imgOf, duckLevel: 1, duckTarget: 1, lines, closeLines, closeLeft: [], clips, voice, cues, lockedClips, lockAt, locked: false, fs: false,
      kind, video, recent: [], recentSet: new Set(), slideEl: null, nextSlide: 0, slideSecs: cfg.mode === 'custom' ? cfg.custom.bg : SLIDE_SECS[cfg.mode] || 8,
      endAt, manual: kind === 'slideshow' && cfg.advance === 'manual', lastNext: 0,
      clock: 0, length: lengthMs, running: false, paused: false, muted: false, ending: false,
      nextSpawn: 0, nextBg: 0, nextTalk: 0, talking: false, pops: [], last: performance.now(), bgFlip: 0, wake: null, sub,
    };
    if (sub) setupSub(s);
    try { if (navigator.wakeLock) s.wake = await navigator.wakeLock.request('screen'); } catch { }
    try { if (window.BooruWareApp) window.BooruWareApp.keepAwake(true); } catch { }      // the Android app keeps the screen on

    $$('.gc-ctrl button', st).forEach(b => b.onclick = e => { e.stopPropagation(); control(b.dataset.a); });
    $('.gc-paused', st).onclick = () => control('pause');
    s.keys = e => {
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); panic(); }
      else if (e.key === ' ' || e.key === 'p' || e.key === 'P') { e.preventDefault(); control('pause'); }
      else if (e.key === 'm' || e.key === 'M') control('mute');
      else if (s.manual && (e.key === 'ArrowRight' || e.key === 'Enter' || e.key === 'n' || e.key === 'N' || e.key === 'PageDown')) { e.preventDefault(); manualNext(); }
    };
    // manual slideshow: a click or tap anywhere (except the controls) goes to the next one
    if (s.manual) st.addEventListener('click', e => { if (!e.target.closest('.gc-hud, .gc-paused, .gc-x')) manualNext(); });
    document.addEventListener('keydown', s.keys, true);
    // leaving full screen some other way (or Esc where the browser keeps it) also counts as panic
    s.fsWatch = () => { if (document.fullscreenElement) s.fs = true; else if (s.fs && session === s) panic(); };
    document.addEventListener('fullscreenchange', s.fsWatch);
    if (document.fullscreenElement) s.fs = true;

    bb.log(`Session start: ${kind}, ${mode.name}${LIMITS === LIGHT_LIMITS ? ' (light)' : ''}, ${fmtTime(lengthMs)}, ${items.length} posts (${pool.image.length} pictures, ${pool.gif.length} GIFs, ${pool.video.length} videos)${narr ? ', narrator ' + narr.name : ''}${sub ? ', subliminals' + (sub.pack ? ' (' + sub.pack.name + ')' : '') : ''}`);
    s.tEl = $('.gc-t', st); s.barEl = $('.gc-bar i', st); s.tText = '';
    s.badFiles = new Set();
    // a note that a session is running: if the page stops without ending it (a crash), the next start notices
    s.mark = () => { try { localStorage.setItem(MARK, JSON.stringify({ at: Date.now(), kind, mode: mode.name, left: fmtTime(s.length - s.clock), pops: s.pops.length, videos: $$('video', st).length, file: s.lastFile || '' })); } catch { } };
    s.mark();
    s.onHide = () => { if (session === s) { bb.log('Window closed during a session at ' + fmtTime(s.length - s.clock) + ' left'); try { localStorage.removeItem(MARK); } catch { } } };
    window.addEventListener('pagehide', s.onHide);
    s.onError = e => bb.log('Session error: ' + (e.message || e.reason || e));
    window.addEventListener('error', s.onError);
    if (kind === 'popups') changeBackground();
    else if (kind === 'video') prepareMainVideo();
    else if (kind === 'slideshow') nextSlide();
    // start: start picture + start sound, then the session begins
    const startImg = imgOf('startImg').length ? pick(imgOf('startImg')) : (bgPool.length ? pick(bgPool).preview : null);
    const startClip = narr ? forMode(narr.start) : [];
    await centerShow(startImg, startClip.length ? pick(startClip).url : null, 4000);
    if (session !== s) return;
    s.running = true;
    s.last = performance.now();
    s.nextSpawn = 600; s.nextBg = mode.bg * 1000; s.nextTalk = rand(3000, 8000);
    s.nextText = mode.textEvery ? rand(mode.textEvery[0], mode.textEvery[1]) * 600 : Infinity; s.textBag = []; s.textPop = null;
    if (kind === 'video') startMainVideo();
    if (s.sub) {
      if (s.sub.spiral) s.sub.spiral.classList.add('on');
      s.sub.next = 2500;
      preloadFlash();
      startBg(s);
    }
    if (s.manual) { const n = $('.gc-locknote', st); n.textContent = 'Click, tap or press → for the next one'; n.classList.add('on'); setTimeout(() => { if (n.textContent.startsWith('Click')) n.textContent = '🔒 Locked until the timer runs out'; }, 2600); }
    s.timer = setInterval(tick, 200);
    // a short note in data\log.txt every minute, so a crash can be traced afterwards
    let beats = 0;
    s.beat = setInterval(() => {
      s.mark();
      if (++beats % 6) return;
      const mem = performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) + ' MB' : '?';
      bb.log(`Session running: ${fmtTime(s.length - s.clock)} left, ${s.pops.length} popups, ${$$('video', s.st).length} videos, memory ${mem}`);
    }, 10000);
    tick();
  }

  // ---------------------------------------------------------------- picking: nothing that was just shown, unless there's very little
  function pickFresh(list) {
    const s = session;
    if (list.length <= 1) return list[0];
    let it;
    for (let i = 0; i < 15; i++) { it = pick(list); if (!s.recentSet.has(it.key)) break; }
    s.recent.push(it.key); s.recentSet.add(it.key);
    const keep = Math.min(60, Math.floor(list.length * 0.6));
    while (s.recent.length > keep) s.recentSet.delete(s.recent.shift());
    return it;
  }

  // ---------------------------------------------------------------- video mode: one chosen video
  function prepareMainVideo() {
    const s = session;
    const v = document.createElement('video');
    Object.assign(v, { playsInline: true, preload: 'auto', loop: false, muted: !cfg.videoSound, src: s.video.url });
    v.dataset.base = cfg.volume;
    v.volume = cfg.volume;
    v.className = 'gc-mainvid';
    $('.gc-slide', s.st).appendChild(v);
    s.mainVideo = v;
  }
  function startMainVideo() {
    const s = session;
    const v = s.mainVideo; if (!v) return;
    v.currentTime = 0;
    v.classList.add('on');
    v.play().catch(() => { v.muted = true; v.play().catch(() => { }); });
  }

  // ---------------------------------------------------------------- slideshow mode: one at a time
  // far too tall or wide: shown to fit, it would cover less than a quarter of the screen
  function tooOdd(w, h) {
    if (!cfg.skipOdd || !w || !h) return false;
    const W = innerWidth, H = innerHeight, k = Math.min(W / w, H / h);
    return (w * k) * (h * k) / (W * H) < 0.25;
  }
  // such a post is left out for the rest of the session (as long as there is something else to show)
  function dropOdd(it) {
    const s = session;
    s.oddTries = (s.oddTries || 0) + 1;
    ['image', 'gif', 'video'].forEach(t => { if (s.pool[t].length > 1) s.pool[t] = s.pool[t].filter(x => x.key !== it.key); });
    return s.oddTries < 40;                      // don't keep looking for ever when almost everything is like that
  }
  function nextSlide() {
    const s = session, m = s.mode;
    const r = Math.random();
    let t = r < m.video ? 'video' : r < m.video + m.gif ? 'gif' : 'image';
    if (!s.pool[t].length) t = s.pool.image.length ? 'image' : s.pool.gif.length ? 'gif' : 'video';
    const it = pickFresh(s.pool[t]);
    s.lastFile = it.file;
    const token = s.slideToken = (s.slideToken || 0) + 1;   // only the newest slide may appear (fast clicking)
    const old = s.slideEl;
    const done = () => { if (old) { old.classList.remove('on'); setTimeout(() => { const v = $('video', old); if (v) { v.pause(); v.removeAttribute('src'); v.load(); } old.remove(); }, 900); } };
    if (t === 'video') {
      const box = document.createElement('div'); box.className = 'gc-slide-item';
      const v = document.createElement('video');
      Object.assign(v, { autoplay: true, playsInline: true, loop: s.manual, muted: !cfg.videoSound, src: it.url });
      v.dataset.base = cfg.volume * 0.8; v.volume = cfg.volume * 0.8 * s.duckLevel;
      box.appendChild(v);
      $('.gc-slide', s.st).appendChild(box);
      s.slideEl = box;
      // a video slide lasts as long as the video (at most 90 seconds)
      s.nextSlide = Infinity;
      v.onloadedmetadata = () => {
        if (session !== s || s.slideEl !== box) return;
        if (tooOdd(v.videoWidth, v.videoHeight) && dropOdd(it)) { nextSlide(); return; }
        s.oddTries = 0;
        if (!s.manual) s.nextSlide = s.clock + Math.min(90, Math.max(s.slideSecs, v.duration || s.slideSecs)) * 1000;
      };
      if (!s.manual) v.onended = () => { if (session === s && s.slideEl === box) s.nextSlide = s.clock; };
      v.onerror = () => { badFile(it, 'play the video'); if (session === s && s.slideEl === box) s.nextSlide = s.manual ? Infinity : s.clock; };
      v.play().catch(() => { v.muted = true; v.play().catch(() => { }); });
      requestAnimationFrame(() => box.classList.add('on'));
      done();
    } else {
      const url = t === 'image' ? it.preview : it.url;
      const img = new Image();
      s.nextSlide = s.manual ? Infinity : s.clock + s.slideSecs * 1000;
      img.onload = () => {
        if (session !== s || token !== s.slideToken) return;
        if (tooOdd(img.naturalWidth, img.naturalHeight) && dropOdd(it)) { nextSlide(); return; }
        s.oddTries = 0;
        const box = document.createElement('div'); box.className = 'gc-slide-item';
        box.innerHTML = `<div class="gc-bg-fill"></div><div class="gc-bg-img"></div>`;
        box.style.setProperty('--u', `url("${url}")`);
        $('.gc-slide', s.st).appendChild(box);
        s.slideEl = box;
        requestAnimationFrame(() => box.classList.add('on'));
        done();
      };
      img.onerror = () => { badFile(it, 'show the picture'); if (session === s && token === s.slideToken) { if (s.manual) nextSlide(); else s.nextSlide = s.clock; } };
      img.src = url;
    }
  }

  function fmtTime(ms) {
    const t = Math.max(0, Math.ceil(ms / 1000)), h = Math.floor(t / 3600), mm = Math.floor(t % 3600 / 60), ss = String(t % 60).padStart(2, '0');
    return h ? h + ':' + String(mm).padStart(2, '0') + ':' + ss : mm + ':' + ss;
  }
  function showTime(s) {
    const t = fmtTime(s.length - s.clock);
    if (t === s.tText) return;                 // the screen only changes once a second
    s.tText = t; s.tEl.textContent = t;
    s.barEl.style.width = Math.min(100, s.clock / s.length * 100).toFixed(1) + '%';
  }
  // a file that can't be shown is noted once in data\log.txt (and not picked again this session)
  function badFile(it, why) {
    const s = session; if (!s || !it || s.badFiles.has(it.key)) return;
    s.badFiles.add(it.key);
    bb.log(`Could not ${why}: ${it.file || it.url}`);
    ['image', 'gif', 'video'].forEach(t => { if (s.pool[t].length > 1) s.pool[t] = s.pool[t].filter(x => x.key !== it.key); });
    if (s.bgPool.length > 1) s.bgPool = s.bgPool.filter(x => x.key !== it.key);
  }
  function manualNext() {
    const s = session;
    if (!s || !s.running || s.paused || s.ending) return;
    if (performance.now() - s.lastNext < 400) return;      // a double tap doesn't skip two
    s.lastNext = performance.now();
    nextSlide();
  }

  function tick() {
    const s = session; if (!s) return;
    const now = performance.now(), dt = now - s.last; s.last = now;
    // "until a time": the countdown always points at the chosen end time (also while paused)
    if (s.endAt && s.running) { s.length = s.clock + (s.endAt - Date.now()); showTime(s); }
    if (s.paused || !s.running) return;
    s.clock += dt;
    if (s.endAt) s.length = s.clock + (s.endAt - Date.now());
    showTime(s);
    // popups that have had their time
    s.pops.filter(p => !p.gone && s.clock >= p.until).forEach(removePop);
    if (s.clock >= s.length) { goodbye(); return; }
    if (s.lockAt > 0 && !s.locked && s.length - s.clock <= s.lockAt) lockNow();
    if (s.lines.length && s.mode.textEvery && !s.textPop && s.clock >= s.nextText) spawnText();
    if (s.sub && s.clock >= s.sub.next) subFlash();
    if (s.kind === 'popups') {
      if (s.clock >= s.nextSpawn) {
        if (s.pops.filter(p => !p.gone && p.type !== 'text').length < s.mode.max) spawn();
        s.nextSpawn = s.clock + rand(s.mode.spawn[0], s.mode.spawn[1]) * 1000;
      }
      if (s.clock >= s.nextBg) { changeBackground(); s.nextBg = s.clock + s.mode.bg * 1000; }
    } else if (s.kind === 'slideshow') {
      if (s.clock >= s.nextSlide) nextSlide();
    }
    // timed clips play exactly when their time is left; nothing else talks over them
    const left = s.length - s.clock;
    for (const c of s.cues) if (!c.fired && left <= c.at) { c.fired = true; if (c.at - left < 3000) cue(c); }
    const cueSoon = s.cues.some(c => !c.fired && left - c.at < 9000);
    if (!s.talking && !s.cueing && !cueSoon && s.clips.length && s.clock >= s.nextTalk) talk();
  }

  // ---------------------------------------------------------------- background slideshow
  function changeBackground() {
    const s = session; if (!s || !s.bgPool.length) return;
    const it = pickFresh(s.bgPool);
    const url = it.type === 'image' ? it.preview : it.url;
    const img = new Image();
    img.onerror = () => badFile(it, 'show the picture');
    img.onload = () => {
      if (session !== s) return;
      const layers = $$('.gc-bg-layer', s.st);
      const next = layers[s.bgFlip % 2], prev = layers[(s.bgFlip + 1) % 2];
      s.bgFlip++;
      next.style.setProperty('--u', `url("${url}")`);
      next.classList.add('on'); prev.classList.remove('on');
    };
    img.src = url;
  }

  // ---------------------------------------------------------------- popups
  function chooseType() {
    const s = session, m = s.mode, r = Math.random();
    let t = r < m.video ? 'video' : r < m.video + m.gif ? 'gif' : 'image';
    const count = type => s.pops.filter(p => !p.gone && p.type === type).length;
    if (t === 'video' && count('video') >= LIMITS.video) t = 'image';
    if (t === 'gif' && count('gif') >= LIMITS.gif) t = 'image';
    if (!s.pool[t].length) t = s.pool.image.length ? 'image' : s.pool.gif.length && count('gif') < LIMITS.gif ? 'gif' : s.pool.video.length && count('video') < LIMITS.video ? 'video' : null;
    return t;
  }

  function place(w, h) {
    // try some spots and take the one that covers the other popups (and the timer) the least
    const s = session, W = innerWidth, H = innerHeight;
    const busy = s.pops.filter(p => !p.gone && p.rect).map(p => p.rect).concat([{ x: 0, y: 0, w: 240, h: 110 }]);
    let best = null, bestCover = Infinity;
    for (let i = 0; i < 24; i++) {
      const x = rand(8, Math.max(8, W - w - 8)), y = rand(8, Math.max(8, H - h - 8));
      let cover = 0;
      for (const b of busy) cover += Math.max(0, Math.min(x + w, b.x + b.w) - Math.max(x, b.x)) * Math.max(0, Math.min(y + h, b.y + b.h) - Math.max(y, b.y));
      if (cover < bestCover) { bestCover = cover; best = { x, y, w, h }; if (cover === 0) break; }
    }
    return best;
  }

  function spawn() {
    const s = session, type = chooseType(); if (!type) return;
    let life = rand(s.mode.life[0], s.mode.life[1]) * 1000;
    const rule = type === 'video' ? cfg.vidClose : type === 'text' ? 'mode' : cfg.imgClose;
    if (rule === 'after') life = (type === 'video' ? cfg.vidSecs : cfg.imgSecs) * 1000;
    else if (rule === 'never' || rule === 'end') life = Infinity;
    const pop = { type, until: s.clock + life, gone: false, el: document.createElement('div') };
    pop.el.className = 'gc-pop gc-' + type;
    let it, pre = null;
    if (type === 'image' && s.pre && session === s) { it = s.pre.it; pre = s.pre.img; s.pre = null; }
    else it = pickFresh(s.pool[type]);
    s.lastFile = it.file;
    const size = rand(s.mode.size[0], s.mode.size[1]);
    const boxW = innerWidth * size * (innerWidth > innerHeight ? 1 : 1.6), boxH = innerHeight * size * (innerWidth > innerHeight ? 1.6 : 1);
    const show = (natW, natH) => {
      if (session !== s || pop.gone) return;
      const k = Math.min(boxW / natW, boxH / natH, 2);
      const w = natW * k, h = natH * k;
      pop.rect = place(w, h);
      Object.assign(pop.el.style, { left: pop.rect.x + 'px', top: pop.rect.y + 'px', width: w + 'px', height: h + 'px' });
      requestAnimationFrame(() => pop.el.classList.add('on'));
    };
    s.pops.push(pop);
    if (cfg.closeBtn) {
      const x = document.createElement('button');
      x.className = 'gc-x';
      // a different line from close.txt on every button (all are used before any repeats), else "Close"
      if (s.closeLines.length) { if (!s.closeLeft.length) s.closeLeft = s.closeLines.slice().sort(() => Math.random() - 0.5); x.textContent = s.closeLeft.pop().replace(/\n/g, ' '); }
      else x.textContent = 'Close';
      x.onclick = e => { e.stopPropagation(); if (session !== s) return; if (s.locked) lockedNotice(); else removePop(pop); };
      pop.el.appendChild(x);
    }
    if (type === 'video') {
      const v = document.createElement('video');
      // only a couple of videos play sound at the same time, the rest are silent
      pop.sound = cfg.videoSound && s.pops.filter(p => !p.gone && p.sound).length < LIMITS.sound;
      Object.assign(v, { autoplay: true, loop: rule !== 'end', playsInline: true, muted: !pop.sound, preload: 'auto', src: it.url });
      if (rule === 'end') v.onended = () => { if (session === s) removePop(pop); };
      v.dataset.base = Math.min(1, cfg.volume * 0.6);
      v.volume = v.dataset.base * s.duckLevel;
      v.onloadedmetadata = () => show(v.videoWidth || 16, v.videoHeight || 9);
      v.onerror = () => { badFile(it, 'play the video'); removePop(pop, true); };
      pop.el.prepend(v);
      $('.gc-pops', s.st).appendChild(pop.el);
      v.play().catch(() => { v.muted = true; v.play().catch(() => { }); });
    } else {
      const img = pre || new Image();
      const ready = () => show(img.naturalWidth, img.naturalHeight);
      img.onerror = () => { badFile(it, 'show the picture'); removePop(pop, true); };
      img.decoding = 'async';
      if (pre && pre.complete && pre.naturalWidth) ready();
      else if (pre && pre.complete) { removePop(pop, true); prepareNext(); return; }   // it already failed to load
      else { img.onload = ready; if (!pre) img.src = type === 'image' ? it.previewSmall || it.preview : it.url; }
      pop.el.prepend(img);
      $('.gc-pops', s.st).appendChild(pop.el);
    }
    prepareNext();
  }

  // the next picture popup is loaded ahead of time, so it appears at once (and its smaller copy is made in time)
  function prepareNext() {
    const s = session; if (!s || s.pre || !s.pool.image.length) return;
    const it = pickFresh(s.pool.image), img = new Image();
    img.decoding = 'async';
    img.onerror = () => { badFile(it, 'show the picture'); if (session === s && s.pre && s.pre.img === img) s.pre = null; };
    img.src = it.previewSmall || it.preview;
    s.pre = { it, img };
  }

  function spawnText() {
    const s = session;
    // every line once (in random order) before any line comes again, and never the same line twice in a row
    if (!s.textBag.length) {
      s.textBag = s.lines.slice().sort(() => Math.random() - 0.5);
      const n = s.textBag.length;
      if (n > 1 && s.textBag[n - 1] === s.lastText) [s.textBag[0], s.textBag[n - 1]] = [s.textBag[n - 1], s.textBag[0]];
    }
    const line = s.textBag.pop(); s.lastText = line;
    const pop = { type: 'text', gone: false, el: document.createElement('div') };
    pop.el.className = 'gc-pop gc-text';
    pop.el.textContent = line;
    $('.gc-pops', s.st).appendChild(pop.el);
    const r = pop.el.getBoundingClientRect();
    pop.rect = place(Math.min(r.width, innerWidth * 0.8), r.height);
    Object.assign(pop.el.style, { left: pop.rect.x + 'px', top: pop.rect.y + 'px' });
    pop.until = s.clock + rand(4500, 6500);
    s.pops.push(pop);
    s.textPop = pop;
    requestAnimationFrame(() => pop.el.classList.add('on'));
  }

  function removePop(pop, now) {
    if (pop.gone) return;
    pop.gone = true;
    pop.el.classList.remove('on');
    const v = $('video', pop.el);
    setTimeout(() => { if (v) { v.pause(); v.removeAttribute('src'); v.load(); } pop.el.remove(); }, now ? 0 : pop.el.classList.contains('slow') ? 2700 : 700);
    if (session) {
      session.pops = session.pops.filter(p => p !== pop);
      // a video with sound went away: let a silent one take over its sound
      if (pop.sound) {
        const next = session.pops.find(p => !p.gone && p.type === 'video' && !p.sound);
        if (next) { next.sound = true; const nv = $('video', next.el); if (nv) nv.muted = false; }
      }
      // the next text popup only comes a while after this one is gone
      if (pop === session.textPop) { session.textPop = null; const te = session.mode.textEvery; if (te) session.nextText = session.clock + 1500 + rand(te[0], te[1]) * 1000; }
    }
  }

  // ---------------------------------------------------------------- subliminals in a session
  async function prepareSub(items) {
    const c = Object.assign({}, cfg.sub);
    let packs = [];
    try { packs = await loadSubPacks(); } catch { }
    const pack = c.pack === 'random' ? (packs.length ? pick(packs) : null) : packs.find(p => p.name === c.pack) || null;
    let lines = c.text ? await readLines(pack ? pack.lineFiles : []) : [];
    if (c.text && !lines.length) lines = BUILTIN_WORDS.slice();
    const images = !c.images ? [] : c.imgFrom === 'session'
      ? items.filter(i => i.type === 'image').map(i => i.previewSmall || i.preview)
      : (pack ? pack.images : []);
    if (c.sound === 'snap' || c.sound === 'click' || (c.sound === 'pack' && !(pack && (pack.sounds.any.length + pack.sounds.text.length + pack.sounds.image.length)))) loadBuf(c.sound === 'snap' ? 'snap.mp3' : 'click.mp3').catch(() => { });
    return { cfg: c, pack, lines, images, loops: pack ? pack.loops : [], sounds: pack ? pack.sounds : { text: [], image: [], any: [] }, bag: [], next: Infinity, timer: 0, el: null, spiral: null, pre: null, last: '', bg: null };
  }
  // opacity, speed, direction and breathing of a spiral box (the session's and the preview's)
  function styleSpiral(box, o) {
    box.style.setProperty('--op', (o.opacity / 100).toFixed(2));
    box.style.setProperty('--turn', o.turn + 's');
    box.classList.toggle('ccw', o.dir === 'ccw');
    box.classList.toggle('pulse', !!o.pulse);
  }
  function setupSub(s) {
    const sub = s.sub, c = sub.cfg;
    if (c.spiral) {
      const box = document.createElement('div');
      box.className = 'gc-spiral';
      const cv = document.createElement('canvas');
      // big enough to cover the screen while it turns; drawn at a lower resolution (it's soft anyway)
      const size = Math.ceil(Math.hypot(Math.max(innerWidth, screen.width || 0), Math.max(innerHeight, screen.height || 0))) + 8;
      drawSpiral(cv, Math.round(size * (LIMITS === LIGHT_LIMITS ? 0.4 : 0.6)), c.style, c.color);
      box.style.setProperty('--sz', size + 'px');
      styleSpiral(box, c);
      box.appendChild(cv);
      s.st.insertBefore(box, $('.gc-center', s.st));
      sub.spiral = box;
    }
    const fl = document.createElement('div');
    fl.className = 'gc-flash';
    fl.style.setProperty('--glow', c.color);
    s.st.insertBefore(fl, $('.gc-hud', s.st));
    sub.el = fl;
  }
  // the next picture for a picture flash is loaded ahead, so even a 0.1 second flash shows it whole
  function preloadFlash() {
    const s = session, sub = s && s.sub; if (!sub || !sub.images.length) return;
    const img = new Image();
    img.decoding = 'async';
    img.src = pick(sub.images);
    sub.pre = img;
  }
  function nextLine(sub) {
    if (!sub.bag.length) {
      sub.bag = sub.lines.slice().sort(() => Math.random() - 0.5);
      const n = sub.bag.length;
      if (n > 1 && sub.bag[n - 1] === sub.last) [sub.bag[0], sub.bag[n - 1]] = [sub.bag[n - 1], sub.bag[0]];
    }
    return (sub.last = sub.bag.pop());
  }
  function subFlash() {
    const s = session, sub = s.sub, c = sub.cfg;
    const ready = sub.pre && sub.pre.complete && sub.pre.naturalWidth;
    const can = [];
    if (sub.lines.length) can.push('text');
    if (sub.images.length && ready) can.push('image');
    const ev = c.every === 'custom' ? [c.everySecs * 0.85, c.everySecs * 1.15] : FLASH_EVERY[cfg.mode] || FLASH_EVERY.normal;
    sub.next = s.clock + Math.max(FLASH_GAP_MIN, c.flashMs + 700, rand(ev[0], ev[1]) * 1000 * (s.locked ? 0.6 : 1));
    if (!can.length) {
      if (sub.images.length && sub.pre && sub.pre.complete && !sub.pre.naturalWidth) preloadFlash();   // that picture failed: try another
      if (!sub.lines.length && !sub.images.length) sub.next = Infinity;
      return;
    }
    const t = pick(can), el = sub.el;
    clearTimeout(sub.timer);
    el.innerHTML = '';
    el.classList.toggle('fade', t === 'image');                 // pictures fade in and out
    el.classList.toggle('soft', t === 'text' && c.flashMs >= 500);
    if (t === 'text') {
      const d = document.createElement('div');
      d.className = 'gc-fl-text';
      d.textContent = nextLine(sub);
      el.appendChild(d);
    } else {
      el.appendChild(sub.pre);
      sub.pre = null;
      preloadFlash();
    }
    el.classList.add('on');
    flashSound(t);
    sub.timer = setTimeout(() => { el.classList.remove('on'); }, c.flashMs + (t === 'image' ? 160 : 0));
  }
  // subliminal audio: the pack's background tracks one after another (or the hypnotic hum), faded in and out
  function startBg(s) {
    const sub = s.sub, c = sub.cfg;
    if (c.bgAudio === 'off') return;
    const list = c.bgAudio === 'pack' && sub.loops.length ? sub.loops.slice().sort(() => Math.random() - 0.5) : null;
    const a = new Audio();
    a.preload = 'auto';
    a.volume = 0;
    if (list) {
      let i = 0;
      a.src = list[0];
      a.loop = list.length === 1;
      a.onended = () => { if (session !== s || a.loop) return; i = (i + 1) % list.length; a.src = list[i]; a.play().catch(() => { }); };
    } else { a.src = SND('hum.ogg'); a.loop = true; }
    a.onerror = () => bb.log('Could not play the subliminal audio: ' + decodeURIComponent(a.src.split('p=').pop() || a.src));
    sub.bg = { el: a, fade: 0, stop: false };
    a.play().catch(() => { });
    bgApply(s, 3000);
  }
  // fades the subliminal audio to where it should be: off while paused, muted or ending
  function bgApply(s, ms) {
    const bg = s && s.sub && s.sub.bg; if (!bg) return;
    const a = bg.el, target = bg.stop || s.paused || s.muted ? 0 : s.sub.cfg.bgVol;
    clearInterval(bg.fade);
    if (target > 0 && a.paused) a.play().catch(() => { });
    const from = a.volume, t0 = performance.now();
    bg.fade = setInterval(() => {
      const k = Math.min(1, (performance.now() - t0) / ms);
      a.volume = Math.max(0, Math.min(1, from + (target - from) * k));
      if (k >= 1) { clearInterval(bg.fade); if (target === 0) a.pause(); }
    }, 50);
  }
  function flashSound(t) {
    const s = session, sub = s.sub, c = sub.cfg;
    if (c.sound === 'none' || s.muted) return;
    if (c.sound === 'pack') {
      const list = (t === 'text' ? sub.sounds.text : sub.sounds.image).concat(sub.sounds.any);
      if (list.length) { const a = new Audio(pick(list)); a.volume = c.soundVol; a.play().catch(() => { }); return; }
    }
    playBuiltin(c.sound === 'snap' ? 'snap' : 'click', c.soundVol);
  }

  // ---------------------------------------------------------------- narrator
  function weighted(list) {
    const total = list.reduce((a, c) => a + c.weight, 0);
    let r = Math.random() * total;
    for (const c of list) { r -= c.weight; if (r <= 0) return c; }
    return list[list.length - 1];
  }
  function play(url) {
    const s = session;
    return new Promise(res => {
      if (!s || !url) return res(0);
      if (s.playDone) s.playDone(0);          // a clip that gets cut off still counts as finished
      s.playDone = res;
      const v = s.voice;
      v.onended = () => { s.playDone = null; duck(false); res(1); }; v.onerror = () => { s.playDone = null; duck(false); res(0); };
      v.src = url; v.volume = cfg.volume; v.muted = s.muted;
      duck(true);
      v.play().catch(() => { duck(false); res(0); });
    });
  }
  // while the narrator talks, video popups fade down to 25 % of their volume and back up afterwards
  function duck(on) {
    const s = session; if (!s || !cfg.duck) return;
    s.duckTarget = on ? 0.25 : 1;
    if (s.duckTimer) return;
    s.duckTimer = setInterval(() => {
      if (session !== s) { clearInterval(s.duckTimer); return; }
      const d = s.duckTarget - s.duckLevel;
      s.duckLevel = Math.abs(d) < 0.06 ? s.duckTarget : s.duckLevel + Math.sign(d) * 0.06;
      $$('video', s.st).forEach(v => { v.volume = Math.min(1, +v.dataset.base || 0.5) * s.duckLevel; });
      if (s.duckLevel === s.duckTarget) { clearInterval(s.duckTimer); s.duckTimer = 0; }
    }, 40);
  }
  async function talk() {
    const s = session;
    s.talking = true;
    await play(weighted(s.clips).url);
    if (session !== s) return;
    s.talking = false;
    s.nextTalk = s.clock + rand(s.mode.talk[0], s.mode.talk[1]) * 1000;
  }
  async function cue(c) {
    const s = session;
    s.cueing = true;
    await play(c.url);            // stops whatever the narrator was saying
    if (session !== s) return;
    s.cueing = false;
    s.nextTalk = Math.max(s.nextTalk, s.clock + rand(s.mode.talk[0], s.mode.talk[1]) * 500);
  }
  // the lock: timer turns red with a lock, close buttons go away, the "locked" clip plays
  function lockNow() {
    const s = session;
    s.locked = true;
    s.st.classList.add('locked');
    if (s.paused) control('pause');
    // the lock picture (lock.png) shows in the middle while the locked clip plays
    const img = s.imgOf('lockImg').length ? pick(s.imgOf('lockImg')) : null;
    const clip = s.lockedClips.length ? pick(s.lockedClips).url : null;
    if (img || clip) {
      s.cueing = true;
      centerShow(img, clip, img ? 3000 : 0).then(() => { if (session === s) s.cueing = false; });
    }
  }
  // trying to pause or end while locked
  function lockedNotice() {
    const s = session;
    const n = $('.gc-locknote', s.st);
    n.classList.remove('on'); void n.offsetWidth; n.classList.add('on');
  }

  // the start and goodbye picture in the middle, as long as its sound plays (or a few seconds)
  function centerShow(imgUrl, soundUrl, fallbackMs, fadeOut) {
    const s = session;
    const box = $('.gc-center', s.st);
    return new Promise(res => {
      box.innerHTML = imgUrl ? `<img src="${esc(imgUrl)}" alt="">` : '';
      requestAnimationFrame(() => box.classList.add('on'));
      let done = false;
      const finish = () => {
        if (done) return; done = true;
        box.classList.add(fadeOut || 'fade');
        box.classList.remove('on');
        setTimeout(() => { box.innerHTML = ''; box.classList.remove('fast'); res(); }, fadeOut === 'fast' ? 500 : 900);
      };
      if (soundUrl) play(soundUrl).then(ok => ok ? finish() : setTimeout(finish, fallbackMs));
      else setTimeout(finish, fallbackMs);
    });
  }

  // the end: timer at zero -> a timed clip finishes (or 5 seconds of grace) -> popups slowly fade -> goodbye picture
  // and sound play to the end -> the session closes -> (if switched on) the Throne support page opens
  async function goodbye() {
    const s = session;
    if (s.ending) return;
    s.ending = true; s.running = false;
    clearInterval(s.timer);
    s.tEl.textContent = '0:00';
    s.barEl.style.width = '100%';
    const keyAudio = s.cueing && s.voice.src && !s.voice.paused && !s.voice.ended;
    if (keyAudio) await new Promise(r => {                       // a timed clip is still talking: let it finish
      const t = setTimeout(r, 60000);
      const done = () => { clearTimeout(t); r(); };
      s.voice.addEventListener('ended', done, { once: true }); s.voice.addEventListener('error', done, { once: true });
    });
    else { s.voice.pause(); await new Promise(r => setTimeout(r, 5000)); }   // no timed clip: 5 seconds of grace
    if (session !== s) return;
    // the popups slowly fade away
    s.pops.forEach(p => { p.el.classList.add('slow'); removePop(p); });
    if (s.sub) { s.sub.next = Infinity; if (s.sub.spiral) s.sub.spiral.classList.add('gone'); if (s.sub.bg) { s.sub.bg.stop = true; bgApply(s, 2600); } }
    if (s.slideEl) { s.slideEl.classList.add('slow'); s.slideEl.classList.remove('on'); }
    if (s.mainVideo) { s.mainVideo.classList.add('slow'); s.mainVideo.classList.remove('on'); setTimeout(() => { if (s.mainVideo) s.mainVideo.pause(); }, 2600); }
    const img = s.imgOf('goodbyeImg').length ? pick(s.imgOf('goodbyeImg')) : (s.bgPool.length ? pick(s.bgPool).preview : null);
    const clip = s.narr ? (s.narr.goodbye.filter(x => x.mode === cfg.mode).length ? s.narr.goodbye.filter(x => x.mode === cfg.mode) : s.narr.goodbye.filter(x => !x.mode)) : [];
    await new Promise(r => setTimeout(r, 2600));                 // until the popups are gone
    if (session !== s) return;
    await centerShow(img, clip.length ? pick(clip).url : null, 5000, 'fast');   // the goodbye picture fades out quicker
    if (session !== s) return;
    const thanks = cfg.throne;
    finish(`Session finished · ${fmtTime(s.length)}`);
    bb.log('Session completed' + (thanks ? ' - opening the Throne page' : ''));
    if (thanks) setTimeout(openThrone, 1000);                    // after the session screen has faded out
  }
  function openThrone() {
    if (bb.openUrl(bb.supportUrl || 'https://throne.com/badraccoon404') !== false) return;
    // a phone or tablet may block pages that open by themselves: offer a button instead
    const m = bb.modal(`<h2>Thank you!</h2><p>If you enjoy Goon Controller, any support is very welcome and truly appreciated.</p>
      <div class="actions"><button class="btn" id="gcTyNo">Close</button><button class="btn primary" id="gcTyGo">&#9829; Support me on Throne</button></div>`);
    $('#gcTyNo', m).onclick = () => bb.closeModal();
    $('#gcTyGo', m).onclick = () => { bb.closeModal(); window.open(bb.supportUrl, '_blank', 'noopener'); };
  }

  function control(a) {
    const s = session; if (!s) return;
    if (a === 'next') { manualNext(); return; }
    if (s.locked && !s.ending && (a === 'end' || a === 'pause')) { lockedNotice(); return; }
    if (a === 'end') { finish('Session ended'); return; }
    if (a === 'mute') {
      s.muted = !s.muted; s.voice.muted = s.muted;
      bgApply(s, 300);
      $('[data-a="mute"]', s.st).textContent = s.muted ? '🔇' : '🔊';
      return;
    }
    if (a === 'pause' && !s.ending) {
      s.paused = !s.paused;
      $('.gc-paused', s.st).classList.toggle('hidden', !s.paused);
      $('[data-a="pause"]', s.st).textContent = s.paused ? '▶' : '❚❚';
      s.st.classList.toggle('paused', s.paused);
      $$('video', s.st).forEach(v => s.paused ? v.pause() : v.play().catch(() => { }));
      if (s.paused) s.voice.pause(); else if (s.talking && s.voice.src) s.voice.play().catch(() => { });
      // a pack's "stop" sound on pause and its start sound when it goes on
      if (s.narr && s.narr.stop && !s.muted) {
        const list = s.paused ? s.narr.stop : s.narr.start.filter(x => !x.mode).map(x => x.url);
        if (list.length) { const a = new Audio(pick(list)); a.volume = cfg.volume; a.play().catch(() => { }); }
      }
      bgApply(s, 400);
      s.last = performance.now();
    }
  }

  // panic: everything disappears at once (and, if chosen, the BooruWare window closes)
  function panic() {
    const closeToo = cfg.panicClose;
    finish('', true);
    if (closeToo) {
      try { window.close(); } catch { }
      setTimeout(() => { location.replace('about:blank'); }, 150);   // where a window can't be closed, it goes blank
    }
  }

  function finish(msg, instant) {
    const s = session; if (!s) return;
    session = null;
    clearInterval(s.timer);
    clearInterval(s.beat);
    window.removeEventListener('error', s.onError);
    window.removeEventListener('pagehide', s.onHide);
    try { localStorage.removeItem(MARK); } catch { }
    if (s.pre) { s.pre.img.src = ''; s.pre = null; }
    bb.log(`Session ${instant ? 'panic / closed' : 'ended'} at ${fmtTime(s.length - s.clock)} left`);
    document.removeEventListener('keydown', s.keys, true);
    document.removeEventListener('fullscreenchange', s.fsWatch);
    if (s.playDone) { s.playDone(0); s.playDone = null; }
    if (s.duckTimer) clearInterval(s.duckTimer);
    if (s.sub) { clearTimeout(s.sub.timer); s.sub.pre = null; if (s.sub.bg) { clearInterval(s.sub.bg.fade); s.sub.bg.el.pause(); s.sub.bg.el.removeAttribute('src'); } }
    try { if (navigator.keyboard && navigator.keyboard.unlock) navigator.keyboard.unlock(); } catch { }
    s.voice.pause(); s.voice.removeAttribute('src');
    $$('video', s.st).forEach(v => { v.pause(); v.removeAttribute('src'); v.load(); });
    try { if (s.wake) s.wake.release(); } catch { }
    try { if (window.BooruWareApp) window.BooruWareApp.keepAwake(false); } catch { }
    if (document.fullscreenElement) document.exitFullscreen().catch(() => { });
    bb.overlay(false);
    if (instant) { s.st.remove(); return; }
    s.st.classList.remove('on');
    setTimeout(() => s.st.remove(), 900);
    if (msg) bb.toast(msg);
  }

  // ---------------------------------------------------------------- settings page: narrators
  bb.addSettingsTab({
    title: 'Goon Controller',
    async render(box) {
      let narrators = [];
      try { narrators = await loadNarrators(); } catch { }
      let packs = [];
      try { packs = await loadSubPacks(); } catch { }
      let folders = [];
      try { folders = await bb.extFolders(); } catch { }
      try { await loadPacks(); } catch { }
      box.innerHTML = `
        <p>Start a session with the <span class="gc-inline">${ICON}</span> button in the top bar.</p>
        <p class="small">After a completed session, Goon Controller opens Badraccoon404's support page on Throne. Switch it off in the session window, under <i>Session</i> (“Open Badraccoon404's support page…”).</p>
        <div class="set-label">Packs</div>
        <p class="small">Packs work like in the GoonController program: <b>popups\\images</b>, <b>popups\\videos</b>, <b>popups\\text</b> and <b>close.txt</b> for the popups, <b>wallpaper</b> for the background, <b>audio</b> for sounds during the session, <b>startstop</b> for the start, stop, goodbye, locked, mode and countdown sounds (10min, 1min, 30sec …), <b>loading</b> and <b>goodbye</b> for the start and end pictures. Choose <b>Pack</b> under Content in the session window, and “The pack's own sounds” as narrator for its sounds and pictures. Packs are only read, never changed.</p>
        <p class="small">Add the folders your packs are in (a folder full of packs, or a single pack). Your own BooruWare Packs folder is always read too.</p>
        <div class="gc-narr-list" id="gcPackFolderList">${folders.map((f, i) => `<div class="dev"><div><b>${esc(f.name)}</b><br><span class="small">${esc(f.path)}${f.exists ? '' : ' · <span class="gc-warn">folder not found</span>'}</span></div>${bb.local ? `<button class="btn" data-rm="${i}">Remove</button>` : ''}</div>`).join('') || '<p class="small">No pack folders added yet.</p>'}</div>
        <div class="row" style="margin-top:8px">${bb.local ? '<button class="btn primary" id="gcAddPackFolder">Add pack folder…</button><button class="btn" id="gcOpenPacks">Open BooruWare Packs folder</button>' : ''}</div>
        <div class="gc-narr-list">${PACKS.map(p => `<div class="dev"><div><b>${esc(p.label)}</b><br><span class="small">${esc(packInfoText(p))}</span></div></div>`).join('') || '<p class="small">No packs found yet.</p>'}</div>

        <div class="set-label" style="margin-top:22px">Narrators</div>
        <p class="small">Narrators live in BooruWare's <b>data\\addons\\goon-controller\\Narrators</b> folder, one folder per narrator:</p>
        <pre class="gc-tree">Narrators\\
  Anna\\                   (the narrator's name)
    start.mp3            plays when a session starts (start2.mp3 … one is picked)
    goodbye.mp3          plays at the end
    start.png            optional picture shown at the start
    goodbye.png          optional picture shown at the end
    lock.png             optional picture shown when the lock starts (locked mode)
    lines.txt            optional: text popups, one per line (any .txt file works);
                         write \\n inside a line for a line break
    close.txt            optional: text for the popup close buttons, one per line
    hello.mp3 …          everything else plays during the session
    3 rare line.mp3      a number 1–5 at the front: 1 = often … 5 = rarely
    30sec_1.mp3          plays when 30 seconds are left (10sec_…, 2min_… also work;
                         with several versions of the same time, one is picked)
    locked_1.mp3         plays when the lock starts in locked mode
  lines.txt, close.txt   files right in the Narrators folder are shared: used with
  start.png, goodbye.png every narrator (and with no narrator). A narrator's own
  lock.png               close.txt and pictures are used instead of the shared ones;
                         a narrator's lines.txt is added to the shared lines
    spicy\\               optional: clips in a folder named after a mode
                         (calm, normal, spicy, intense, custom) only play in that mode</pre>
        <p class="small">Audio: mp3, ogg, wav, m4a, opus, flac. Without a start/goodbye picture, a random picture from the session is used.</p>
        <div class="row">${bb.local ? '<button class="btn" id="gcOpen2">Open Narrators folder</button>' : ''}<button class="btn" id="gcRefresh">Refresh</button></div>
        <div class="gc-narr-list">${narrators.map(n => `<div class="dev"><div><b>${esc(n.name)}</b><br><span class="small">${n.clips.length} clips · ${n.start.length} start · ${n.goodbye.length} goodbye · ${n.cues.length} timed · ${n.locked.length} locked${n.lineFiles.length ? ' · text lines' : ''}${n.closeFiles.length ? ' · close lines' : ''}${n.startImg.length || n.goodbyeImg.length ? ' · pictures' : ''}</span></div></div>`).join('') || '<p class="small">No narrators found yet.</p>'}</div>
        <div class="set-label" style="margin-top:22px">Subliminals</div>
        <p class="small">Switch them on in the session window, under <i>Subliminals</i>. The spiral is made by Goon Controller itself and is the same for every pack. Packs decide the words, pictures and sounds of the flashes. They live in BooruWare's <b>data\\addons\\goon-controller\\Subliminals</b> folder, one folder per pack:</p>
        <pre class="gc-tree">Subliminals\\
  Trance\\                 (the pack's name)
    words.txt            text flashes, one per line (any .txt file works);
                         write \\n inside a line for a line break
    pic1.png …           pictures for picture flashes (png, jpg, gif, webp)
    snap.mp3 …           sounds that play with every flash
    text_click.mp3       a name starting with "text": only with text flashes
    image_snap.mp3       a name starting with "image": only with picture flashes
    loop_whispers.mp3    a name starting with "loop" (or files in a "background"
                         folder): subliminal audio that plays quietly through the
                         whole session, one track after another</pre>
        <p class="small">Without a pack, or a pack without a .txt file, a few built-in words are used. Without sounds, the built-in click or finger snap can be used, and without audio tracks the built-in hypnotic hum. Picture flashes can also use the session's own content.</p>
        <div class="row">${bb.local ? '<button class="btn" id="gcOpen3">Open Subliminals folder</button>' : ''}</div>
        <div class="gc-narr-list">${packs.map(p => `<div class="dev"><div><b>${esc(p.name)}</b><br><span class="small">${packInfo(p)}</span></div></div>`).join('') || '<p class="small">No packs found yet.</p>'}</div>`;
      if ($('#gcOpen3', box)) $('#gcOpen3', box).onclick = () => bb.openFolder('Subliminals');
      if ($('#gcOpenPacks', box)) $('#gcOpenPacks', box).onclick = () => bb.openFolder('Packs');
      const saveFolders = async list => {
        try { await bb.setExtFolders(list); } catch { bb.toast('Could not save the pack folders'); }
        bb.openSettingsTab();
      };
      if ($('#gcAddPackFolder', box)) $('#gcAddPackFolder', box).onclick = async () => {
        let path = '';
        try { path = await bb.pickFolder('Choose a folder with GoonController packs (or one pack)', folders[0] ? folders[0].path : ''); } catch { }
        if (!path) return;
        if (folders.some(f => f.path.toLowerCase() === path.toLowerCase())) { bb.toast('That folder is already added'); return; }
        saveFolders(folders.map(f => f.path).concat([path]));
      };
      $$('[data-rm]', box).forEach(b => b.onclick = () => saveFolders(folders.filter((f, i) => i !== +b.dataset.rm).map(f => f.path)));
      if ($('#gcOpen2', box)) $('#gcOpen2', box).onclick = () => bb.openFolder('Narrators');
      $('#gcRefresh', box).onclick = () => bb.openSettingsTab();
    },
  });

  // did the last session stop without ending (the page crashed or the PC turned off)?
  const MARK = 'gc-session-running';
  try {
    const last = JSON.parse(localStorage.getItem(MARK) || 'null');
    if (last) {
      localStorage.removeItem(MARK);
      bb.log(`The last session (${last.kind}, ${last.mode}) stopped without ending, around ${new Date(last.at).toLocaleString()}: ${last.left} left, ${last.pops} popups, ${last.videos} videos on screen${last.file ? ', last file ' + last.file : ''}`);
      setTimeout(() => bb.toast('The last Goon Controller session stopped unexpectedly. Tips: Help › Troubleshooting'), 1500);
    }
  } catch { }

  bb.addHelp({
    title: 'Goon Controller',
    html: [
      ['A session stops, or the window goes blank (“This page is having a problem”)', `<p>The window ran out of memory, usually from many videos, large GIFs or very large videos at once. BooruWare notes it in <code>data\\log.txt</code> (with the last file shown) and tells you at the next start.</p><ul>
        <li>Tick <b>Light mode</b> in the session window: fewer videos and GIFs at once, smaller pictures.</li>
        <li>Use a calmer mode, or in Custom lower <i>Videos</i>, <i>GIFs</i> and <i>Popups on screen</i>.</li>
        <li>Leave out very long or 4K videos and huge GIFs (put them in a different folder, or use <code>-type:video</code> in a tag search).</li>
        <li>Close other heavy programs and browser tabs while a session runs.</li>
        <li>If it keeps happening, send the last lines of <code>data\\log.txt</code>.</li></ul>`],
      ['A picture or video never shows up', `<p>That file couldn't be read (damaged, or a format the browser can't play, such as MKV/AVI). It is skipped for the rest of the session and its name is written to <code>data\\log.txt</code>.</p>`],
      ['The narrator is silent', `<ul>
        <li>Check that a narrator is chosen and the volume isn't 0, and that you didn't press <b>M</b> (mute).</li>
        <li>Audio must be mp3, ogg, wav, m4a, opus or flac, inside <code>data\\addons\\goon-controller\\Narrators\\&lt;name&gt;</code>.</li>
        <li>Clips in a mode folder (calm, spicy …) only play in that mode.</li>
        <li>After adding files, press <b>Refresh</b> in Settings › Goon Controller.</li></ul>`],
      ['Timed clips play at the wrong moment', `<p>The name must start with the time, then a separator: <code>30sec_1.mp3</code>, <code>10s-a.mp3</code>, <code>2min_1.mp3</code>. Times longer than the session are skipped.</p>`],
      ["I can't get out of a session", `<p><b>Esc</b> is panic on the PC and always works, even when locked. If Esc doesn't react, click the session once first. On a phone or tablet, leaving full screen (the Back gesture) ends the session at once.</p>`],
      ["Text popups or close-button lines don't appear", `<ul><li>Text lines go in a .txt file (e.g. <code>lines.txt</code>) in the narrator's folder or right in the Narrators folder, one line per popup.</li><li>Close-button lines go in <code>close.txt</code>, and the <i>Close button on popups</i> box must be ticked.</li><li>In Custom mode, <i>Text popup about every</i> must not be 0.</li></ul>`],
      ['Subliminals: no spiral or no flashes', `<ul>
        <li>Tick <b>Subliminals</b> in the session window and press <b>I understand</b> under the note.</li>
        <li>Check that <b>Spiral overlay</b>, <b>Text flashes</b> or <b>Picture flashes</b> are ticked, and that <b>Strength</b> isn't very low.</li>
        <li>Picture flashes from the pack need pictures in the pack's folder. After adding files, close and open the session window again.</li>
        <li>Feeling dizzy or unwell? Press <b>Esc</b> and stop. Don't use subliminals if you have epilepsy or have had a seizure from flashing lights.</li></ul>`],
      ['A pack is missing or empty', `<ul>
        <li>Add the folder that holds your packs in <b>Settings › Goon Controller › Add pack folder…</b> (a folder full of packs, or one pack folder).</li>
        <li>A pack needs pictures or videos in <code>popups\\images</code>, <code>popups\\videos</code> or <code>wallpaper</code>.</li>
        <li>Videos must be mp4, webm or mov (wmv and avi can't play here).</li>
        <li>After adding files, close and open the session window again.</li></ul>`],
      ['Video mode says the video is too short', `<p>The chosen video must last the whole session. Choose a longer video or a shorter session, or tick <b>Use the video's length as the session length</b>.</p>`],
    ].map(([q, a]) => `<details class="trouble"><summary>${q}</summary><div>${a}</div></details>`).join(''),
  });

  const ICON = '<svg viewBox="0 0 24 24"><path d="M12 3c1.5 3 5 5 5 9.5a5 5 0 0 1-10 0c0-2 1-3.5 2-4.5 0 2 1 3 2 3 0-3-1-5 1-8z"/></svg>';
  bb.addTopButton({ title: 'Goon Controller: start a session', icon: ICON, onClick: openSetup });
  // make sure the Narrators and Subliminals folders exist
  bb.files('Narrators').catch(() => { });
  bb.files('Subliminals').catch(() => { });
  bb.files('Packs').catch(() => { });
});
