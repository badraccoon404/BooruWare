/* Paywall - addon for BooruWare
   Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.

   An optional, self-chosen paywall over your own library: posts are blurred until you unlock them with credits.
   Credits come from credit packs on Throne (supporting Badraccoon404), added in the Paywall window.
   Two modes (Easy, Hard) set the price per post, the spending limit and the quick way out. Safeguards that can't be
   switched off: the spending limit, and a way to turn it off that never costs money (24 hours of waiting).
   It never touches your files or encryption. */
'use strict';
BB.addon('paywall', bb => {
  const esc = bb.esc;
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
  const LOCK = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/><circle cx="12" cy="16" r="1.2" fill="currentColor"/></svg>';
  const DAY = 864e5;
  const WAIT_HOURS = 24;            // the free way out: always 24 hours, not adjustable
  // the two modes: price per post, starting credits, the quick way out, and the spending limit ($ per 14 days)
  const MODES = {
    easy: { name: 'Easy', perPost: 5, start: 200, offCost: 50, cap: 20, capDays: 14 },
    hard: { name: 'Hard', perPost: 10, start: 200, offCost: 100, cap: 10, capDays: 14 },
  };
  const DEF_CFG = { mode: 'easy', perPost: 5, perDollar: 100, cap: 20, capDays: 14, offCost: 50 };
  const VOICES_SOON = true;         // voice lines: the code works, the section shows "Coming soon" until there are packs to ship
  let d = { state: 'off', credits: 0, unlocked: {}, refills: [], spent: 0, offAt: 0, cfg: Object.assign({}, DEF_CFG) };
  const on = () => d.state === 'on';
  const save = () => bb.data.save(d).catch(() => bb.toast('Could not save the paywall'));
  const n = x => Number(x).toLocaleString();
  const usd = x => '$' + (Math.round(x * 100) / 100).toLocaleString();
  // money added within the limit's window (14 days in both modes; older setups: 30)
  const capDays = () => d.cfg.capDays || 30;
  const capUsd = () => d.cfg.cap != null ? d.cfg.cap : (d.cfg.capMonth || 20);
  const month = () => d.refills.filter(r => Date.now() - r.at < capDays() * DAY).reduce((a, r) => a + r.usd, 0);
  const cr = x => n(x) + ' credit' + (x === 1 ? '' : 's');
  const waitLeft = () => d.offAt ? Math.max(0, d.offAt + WAIT_HOURS * 36e5 - Date.now()) : -1;
  const dur = ms => { const h = Math.floor(ms / 36e5), m = Math.ceil((ms % 36e5) / 6e4); return h ? `${h} h ${m} min` : `${m} min`; };

  // ---------------------------------------------------------------- voice lines / sounds
  // data\addons\paywall\Voices\<pack name>\  - a file's name says when it plays (several per moment: one is picked at random):
  //   on…  turned on      off…  turned off       unlock…  a post unlocked     refill…  credits added
  //   empty…  just ran out of credits             broke…  tried to unlock without enough credits
  // Files directly in Voices\ are used with every pack.
  const AUDIO = /\.(mp3|ogg|oga|opus|wav|m4a|aac|flac|webm)$/i;
  const EVENTS = ['on', 'off', 'unlock', 'refill', 'empty', 'broke'];
  const EVENT_NAMES = { on: 'Turned on', off: 'Turned off', unlock: 'Post unlocked', refill: 'Credits added', empty: 'Ran out of credits', broke: 'Not enough credits' };
  let packs = {}, playing = null;
  async function loadVoices() {
    packs = {};
    let files = [];
    try { files = await bb.files('Voices'); } catch { }
    const shared = {};
    for (const f of files) {
      if (!AUDIO.test(f.name)) continue;
      const low = f.name.toLowerCase();
      const ev = EVENTS.find(e => new RegExp('^' + e + '(?=[\\s_\\-.\\d(]|$)').test(low));
      if (!ev) continue;
      const parts = f.p.split('/');                   // Voices/<pack>/file  or  Voices/file
      const into = parts.length >= 3 ? (packs[parts[1]] = packs[parts[1]] || {}) : shared;
      (into[ev] = into[ev] || []).push(bb.fileUrl(f.p));
    }
    packs[''] = shared;                                 // "" = only the shared files
    for (const k of Object.keys(packs)) if (k) for (const e of EVENTS) packs[k][e] = (packs[k][e] || []).concat(shared[e] || []);
  }
  function sound(ev, then) {
    const v = d.voice || {};
    const list = (packs[v.pack || ''] || {})[ev] || [];
    if (!list.length || v.mute) { if (then) then(); return; }
    try { if (playing) playing.pause(); } catch { }
    const a = new Audio(list[Math.floor(Math.random() * list.length)]);
    a.volume = Math.max(0, Math.min(1, v.vol == null ? 0.8 : v.vol));
    playing = a;
    if (then) { a.onended = then; a.onerror = then; }
    a.play().catch(() => { if (then) then(); });
  }

  // ---------------------------------------------------------------- the gate
  bb.addGate({
    locked: k => on() && !d.unlocked[k],
    viewer(post, box, redraw) {
      const cost = d.cfg.perPost, what = post.type === 'video' ? 'video' : 'post';
      if (d.credits < cost) {
        // not enough for this one: straight to buying credits
        box.innerHTML = `<div class="pw-ico">${LOCK}</div>
          <h3>Out of credits</h3>
          <p>This ${what} costs <b>${cr(cost)}</b>. You have <b>${n(d.credits)}</b>.</p>
          <div class="pw-gate-btns"><button class="btn primary" id="pwBuy">Buy credits</button><button class="btn" id="pwCancel">Cancel</button></div>`;
        if (!box.dataset.broke) { box.dataset.broke = '1'; sound('broke'); }
        $('#pwBuy', box).onclick = () => openPanel('refill');
      } else {
        box.innerHTML = `<div class="pw-ico">${LOCK}</div>
          <h3>Locked</h3>
          <p>Unlock this ${what} for <b>${cr(cost)}</b>. You have <b>${n(d.credits)}</b>.</p>
          <div class="pw-gate-btns"><button class="btn primary" id="pwBuy">Buy ${what} · ${cr(cost)}</button><button class="btn" id="pwCancel">Cancel</button></div>`;
        $('#pwBuy', box).onclick = async () => {
          if (d.credits < cost) { redraw(); return; }
          d.credits -= cost; d.spent += cost; d.unlocked[post.key] = 1;
          await save(); updateButton(); bb.refreshGates();
          // the unlock line, then "you're out" when that was the last of the credits
          sound('unlock', d.credits < d.cfg.perPost ? () => sound('empty') : null);
        };
      }
      $('#pwCancel', box).onclick = () => { if (bb.closeViewer) bb.closeViewer(); };
    },
  });

  // switching the addon off in Settings › Addons follows the same rules as turning the paywall off
  bb.vetoDisable(async () => {
    if (!on()) return '';
    if (waitLeft() === 0) { d.state = 'off'; d.offAt = 0; await save(); return ''; }
    return 'The paywall is on. Turn it off in its own window first (wait ' + WAIT_HOURS + ' h for free, or spend ' + cr(d.cfg.offCost) + ').';
  });

  // ---------------------------------------------------------------- top button
  let btn = null, tick = 0;
  function updateButton() {
    if (!btn) return;
    btn.title = on() ? `Paywall: ${n(d.credits)} credits` : 'Paywall (off)';
    $$('.addon-btn').forEach(b => { if (b.title.startsWith('Paywall')) b.title = btn.title; });
  }

  // ---------------------------------------------------------------- the window
  async function openPanel(focus) {
    await loadVoices();
    const m = bb.modal('<div class="pw" id="pwPanel"></div>');
    $('#modal').classList.add('wide');
    draw(m, focus);
  }
  function draw(m, focus) {
    const p = $('#pwPanel', m); if (!p) return;
    if (!on()) return drawSetup(m, p);
    const left = waitLeft(), lim = capUsd(), used = month(), mode = MODES[d.cfg.mode];
    p.innerHTML = `
      <div class="pw-head"><span class="pw-ico">${LOCK}</span><div><h2>Paywall</h2><div class="small">Your library is locked. Unlock posts with credits.${mode ? ' · <b>' + mode.name + ' mode</b>' : ''}</div></div></div>

      <div class="pw-sec" id="pwRefillSec">
        <h3>Refill</h3>
        <p class="small">Get a credit pack on Throne to support Badraccoon404, then add it here. Your limit: <b>${usd(lim)}</b> per ${n(capDays())} days · used <b>${usd(used)}</b>.</p>
        <div class="pw-row pw-packs">${PACKS.map((a, i) => `<button class="btn pw-amt" data-i="${i}">${n(a.credits)} credits</button>`).join('')}
          <span class="pw-now">Current credits: <b>${n(d.credits)}</b></span></div>
        <div class="pw-row"><button class="btn primary" id="pwAdd" disabled>Add credits</button></div>
      </div>

      <div class="pw-sec">
        <h3>Turn the paywall off</h3>
        ${left > 0 ? `<p class="small">Waiting: it can be turned off in <b>${dur(left)}</b>.</p><div class="pw-row"><button class="btn" id="pwCancelWait">Stop waiting (stay locked)</button></div>`
        : left === 0 ? `<p class="small">The waiting time is over.</p><div class="pw-row"><button class="btn primary" id="pwOffNow">Turn it off now</button></div>`
        : `<p class="small">Two ways: wait <b>${n(WAIT_HOURS)} hours</b> (free), or spend <b>${cr(d.cfg.offCost)}</b> to turn it off at once.</p>
           <div class="pw-row"><button class="btn" id="pwWait">Start the ${n(WAIT_HOURS)} h wait</button>
           <button class="btn" id="pwBuyOff" ${d.credits >= d.cfg.offCost ? '' : 'disabled'}>Spend ${cr(d.cfg.offCost)}</button></div>`}
      </div>
      ${voiceSection()}
      <p class="small pw-foot">${n(Object.keys(d.unlocked).length)} posts unlocked · ${n(d.spent)} credits spent · ${cr(d.cfg.perPost)} per post</p>
      <div class="actions"><button class="btn" id="pwClose">Close</button></div>`;
    $('#pwClose', m).onclick = () => bb.closeModal();
    wireVoice(m);
    // refill: pick a pack (its Throne page opens), then add it
    let pack = null;
    $$('.pw-amt', m).forEach(b => b.onclick = () => {
      pack = PACKS[+b.dataset.i];
      $$('.pw-amt', m).forEach(x => x.classList.toggle('on', x === b));
      const add = $('#pwAdd', m); add.disabled = false; add.textContent = `Add ${n(pack.credits)} credits`;
      bb.openUrl(pack.url || bb.supportUrl);
    });
    $('#pwAdd', m).onclick = () => {
      if (!pack) return;
      if (month() + pack.usd > lim) {
        const next = d.refills.filter(r => Date.now() - r.at < capDays() * DAY).sort((a, b) => a.at - b.at)[0];
        bb.toast(`That's over your limit of ${usd(lim)} per ${capDays()} days (${usd(Math.max(0, lim - month()))} left)` + (next ? `. More frees up on ${new Date(next.at + capDays() * DAY).toLocaleDateString()}` : ''));
        return;
      }
      const p_ = pack;
      confirmBox(m, `Add ${n(p_.credits)} credits?`, `Did you really spend those <b>${usd(p_.usd)}</b>?`, 'Yes, I did', async () => {
        d.credits += p_.credits; d.refills.push({ at: Date.now(), usd: p_.usd });
        await save(); updateButton(); bb.refreshGates(); draw(m);
        sound('refill');
        bb.toast(`+${n(p_.credits)} credits. Thank you for the support!`);
      });
    };
    // turning off
    const w = $('#pwWait', m); if (w) w.onclick = async () => { d.offAt = Date.now(); await save(); draw(m); bb.toast(`The paywall can be turned off in ${WAIT_HOURS} h`); };
    const cw = $('#pwCancelWait', m); if (cw) cw.onclick = async () => { d.offAt = 0; await save(); draw(m); };
    const off = $('#pwOffNow', m); if (off) off.onclick = async () => { d.state = 'off'; d.offAt = 0; await save(); updateButton(); bb.refreshGates(); draw(m); sound('off'); bb.toast('Paywall off'); };
    const buy = $('#pwBuyOff', m); if (buy) buy.onclick = () => confirmBox(m, `Spend ${cr(d.cfg.offCost)}?`, 'The paywall turns off right away. Your credits left and unlocked posts are kept for next time.', 'Spend and turn off', async () => {
      if (d.credits < d.cfg.offCost) return;
      d.credits -= d.cfg.offCost; d.spent += d.cfg.offCost; d.state = 'off'; d.offAt = 0;
      await save(); updateButton(); bb.refreshGates(); draw(m); sound('off'); bb.toast('Paywall off');
    });
    if (focus === 'refill') $('#pwRefillSec', m).scrollIntoView({ block: 'nearest' });
    clearInterval(tick);
    tick = setInterval(() => { if (!$('#pwPanel', m)) clearInterval(tick); else if (waitLeft() >= 0 && !$('.pw-confirm', m)) draw(m); }, 60000);
  }

  // setting it up and turning it on (twice confirmed)
  function drawSetup(m, p) {
    let pick = MODES[d.cfg.mode] ? d.cfg.mode : 'easy';
    p.innerHTML = `
      <div class="pw-head"><span class="pw-ico">${LOCK}</span><div><h2>Paywall</h2><div class="small">Off. Nothing is locked.${d.credits ? ' · Credits: <b>' + n(d.credits) + '</b>' : ''}</div></div></div>
      <p>An optional paywall over your own library, as a game and a way to support Badraccoon404. When it's on, <b>every post is blurred</b> until you unlock it with credits. Credits come from credit packs on Throne. Posts you unlock stay unlocked.</p>
      <div class="pw-modes">${Object.keys(MODES).map(k => { const x = MODES[k]; return `<button class="pw-mode" data-m="${k}"><b>${x.name}</b>
        <span>${cr(x.perPost)} per post</span><span>Start with ${n(x.start)} credits</span><span>${cr(x.offCost)} to turn it off early</span><span>Spend up to ${usd(x.cap)} per ${x.capDays} days</span></button>`; }).join('')}</div>
      <p class="small">Turning it off for free: wait <b>${WAIT_HOURS} hours</b>, in both modes. Your files, folders and encryption are never touched: the paywall only hides posts inside BooruWare.</p>
      <div class="actions"><button class="btn" id="pwClose">Close</button><button class="btn primary" id="pwOn">Turn the paywall on…</button></div>`;
    const mark = () => $$('.pw-mode', m).forEach(b => b.classList.toggle('on', b.dataset.m === pick));
    $$('.pw-mode', m).forEach(b => b.onclick = () => { pick = b.dataset.m; mark(); });
    mark();
    $('#pwClose', m).onclick = () => bb.closeModal();
    $('#pwOn', m).onclick = () => {
      const x = MODES[pick];
      const cfg = { mode: pick, perPost: x.perPost, perDollar: 100, cap: x.cap, capDays: x.capDays, offCost: x.offCost };
      // first confirmation
      confirmBox(m, `Turn the paywall on (${x.name})?`, `Every post in your library will be blurred until you unlock it: <b>${cr(cfg.perPost)}</b> per post. You start with <b>${n(x.start)} credits</b> and can spend at most <b>${usd(cfg.cap)}</b> per ${cfg.capDays} days. Turning it off takes <b>${n(WAIT_HOURS)} hours</b> of waiting or <b>${cr(cfg.offCost)}</b>.`, 'Continue', () => {
        // second confirmation: type it
        const q = $('#pwPanel', m);
        q.innerHTML = `<h2>Last check</h2><p>Type <b>LOCK</b> to turn the paywall on.</p>
          <div class="pw-row"><input type="text" id="pwType" autocomplete="off" spellcheck="false" placeholder="LOCK"></div>
          <div class="actions"><button class="btn" id="pwBack">Cancel</button><button class="btn danger" id="pwGo" disabled>Turn it on</button></div>`;
        const inp = $('#pwType', m); inp.focus();
        inp.oninput = () => { $('#pwGo', m).disabled = inp.value.trim().toUpperCase() !== 'LOCK'; };
        $('#pwBack', m).onclick = () => draw(m);
        $('#pwGo', m).onclick = async () => {
          d.cfg = cfg; d.state = 'on'; d.offAt = 0; d.since = Date.now();
          d.credits = Math.max(d.credits, x.start);      // starting credits: topped up to this, never stacked on top
          await save(); updateButton(); bb.refreshGates(); draw(m);
          sound('on');
          bb.toast('Paywall on (' + x.name + ')');
        };
      });
    };
  }
  function voiceSection() {
    const v = d.voice || {}, names = Object.keys(packs).filter(k => k).sort();
    const have = e => ((packs[v.pack || ''] || {})[e] || []).length;
    if (VOICES_SOON) return `<div class="pw-sec pw-soon"><h3>Voice lines</h3><div class="pw-soon-body">
      <div class="pw-row"><select disabled><option>No packs yet</option></select><input type="range" disabled><label class="check"><input type="checkbox" disabled> Mute</label></div>
      <div class="pw-evs">${EVENTS.map(e => `<button class="btn pw-ev" disabled>▶ ${EVENT_NAMES[e]}</button>`).join('')}</div></div>
      <div class="pw-soon-tag">Coming soon</div></div>`;
    return `<div class="pw-sec"><h3>Voice lines</h3>
      <div class="pw-row"><select id="pwPack"><option value="">${names.length ? 'No pack (only shared files)' : 'No packs yet'}</option>${names.map(k => `<option value="${esc(k)}" ${v.pack === k ? 'selected' : ''}>${esc(k)}</option>`).join('')}</select>
        <input type="range" id="pwVol" min="0" max="1" step="0.05" value="${v.vol == null ? 0.8 : v.vol}" title="Volume">
        <label class="check"><input type="checkbox" id="pwMute" ${v.mute ? 'checked' : ''}> Mute</label>
        ${bb.local ? '<button class="btn" id="pwVoices">Open the Voices folder</button>' : ''}</div>
      <div class="pw-evs">${EVENTS.map(e => `<button class="btn pw-ev" data-e="${e}" title="Play one" ${have(e) ? '' : 'disabled'}>▶ ${EVENT_NAMES[e]} <span class="small">${have(e)}</span></button>`).join('')}</div>
      <p class="small">One folder per pack in <b>data\\addons\\paywall\\Voices</b>. A file's name says when it plays: <b>on</b>, <b>off</b>, <b>unlock</b>, <b>refill</b>, <b>empty</b> (just ran out), <b>broke</b> (tried without enough credits), e.g. <i>unlock 1.mp3</i>, <i>unlock_2.ogg</i>. With several, one is picked at random. Files right in the Voices folder play with every pack.</p></div>`;
  }
  function wireVoice(m) {
    const v = d.voice = d.voice || {};
    const pk = $('#pwPack', m); if (!pk) return;
    pk.onchange = () => { v.pack = pk.value; save(); draw(m); };
    $('#pwVol', m).oninput = e => { v.vol = +e.target.value; save(); };
    $('#pwMute', m).onchange = e => { v.mute = e.target.checked; save(); };
    $$('.pw-ev', m).forEach(b => b.onclick = () => { const mu = v.mute; v.mute = false; sound(b.dataset.e); v.mute = mu; });
    const of = $('#pwVoices', m); if (of) of.onclick = async () => { await bb.openFolder('Voices'); bb.toast('Add your files, then reopen this window'); };
  }
  function confirmBox(m, title, html, ok, fn) {
    const p = $('#pwPanel', m);
    p.insertAdjacentHTML('beforeend', `<div class="pw-confirm"><div class="pw-confirm-box"><h3>${esc(title)}</h3><p>${html}</p>
      <div class="actions"><button class="btn" id="pwNo">Cancel</button><button class="btn primary" id="pwYes">${esc(ok)}</button></div></div></div>`);
    $('#pwNo', m).onclick = () => { $('.pw-confirm', m).remove(); };
    $('#pwYes', m).onclick = () => { $('.pw-confirm', m).remove(); fn(); };
  }

  // ---------------------------------------------------------------- the amounts and their Throne links (links.json, made by the developer)
  let PACKS = [[100, 1], [200, 2], [500, 5], [1000, 10]].map(([c, u]) => ({ credits: c, usd: u, url: '' }));
  async function loadLinks() {
    try {
      const r = await fetch('/addons/paywall/links.json', { cache: 'no-store' });
      const j = await r.json();
      if (Array.isArray(j.packs) && j.packs.length) PACKS = j.packs.filter(a => +a.credits > 0 && +a.usd > 0).map(a => ({ credits: +a.credits, usd: +a.usd, url: String(a.url || '') })).slice(0, 8);
    } catch { }
  }

  // ---------------------------------------------------------------- start
  loadLinks();
  bb.data.get().then(x => {
    if (x && x.state) d = Object.assign(d, x, { cfg: Object.assign({}, DEF_CFG, x.cfg || {}), unlocked: x.unlocked || {}, refills: x.refills || [] });
    btn = bb.addTopButton({ title: 'Paywall', icon: LOCK, onClick: () => openPanel() });
    loadVoices();
    updateButton();
    bb.refreshGates();
  }).catch(() => { });

  bb.addHelp({
    title: 'Paywall',
    html: `<p><b>What it is:</b> an optional paywall over your own library, as a game and a way to support Badraccoon404. When on, posts are blurred until you unlock them with credits. Credits come from credit packs on Throne (100, 200, 500 or 1000 credits), added in the Paywall window.</p>
      <p><b>Modes:</b> <b>Easy</b>: 5 credits per post, start with 200, 50 credits to turn it off early, up to $20 per 14 days. <b>Hard</b>: 10 credits per post, start with 200, 100 credits to turn it off early, up to $10 per 14 days.</p>
      <p><b>Safeguards:</b> the spending limit, and turning it off never needs money: wait 24 hours (free), or spend credits you already have. It never touches your files or encryption; it only hides posts inside BooruWare. Goon Controller only uses unlocked posts while it's on.</p>
      <p><b>Can't switch the addon off in Settings › Addons?</b> Turn the paywall off in its own window first (the lock button in the top bar).</p>`
  });
});
