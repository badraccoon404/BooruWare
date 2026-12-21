/* Get Real - addon for BooruWare
   Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.

   Downloads free, public posts from Redgifs and Hypnotube into a BooruWare download folder (with their tags),
   so they show up in the library like any other download. For your own personal use. Only on the PC. */
'use strict';
BB.addon('get-real', bb => {
  const esc = bb.esc;
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => Array.from(el.querySelectorAll(s));
  const get = u => fetch(u, { headers: { 'X-BB': '1' }, cache: 'no-store' }).then(r => r.json());
  const post = (u, b) => fetch(u, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-BB': '1' }, body: JSON.stringify(b || {}) }).then(r => r.json());
  const ICON = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="5" width="18" height="14" rx="3"/><path d="M10 9.5v5l4.5-2.5z" fill="currentColor"/></svg>';

  const defaults = {
    site: 'redgifs', rgMode: 'search', htMode: 'links',
    search: '', creator: '', niche: '', order: 'trending', reddit: '', htLinks: '', htSearch: '',
    videos: true, images: true, quality: 'hd', max: 100, root: 0, folder: 'Get Real',
  };
  // the sites besides Redgifs: how they're searched, what links they take, what they have (videos / pictures)
  const SITES = {
    hypnotube: { name: 'Hypnotube', media: 'videos', modes: [['search', 'Search'], ['links', 'Links']],
      searchPh: 'What to look for', searchHelp: 'Sent like Hypnotube\'s own search box.',
      links: /https?:\/\/(?:www\.)?hypnotube\.com\/[^\s"'<>]+/gi, linkPh: 'https://hypnotube.com/video/…\nhttps://hypnotube.com/channels/…',
      linkHelp: 'Paste Hypnotube links: videos, or a page that lists videos (a channel, a creator\'s uploads, search results). List pages are followed page by page.' },
    civitai: { name: 'Civitai', media: 'both', modes: [['search', 'Tag'], ['creator', 'Creator'], ['links', 'Links']], suggest: true,
      orders: [['newest', 'Newest'], ['reactions', 'Most reactions'], ['comments', 'Most comments']],
      searchPh: 'A tag, e.g.  anime  (suggestions appear as you type)', creatorPh: 'Creator\'s Civitai name (or a civitai.com/user/… link)',
      searchHelp: 'AI-made pictures and videos. Their prompt becomes their tags in your library, the creator an artist tag.',
      links: /https?:\/\/(?:www\.)?civitai\.com\/[^\s"'<>]+/gi, linkPh: 'https://civitai.com/images/…\nhttps://civitai.com/models/…\nhttps://civitai.com/posts/…',
      linkHelp: 'Paste Civitai links: pictures, posts, a model (its gallery) or a user.' },
    pornhub: { name: 'Pornhub', media: 'both', modes: [['search', 'Search'], ['links', 'Links']], whats: [['albums', 'Pictures'], ['gifs', 'GIFs']],
      searchPh: 'What to look for', searchHelp: 'Pictures come from photo albums (every picture in each album found). GIFs are saved as small videos.',
      links: /https?:\/\/(?:[a-z]+\.)?pornhub\.com\/[^\s"'<>]+/gi, linkPh: 'https://www.pornhub.com/album/…\nhttps://www.pornhub.com/gif/…\nhttps://www.pornhub.com/users/…',
      linkHelp: 'Paste Pornhub links: albums, single pictures, GIFs, or a profile (its public pictures and GIFs).' },
    elitebabes: { name: 'EliteBabes', media: 'images', modes: [['search', 'Search'], ['links', 'Links']],
      searchPh: 'A tag (e.g.  redhead) or words', searchHelp: 'Uses the site\'s tag when one is called exactly that, otherwise its search. Whole galleries are saved, with their tags.',
      links: /https?:\/\/(?:www\.)?elitebabes\.com\/[^\s"'<>]+/gi, linkPh: 'https://www.elitebabes.com/…-12345/\nhttps://www.elitebabes.com/model/…/',
      linkHelp: 'Paste EliteBabes links: galleries, or a model\'s or tag\'s page (all its galleries).' },
    pmvhaven: { name: 'PMVHaven', media: 'videos', modes: [['search', 'Search'], ['tag', 'Tag'], ['creator', 'Creator'], ['links', 'Links']],
      orders: [['new', 'Newest'], ['views', 'Most viewed'], ['rated', 'Best rated'], ['liked', 'Most liked']], orderModes: ['tag', 'creator'],
      searchPh: 'What to look for', tagPh: 'A tag, e.g.  hentai', creatorPh: 'Creator\'s name (or a pmvhaven.com/profile/… link)',
      searchHelp: 'PMVs (music video edits) are saved with their tags, performers and creator. Search always lists the best matches first; the order applies to Tag and Creator.',
      links: /https?:\/\/(?:www\.)?pmvhaven\.com\/[^\s"'<>]+/gi, linkPh: 'https://pmvhaven.com/video/…',
      linkHelp: 'Paste PMVHaven links: videos, or a page that lists videos (a creator, a tag, search results).' },
    wallhaven: { name: 'Wallhaven', media: 'images', modes: [['search', 'Search'], ['creator', 'Uploader'], ['links', 'Links']],
      orders: [['newest', 'Newest'], ['toplist', 'Top (past year)'], ['favorites', 'Most favorited'], ['views', 'Most viewed'], ['relevance', 'Best match'], ['random', 'Random']],
      searchPh: 'Tags or words, e.g.  anime girls   (+tag = must have it, -tag = must not)', creatorPh: 'Uploader\'s Wallhaven name (or a wallhaven.cc/user/… link)',
      searchHelp: 'Wallpapers in full size, with their tags. The uploader becomes an artist tag.',
      links: /https?:\/\/(?:w\.|www\.)?(?:wallhaven\.cc|whvn\.cc)\/[^\s"'<>]+/gi, linkPh: 'https://wallhaven.cc/w/…\nhttps://wallhaven.cc/user/…/favorites/…\nhttps://wallhaven.cc/tag/…',
      linkHelp: 'Paste Wallhaven links: wallpapers, an uploader, a collection, a tag or a search.' },
  };
  const KEY_INFO = {
    civitai: { ph: 'Needed for adult pictures', help: 'Civitai › your avatar › Settings › API Keys › Add API key. Also switch on "Show mature content".', url: 'https://civitai.com/user/account' },
    wallhaven: { ph: 'Needed for NSFW', help: 'Wallhaven › log in › Settings › Account › API Key: copy it here. Also tick NSFW in Settings › Browsing.', url: 'https://wallhaven.cc/settings/account' },
  };
  const sx = site => {
    o.sx = o.sx || {};
    const S = SITES[site];
    const x = o.sx[site] = Object.assign({ mode: S.modes[0][0], q: '', creator: '', links: '', order: S.orders ? S.orders[0][0] : '', what: 'albums' }, o.sx[site] || {});
    if (!S.modes.some(md => md[0] === x.mode)) x.mode = S.modes[0][0];
    return x;
  };
  let o = Object.assign({}, defaults);
  let keyState = {};
  let found = [];                 // "From Reddit / links": what was found on Redgifs
  let loaded = false;
  let pollT = 0, since = 0;

  async function load() {
    if (loaded) return;
    try { const d = await bb.data.get(); if (d && d.opts) o = Object.assign({}, defaults, d.opts); } catch { }
    // Hypnotube's settings from before the other sites were added
    if (!o.sx || !o.sx.hypnotube) { o.sx = o.sx || {}; o.sx.hypnotube = { mode: o.htMode || 'links', links: o.htLinks || '', q: o.htSearch || '' }; }
    if (!SITES[o.site] && o.site !== 'redgifs') o.site = 'redgifs';
    loaded = true;
  }
  let saveT = 0;
  const save = () => { clearTimeout(saveT); saveT = setTimeout(() => bb.data.save({ opts: o }).catch(() => { }), 500); };

  // ---------------------------------------------------------------- the window
  async function open() {
    if (!bb.local) { bb.toast('Get Real downloads on the PC only'); return; }
    await load();
    let info = null;
    try { info = await get('/api/fetch/info'); } catch { }
    try { keyState = await post('/api/getreal/keys', {}); } catch { }
    const roots = (info && info.roots) || [];
    const folders = (info && info.folders) || [];
    const m = bb.modal(`<div class="gr">
      <div class="gr-head"><span class="gr-ico">${ICON}</span><div><h2>Get Real</h2>
        <div class="small">Free, public posts only, for your own personal use. Saved with their tags into your library.</div></div></div>
      <div class="gr-row"><div class="seg" id="grSite">
        <button data-v="redgifs">Redgifs</button>${Object.keys(SITES).map(k => `<button data-v="${k}">${SITES[k].name}</button>`).join('')}</div></div>
      <div id="grBody"></div>
      <div class="gr-sec">
        <div class="gr-row"><label class="gr-lbl">Save to</label>
          ${roots.length > 1 ? `<select id="grRoot">${roots.map((r, i) => `<option value="${i}">${esc(r)}</option>`).join('')}</select>` : `<span class="small gr-root">${esc(roots[0] || 'BooruWare\\Downloads')}</span>`}
          <span class="small">›</span>
          <input id="grFolder" list="grFolders" placeholder="Folder name" spellcheck="false">
          <datalist id="grFolders"></datalist></div>
        <div class="gr-row"><label class="gr-lbl">How many</label><input id="grMax" type="number" min="0" step="10" class="gr-num"><span class="small">new posts at most (0 = all of them)</span></div>
      </div>
      <div id="grRun" class="gr-run hidden">
        <div class="gr-status" id="grStatus"></div>
        <div class="gr-counts small" id="grCounts"></div>
        <pre class="gr-log" id="grLog"></pre>
      </div>
      <div class="gr-msg" id="grMsg"></div>
      <div class="actions"><button class="btn" id="grClose">Close</button><button class="btn hidden" id="grStop">Stop</button><button class="btn primary" id="grGo">Download</button></div>
    </div>`);
    $('#modal').classList.add('wide');
    const rootSel = $('#grRoot', m);
    const fillFolders = () => {
      const ri = rootSel ? +rootSel.value : 0;
      $('#grFolders', m).innerHTML = (folders[ri] || []).map(f => `<option value="${esc(f)}">`).join('');
    };
    if (rootSel) { rootSel.value = String(Math.min(o.root, roots.length - 1)); rootSel.onchange = () => { o.root = +rootSel.value; fillFolders(); save(); }; }
    fillFolders();
    $('#grFolder', m).value = o.folder;
    $('#grFolder', m).oninput = e => { o.folder = e.target.value; save(); };
    $('#grMax', m).value = o.max;
    $('#grMax', m).oninput = e => { o.max = Math.max(0, parseInt(e.target.value, 10) || 0); save(); };
    $$('#grSite button', m).forEach(b => b.onclick = () => { o.site = b.dataset.v; found = []; save(); draw(m); });
    $('#grClose', m).onclick = () => { stopPoll(); bb.closeModal(); };
    bb.onModalCancel(stopPoll);
    $('#grGo', m).onclick = () => start(m);
    $('#grStop', m).onclick = async () => { $('#grStop', m).disabled = true; try { await post('/api/fetch/stop'); } catch { } };
    draw(m);
    // a download that is already running (also one from the Download page) is shown right away
    since = 0; poll(m, true);
  }

  // the part that depends on the site and the way of finding posts
  function draw(m) {
    $$('#grSite button', m).forEach(b => b.classList.toggle('on', b.dataset.v === o.site));
    const body = $('#grBody', m);
    if (o.site === 'redgifs') {
      const mode = o.rgMode;
      const orderSel = (opts) => `<select id="grOrder">${opts.map(([v, n]) => `<option value="${v}" ${o.order === v ? 'selected' : ''}>${n}</option>`).join('')}</select>`;
      body.innerHTML = `
        <div class="gr-row"><div class="seg" id="grMode">
          <button data-v="search">Search</button><button data-v="creator">Creator</button><button data-v="niche">Niche</button><button data-v="reddit">From Reddit / links</button></div></div>
        ${mode === 'search' ? `<div class="gr-row"><input id="grQ" class="gr-wide" placeholder="A tag, e.g.  hentai  (suggestions appear as you type)" spellcheck="false">${orderSel([['trending', 'Trending'], ['top', 'Top'], ['latest', 'Latest']])}</div>` : ''}
        ${mode === 'creator' ? `<div class="gr-row"><input id="grQ" class="gr-wide" placeholder="Creator's Redgifs name (or a redgifs.com/users/… link)" spellcheck="false">${orderSel([['latest', 'Newest'], ['top', 'Top']])}</div>` : ''}
        ${mode === 'niche' ? `<div class="gr-row"><input id="grQ" class="gr-wide" placeholder="Niche name, e.g.  hentai  (suggestions appear as you type)" spellcheck="false">${orderSel([['trending', 'Trending'], ['top', 'Top'], ['latest', 'Latest']])}</div>` : ''}
        ${mode === 'search' || mode === 'niche' ? '<div id="grSugg" class="gr-sugg hidden"></div>' : ''}
        ${mode === 'reddit' ? `
          <p class="small gr-tip">Paste anything from Reddit: post or video links, <b>u/</b>usernames, <b>r/</b>subreddits, or Redgifs links (several at once is fine). BooruWare finds the matching posts, creators and niches on <b>Redgifs</b>, where most Reddit videos really live. Reddit itself isn't visited.</p>
          <textarea id="grText" rows="5" placeholder="e.g.\nhttps://www.redgifs.com/watch/…\nu/SomeCreator\nr/SomeSubreddit" spellcheck="false"></textarea>
          <div class="gr-row"><button class="btn" id="grFind">Find on Redgifs</button><span class="small" id="grFindMsg"></span></div>
          <div id="grFound" class="gr-found"></div>
          <details class="gr-help"><summary class="small">How do I get a Reddit video's link?</summary>
            <p class="small">On Reddit, most videos are Redgifs videos. Open the post and use <b>Share › Copy link</b> on the video itself, or right-click the video and choose <b>Copy video address</b>, then paste it here. Just the post's link doesn't work (BooruWare doesn't read Reddit). For everything from one person, paste their Reddit profile link or <b>u/name</b>: many creators use the same name on Redgifs. For a subreddit, paste <b>r/name</b>: it's matched to the Redgifs niche with that name, or searched for.</p></details>` : ''}
        <div class="gr-row"><label class="check"><input type="checkbox" id="grVid"> Videos</label><label class="check"><input type="checkbox" id="grImg"> Pictures</label>
          <span class="gr-gap"></span><div class="seg small-seg" id="grQual"><button data-v="hd">HD</button><button data-v="sd">Smaller files</button></div></div>`;
      $$('#grMode button', m).forEach(b => { b.classList.toggle('on', b.dataset.v === mode); b.onclick = () => { o.rgMode = b.dataset.v; save(); draw(m); }; });
      const q = $('#grQ', m);
      if (q) {
        q.value = o[mode] || '';
        q.oninput = () => { o[mode] = q.value; save(); suggest(m, q.value); };
        q.onblur = () => setTimeout(() => hideSugg(m), 150);
        q.onfocus = () => { if (q.value.trim().length >= 2) suggest(m, q.value); };
        q.onkeydown = e => {
          const items = $$('#grSugg [data-k]', m), on = items.findIndex(x => x.classList.contains('on'));
          if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && items.length) {
            e.preventDefault();
            const n = e.key === 'ArrowDown' ? (on + 1) % items.length : (on <= 0 ? items.length - 1 : on - 1);
            items.forEach((x, i) => x.classList.toggle('on', i === n));
            items[n].scrollIntoView({ block: 'nearest' });
          } else if (e.key === 'Enter') {
            e.preventDefault();
            if (on >= 0) items[on].click(); else { hideSugg(m); start(m); }
          } else if (e.key === 'Escape' && !$('#grSugg', m).classList.contains('hidden')) { e.preventDefault(); e.stopPropagation(); hideSugg(m); }
        };
      }
      const ord = $('#grOrder', m); if (ord) { if (![...ord.options].some(x => x.value === o.order)) o.order = ord.options[0].value; ord.value = o.order; ord.onchange = () => { o.order = ord.value; save(); }; }
      $('#grVid', m).checked = o.videos; $('#grImg', m).checked = o.images;
      $('#grVid', m).onchange = e => { o.videos = e.target.checked; save(); };
      $('#grImg', m).onchange = e => { o.images = e.target.checked; save(); };
      $$('#grQual button', m).forEach(b => { b.classList.toggle('on', b.dataset.v === o.quality); b.onclick = () => { o.quality = b.dataset.v; save(); draw(m); }; });
      const ta = $('#grText', m);
      if (ta) {
        ta.value = o.reddit; ta.oninput = () => { o.reddit = ta.value; found = []; drawFound(m); save(); };
        $('#grFind', m).onclick = () => find(m);
        drawFound(m);
      }
    } else {
      const S = SITES[o.site], x = sx(o.site), mode = x.mode;
      const field = mode === 'creator' ? 'creator' : mode === 'tag' ? 'tag' : 'q';
      body.innerHTML = `
        <div class="gr-row"><div class="seg" id="grMode">${S.modes.map(([v, nm]) => `<button data-v="${v}">${nm}</button>`).join('')}</div>
          ${S.orders && mode !== 'links' && (!S.orderModes || S.orderModes.includes(mode)) ? `<select id="grOrder">${S.orders.map(([v, nm]) => `<option value="${v}" ${x.order === v ? 'selected' : ''}>${nm}</option>`).join('')}</select>` : ''}</div>
        ${mode === 'links' ? `<p class="small gr-tip">${S.linkHelp}</p>
          <textarea id="grText" rows="5" placeholder="${esc(S.linkPh)}" spellcheck="false"></textarea>`
        : `<div class="gr-row"><input id="grQ" class="gr-wide" placeholder="${esc(mode === 'creator' ? S.creatorPh : mode === 'tag' ? S.tagPh : S.searchPh)}" spellcheck="false">
            ${S.whats && mode === 'search' ? `<div class="seg small-seg" id="grWhat">${S.whats.map(([v, nm]) => `<button data-v="${v}">${nm}</button>`).join('')}</div>` : ''}</div>
          ${S.suggest && mode === 'search' ? '<div id="grSugg" class="gr-sugg hidden"></div>' : ''}
          <p class="small gr-tip">${S.searchHelp || ''}</p>`}
        ${KEY_INFO[o.site] ? `<div class="gr-row gr-key"><label class="gr-lbl">API key</label><input type="password" id="grKey" placeholder="${keyState[o.site] ? 'Saved (type to replace it)' : KEY_INFO[o.site].ph}" autocomplete="new-password" spellcheck="false">
          <button class="btn" id="grKeySave">Save</button><a href="#" id="grKeyHelp" class="small">Where do I get one?</a></div>` : ''}
        ${o.site === 'wallhaven' ? `<div class="gr-row"><select id="grWhLevel"><option value="nsfw">Only NSFW</option><option value="adult">Sketchy + NSFW</option><option value="all">Everything</option></select>
          <select id="grWhCats"><option value="all">All kinds</option><option value="anime">Anime</option><option value="people">People</option><option value="general">General</option></select></div>` : ''}
        ${S.media === 'both' ? `<div class="gr-row"><label class="check"><input type="checkbox" id="grVid"> Videos${o.site === 'pornhub' ? ' (GIFs)' : ''}</label><label class="check"><input type="checkbox" id="grImg"> Pictures</label>
          ${o.site === 'civitai' ? `<span class="gr-gap"></span><select id="grLevel"><option value="adult">Only adult (R, X, XXX)</option><option value="all">Everything</option></select>` : ''}</div>` : ''}`;
      $$('#grMode button', m).forEach(b => { b.classList.toggle('on', b.dataset.v === mode); b.onclick = () => { x.mode = b.dataset.v; save(); draw(m); }; });
      $$('#grWhat button', m).forEach(b => { b.classList.toggle('on', b.dataset.v === x.what); b.onclick = () => { x.what = b.dataset.v; save(); draw(m); }; });
      const ord = $('#grOrder', m); if (ord) ord.onchange = () => { x.order = ord.value; save(); };
      const ta = $('#grText', m); if (ta) { ta.value = x.links; ta.oninput = () => { x.links = ta.value; save(); }; }
      const q = $('#grQ', m);
      if (q) {
        q.value = x[field] || '';
        q.oninput = () => { x[field] = q.value; save(); if (S.suggest && mode === 'search') suggest(m, q.value); };
        q.onkeydown = e => {
          const items = $$('#grSugg [data-k]', m), on = items.findIndex(z => z.classList.contains('on'));
          if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && items.length) {
            e.preventDefault();
            const k = e.key === 'ArrowDown' ? (on + 1) % items.length : (on <= 0 ? items.length - 1 : on - 1);
            items.forEach((z, i) => z.classList.toggle('on', i === k));
          } else if (e.key === 'Enter') { e.preventDefault(); if (on >= 0) items[on].dispatchEvent(new MouseEvent('mousedown')); else { hideSugg(m); start(m); } }
          else if (e.key === 'Escape' && $('#grSugg', m) && !$('#grSugg', m).classList.contains('hidden')) { e.preventDefault(); e.stopPropagation(); hideSugg(m); }
        };
        if (S.suggest) q.onblur = () => setTimeout(() => hideSugg(m), 150);
      }
      const gv = $('#grVid', m); if (gv) { gv.checked = o.videos; gv.onchange = e => { o.videos = e.target.checked; save(); }; }
      const gi = $('#grImg', m); if (gi) { gi.checked = o.images; gi.onchange = e => { o.images = e.target.checked; save(); }; }
      const lv = $('#grLevel', m); if (lv) { lv.value = o.cvLevel || 'adult'; lv.onchange = () => { o.cvLevel = lv.value; save(); }; }
      const wl = $('#grWhLevel', m); if (wl) { wl.value = o.whLevel || 'nsfw'; wl.onchange = () => { o.whLevel = wl.value; save(); }; }
      const wc = $('#grWhCats', m); if (wc) { wc.value = o.whCats || 'all'; wc.onchange = () => { o.whCats = wc.value; save(); }; }
      const ks = $('#grKeySave', m);
      if (ks) {
        ks.onclick = async () => {
          const v = $('#grKey', m).value.trim();
          const site = o.site, r = await post('/api/getreal/keys', { site, key: v });
          if (!r.ok) { msg(m, r.error || 'Could not save the key.'); return; }
          keyState = r; bb.toast(SITES[site].name + (v ? ' API key saved' : ' API key removed')); draw(m);
        };
        $('#grKeyHelp', m).onclick = e => { e.preventDefault(); msg(m, ''); bb.toast(KEY_INFO[o.site].help); bb.openUrl(KEY_INFO[o.site].url); };
      }
    }
    // "Skip tags": per site, checked before anything is downloaded
    o.skip = o.skip || {};
    body.insertAdjacentHTML('beforeend', `<div class="gr-row gr-skip"><label class="gr-lbl">Skip tags</label>
      <input id="grSkip" class="gr-wide" placeholder="Never download posts with these tags, e.g.  scat, feet, ai_generated, *_futa" spellcheck="false">
      <span class="small gr-skiphelp">Commas between tags · * = any letters · also checks titles</span></div>`);
    const sk = $('#grSkip', m);
    sk.value = o.skip[o.site] || '';
    sk.oninput = () => { o.skip[o.site] = sk.value; save(); };
    // no browser "previously typed" list over Get Real's own suggestions
    $$('.gr input:not([type=checkbox]):not([type=number]), .gr textarea', m).forEach(i => {
      i.setAttribute('autocomplete', 'off'); i.setAttribute('autocorrect', 'off');
      if (i.id !== 'grFolder') i.name = 'gr-' + Math.random().toString(36).slice(2);
    });
    msg(m, '');
  }

  // ---------------------------------------------------------------- suggestions while typing (Redgifs tags and niches)
  let suggT = 0, suggSeq = 0;
  function hideSugg(m) { const b = $('#grSugg', m); if (b) { b.classList.add('hidden'); b.innerHTML = ''; } }
  function suggest(m, text) {
    clearTimeout(suggT);
    const q = text.trim();
    if (q.length < 2) { hideSugg(m); return; }
    suggT = setTimeout(async () => {
      const seq = ++suggSeq;
      let r;
      try { r = await post('/api/getreal/suggest', { q, site: o.site }); } catch { return; }
      if (seq !== suggSeq || !$('#grSugg', m)) return;
      const box = $('#grSugg', m);
      const n = c => c ? ` <span class="small">${Number(c).toLocaleString()}</span>` : '';
      const tags = (r.tags || []), niches = (r.niches || []);
      if (!tags.length && !niches.length) { box.innerHTML = '<div class="small gr-sugg-none">No suggestions</div>'; box.classList.remove('hidden'); return; }
      box.innerHTML =
        (tags.length ? `<div class="gr-sugg-head">Tags</div>` + tags.map(t => `<div class="gr-sugg-it" data-k="tag" data-v="${esc(t.name)}"><span>${esc(t.name)}</span>${n(t.count)}</div>`).join('') : '') +
        (niches.length ? `<div class="gr-sugg-head">Niches <span class="small">(collections people made around a theme)</span></div>` + niches.map(x => `<div class="gr-sugg-it" data-k="niche" data-v="${esc(x.id)}"><span>${esc(x.name)}</span>${n(x.count)}</div>`).join('') : '');
      box.classList.remove('hidden');
      $$('[data-k]', box).forEach(it => it.onmousedown = e => {
        e.preventDefault();
        if (o.site !== 'redgifs') { sx(o.site).q = it.dataset.v; sx(o.site).mode = 'search'; }
        else if (it.dataset.k === 'niche') { o.rgMode = 'niche'; o.niche = it.dataset.v; }
        else { o.rgMode = 'search'; o.search = it.dataset.v; }
        save(); draw(m);
        bb.toast(it.dataset.k === 'niche' ? 'Niche: ' + it.dataset.v : 'Tag: ' + it.dataset.v);
      });
    }, 280);
  }

  // ---------------------------------------------------------------- From Reddit / links
  async function find(m) {
    const text = (o.reddit || '').trim();
    if (!text) { msg(m, 'Paste some links or names first.'); return; }
    const b = $('#grFind', m); b.disabled = true;
    $('#grFindMsg', m).textContent = 'Looking on Redgifs… (a few seconds per name)';
    try {
      const r = await post('/api/getreal/check', { source: 'redgifs', text });
      if (r.error) throw new Error(r.error);
      found = (r.rows || []).map(x => Object.assign(x, { on: !!x.ok }));
      $('#grFindMsg', m).textContent = found.length ? '' : 'Nothing that points to Redgifs was found in that text.';
    } catch (e) { $('#grFindMsg', m).textContent = 'Could not check: ' + (e.message || e); }
    b.disabled = false;
    drawFound(m);
  }
  function drawFound(m) {
    const box = $('#grFound', m); if (!box) return;
    box.innerHTML = found.map((f, i) => `<label class="check gr-hit ${f.ok ? '' : 'off'}"><input type="checkbox" data-i="${i}" ${f.on ? 'checked' : ''} ${f.ok ? '' : 'disabled'}>
      <span>${esc(f.label)}${f.ok && f.count ? ` <span class="small">· ${Number(f.count).toLocaleString()} post${f.count === 1 ? '' : 's'}</span>` : ''}${f.note ? ` <span class="small">· ${esc(f.note)}</span>` : ''}</span></label>`).join('');
    $$('input[data-i]', box).forEach(c => c.onchange = () => { found[+c.dataset.i].on = c.checked; });
  }

  // ---------------------------------------------------------------- start / progress
  function sources() {
    if (o.site === 'redgifs') {
      if (o.rgMode === 'reddit') return found.filter(f => f.on && f.ok).map(f => ({ kind: f.kind, value: f.value || '', ids: f.ids || [], order: f.kind === 'creator' ? 'latest' : 'trending' }));
      let v = (o[o.rgMode] || '').trim();
      if (o.rgMode === 'creator') v = v.replace(/^.*redgifs\.com\/users\//i, '').replace(/[/?#].*$/, '');
      if (o.rgMode === 'niche') v = v.replace(/^.*redgifs\.com\/niches\//i, '').replace(/[/?#].*$/, '');
      return v ? [{ kind: o.rgMode, value: v, order: o.order }] : [];
    }
    const S = SITES[o.site], x = sx(o.site);
    if (x.mode === 'search') return x.q.trim() ? [{ kind: 'search', value: x.q.trim(), order: o.site === 'pornhub' ? x.what : x.order }] : [];
    if (x.mode === 'creator') { const v = (x.creator || '').trim().replace(/^.*(?:civitai\.com\/user|pmvhaven\.com\/profile|wallhaven\.cc\/user)\//i, '').replace(/[/?#].*$/, ''); return v ? [{ kind: 'creator', value: decodeURIComponent(v), order: x.order }] : []; }
    if (x.mode === 'tag') { const v = (x.tag || '').trim().replace(/^#/, ''); return v ? [{ kind: 'tag', value: v, order: x.order }] : []; }
    const links = ((x.links || '').match(S.links) || []).map(l => l.replace(/[.,)]+$/, ''));
    return links.length ? [{ kind: 'pages', ids: Array.from(new Set(links)) }] : [];
  }
  async function start(m) {
    const src = sources();
    if (o.site === 'redgifs' && o.rgMode === 'reddit' && !found.length) { await find(m); if (!found.some(f => f.on)) return; return start(m); }
    if (!src.length) { msg(m, o.site === 'redgifs' ? (o.rgMode === 'reddit' ? 'Tick at least one thing that was found.' : 'Type what to look for first.') : sx(o.site).mode === 'links' ? 'Paste some ' + SITES[o.site].name + ' links first.' : 'Type what to look for first.'); return; }
    msg(m, '');
    $('#grGo', m).disabled = true;
    try {
      const media = o.site === 'redgifs' ? 'both' : SITES[o.site].media;
      const r = await post('/api/getreal/start', { source: o.site, sources: src, videos: media === 'videos' || (media === 'both' && o.videos), images: media === 'images' || (media === 'both' && o.images),
        quality: o.quality, max: o.max, root: o.root, folder: (o.folder || '').trim(), civitaiLevel: o.cvLevel || 'adult', whLevel: o.whLevel || 'nsfw', whCats: o.whCats || 'all', skip: (o.skip || {})[o.site] || '',
        tz: (() => { try { return Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch { return ''; } })(),
        langs: (navigator.languages && navigator.languages.length ? navigator.languages : [navigator.language || 'en']).slice(0, 5).join(',') });
      if (!r.ok) { msg(m, r.error || 'Could not start.'); $('#grGo', m).disabled = false; return; }
      since = 0; poll(m, false);
    } catch (e) { msg(m, 'Could not reach BooruWare.'); $('#grGo', m).disabled = false; }
  }
  function stopPoll() { clearTimeout(pollT); pollT = 0; }
  async function poll(m, first) {
    stopPoll();
    if (!document.body.contains(m) || !$('#grRun', m)) return;
    let st;
    try { st = await get('/api/fetch/status?since=' + since); } catch { pollT = setTimeout(() => poll(m, false), 3000); return; }
    if (!document.body.contains(m)) return;
    since = st.next;
    const run = $('#grRun', m), log = $('#grLog', m);
    if (st.running || !first) {
      run.classList.remove('hidden');
      const lines = (st.log || []);
      if (lines.length) { log.textContent += lines.join('\n') + '\n'; const all = log.textContent.split('\n'); if (all.length > 300) log.textContent = all.slice(-300).join('\n'); log.scrollTop = log.scrollHeight; }
      $('#grStatus', m).textContent = st.running ? (st.stopping ? 'Stopping…' : (st.status || 'Working…')) : (st.summary ? 'Finished: ' + st.summary : 'Finished');
      $('#grCounts', m).textContent = `${st.downloaded} downloaded · ${st.skipped} already there · ${st.filtered} filtered · ${st.blocked} blocked by the safety filter · ${st.failed} failed`;
    }
    $('#grGo', m).disabled = !!st.running;
    $('#grStop', m).classList.toggle('hidden', !st.running);
    $('#grStop', m).disabled = !!st.stopping;
    if (st.running) pollT = setTimeout(() => poll(m, false), 1200);
    else if (!first) {
      // finished: the library has been rescanned by BooruWare; show the new posts
      $('#grGo', m).textContent = 'Download';
      if (st.downloaded > 0 && !$('#grShow', m)) {
        const b = document.createElement('button'); b.className = 'btn'; b.id = 'grShow'; b.textContent = 'Show in library';
        b.onclick = () => { bb.closeModal(); try { if (typeof rescan === 'function') rescan(); else location.reload(); } catch { location.reload(); } };
        $('#grClose', m).after(b);
      }
    }
  }
  function msg(m, t) { const e = $('#grMsg', m); if (e) e.textContent = t; }

  // ---------------------------------------------------------------- top bar + help
  if (bb.local) bb.addTopButton({ title: 'Get Real: download from Redgifs, Civitai, Pornhub, Hypnotube, EliteBabes, PMVHaven and Wallhaven', icon: ICON, onClick: open });
  bb.addHelp({
    title: 'Get Real',
    html: `<p><b>What it does:</b> downloads free, public posts from <b>Redgifs</b>, <b>Civitai</b>, <b>Pornhub</b> (pictures from albums, and GIFs), <b>Hypnotube</b>, <b>EliteBabes</b>, <b>PMVHaven</b> and <b>Wallhaven</b> into a folder in your download folders, with their tags, so they show up in the library like everything else (also encrypted, if encryption is on). The creator becomes an artist tag. Only on the PC; phones can browse what was downloaded.</p>
      <p><b>Niches:</b> Redgifs posts keep the niches they're in as <b>Niche</b> tags (their own colour), so you can search them in the library like any tag, or with <b>niche:name</b> (for example <i>niche:hentai</i>). Posts downloaded before this get their niches the next time Get Real comes across them.</p>
      <p><b>Reddit:</b> BooruWare doesn't read Reddit (Reddit has closed that off). Instead, <i>From Reddit / links</i> finds the same things on Redgifs, where most Reddit videos are hosted: paste Redgifs video links, <b>u/</b>names (many creators use the same name on Redgifs) and <b>r/</b>subreddits (matched to a Redgifs niche, or searched for).</p>
      <p><b>Civitai:</b> search by tag (suggestions appear as you type), a creator, or links to pictures, posts or models. Its pictures are AI-made: their prompt becomes their tags. Pictures Civitai marks as showing a minor or a real person are never downloaded, and prompts are checked by the safety filter too.</p>
      <p><b>Wallhaven:</b> search with tags or words (<i>+tag</i> must have it, <i>-tag</i> must not), an uploader, or links to wallpapers, collections, tags or searches. NSFW pictures need your free Wallhaven API key (Settings › Account on Wallhaven), saved encrypted on this PC like the Civitai key. Choose how adult (Only NSFW, Sketchy + NSFW, Everything) and what kind (anime, people, general).</p>
      <p><b>Pornhub:</b> search for pictures (every picture in each album found) or GIFs, or paste albums, GIFs and profiles. If nothing comes back, Pornhub may be asking for age verification where you live; Get Real can't do that.</p>
      <p><b>Skip tags:</b> each site has its own list of tags you never want (commas between them, * for any letters, e.g. <i>*_futa</i>). Posts with one of them, or with it in their title, are skipped before downloading and counted as "filtered". Most of these sites have no blacklist of their own for visitors, so Get Real does it.</p>
      <p><b>Something didn't work:</b> Get Real keeps the page a site sent in data\\addons\\get-real\\debug and notes the problem in data\\log.txt, so it can be fixed.</p>
      <p><b>Hypnotube says it's blocking BooruWare:</b> the site has protection against automated visits. Wait a while and try again with fewer links. If a video has no file, it may need a login, which Get Real doesn't do.</p>
      <p><b>Something was skipped as "blocked":</b> the same safety filter as the booru downloader, plus tags for real-life content made or shared without consent (leaks, hidden cameras and the like). This can't be switched off.</p>
      <p><b>Only one download at a time:</b> Get Real and the Download page share BooruWare's downloader, so one waits for the other. Stop works for both.</p>`
  });
});
