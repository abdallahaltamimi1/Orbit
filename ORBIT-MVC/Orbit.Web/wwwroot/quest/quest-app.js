/* Student results are server snapshots. Only the design preview scores in this tab. */
(() => {
  'use strict';
  const Q = window.Quest, el = Q.el, t = Q.t, tx = Q.tx;
  const $ = (selector, root = document) => root.querySelector(selector);
  const stage = $('#q-stage'), nav = $('#q-nav'), rail = $('#q-rail'), layer = $('#q-layer');
  const rtl = document.documentElement.dir === 'rtl';
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const wait = (ms) => new Promise((done) => setTimeout(done, calm ? 0 : ms));
  const say = (text) => { $('#q-live').textContent = text; };

  // Set only on the student page.
  const config = JSON.parse($('#q-config')?.textContent || 'null');
  const standalone = document.body.classList.contains('q-student');

  if (standalone) {
    // In compact navigation, keep the notice in the document flow.
    const notice = $('.q-notice');
    const compact = matchMedia('(max-width: 850px), (max-height: 620px)');
    const placeNotice = () => compact.matches ? stage.after(notice) : $('.q-sidebar').append(notice);
    compact.addEventListener('change', placeNotice);
    placeNotice();

    // Only the active dialog should receive focus while a mission is open.
    const background = document.querySelectorAll('.q-skip, .q-sidebar, .q-notice, .q-stage, .q-rail');
    new MutationObserver(() => {
      for (const item of background) item.inert = Boolean(layer.firstElementChild);
    }).observe(layer, { childList: true });
  }

  /* ---------- Server progress and device preferences ---------- */
  const KEY = config ? config.storageKey : 'orbitQuestPreview';
  const missionId = (region, i) => `${region}-m${i}`;
  const blank = () => ({ done: {}, xp: 0, weekXp: 0, streak: 0, streakToday: false, mistakes: [], badges: [],
    paint: 'teal', off: [], last: 'math', daily: false, weekly: false, planets: [], independent: false, sound: true });
  const seed = () => {
    if (config) return blank();
    const done = {};
    const finish = (region, count) => { for (let i = 0; i < count; i++) done[missionId(region, i)] = i % 3 === 1 ? 2 : 3; };
    finish('numbers', 4); finish('addsub', 4); finish('muldiv', 2); finish('alphabet', 4); finish('vocabulary', 1);
    return { done, xp: 1420, weekXp: 430, streak: 6, streakToday: false, mistakes: ['muldiv-2', 'vocabulary-1', 'numbers-0'], badges: ['liftoff', 'flawless'],
      paint: 'teal', off: [], last: 'math', daily: false, weekly: false, planets: [], independent: false, sound: true };
  };
  let state = seed();
  function sync(data) {
    const { xp, level, streak, daily, weekXp, stars, badges, pending } = data;
    Object.assign(state, { xp, streak, daily, weekXp, done: stars, badges, mistakes: Array(pending) });
    Object.assign(config.record, { xp, level, streak });
    data.earned.forEach((item, i) => { if (config.record.badges[i]) Object.assign(config.record.badges[i], item); });
    data.challenges.forEach((shown, i) => { if (config.record.challenges[i]) config.record.challenges[i].shown = shown; });
  }
  try {
    const prefs = JSON.parse(sessionStorage.getItem(KEY) || '{}');
    if (!config) Object.assign(state, prefs);
    else {
      if (Q.paints.some(([key]) => key === prefs.paint)) state.paint = prefs.paint;
      if (Array.isArray(prefs.off)) state.off = prefs.off;
      state.last = prefs.last === 'lang' ? 'lang' : 'math';
      state.sound = prefs.sound !== false;
    }
  } catch { /* storage may be blocked */ }
  if (config) sync(config.snapshot);
  function save() {
    const { paint, off, last, sound } = state;
    try { sessionStorage.setItem(KEY, JSON.stringify(config ? { paint, off, last, sound } : state)); } catch { /* optional */ }
  }

  const PER_LEVEL = config ? 75 : 300; // Ship level, separate from the overall student level.
  const level = (xp = state.xp) => Math.floor(xp / PER_LEVEL) + 1;
  if (!Q.paints.some(([key, , need]) => key === state.paint && level() >= need)) state.paint = 'teal';
  const earned = () => Q.upgrades.filter((u) => level() >= u[2]).length;
  // Which earned parts are fitted, as the bit mask the ship pictures are named after.
  const fitted = () => Q.upgrades.reduce((mask, [key, , need], i) => level() >= need && !state.off.includes(key) ? mask | (1 << i) : mask, 0);
  const ship = (className = '', paint = state.paint, parts = fitted()) => Q.art(`ship-${paint}-${parts}`, className);
  const missionsOf = (planet) => Q.planets[planet].regions.flatMap(([region, name], r) =>
    Array.from({ length: Q.MISSIONS_PER_REGION }, (_, i) => ({ id: missionId(region, i), planet, region, regionName: name, r, i, gate: i === Q.MISSIONS_PER_REGION - 1 })));
  const currentOf = (planet) => missionsOf(planet).find((m) => !state.done[m.id]);
  const statusOf = (m) => state.done[m.id] ? 'done' : currentOf(m.planet)?.id === m.id ? 'open' : 'locked';
  const progress = (planet) => { const all = missionsOf(planet); return Math.round(100 * all.filter((m) => state.done[m.id]).length / all.length); };

  /* ---------- Sound: two tiny synthesised chimes, no audio files ---------- */
  let audio;
  function chime(notes) {
    if (!state.sound || !window.AudioContext) return;
    try { audio ||= new AudioContext(); } catch { return; }
    notes.forEach((hz, i) => {
      const osc = audio.createOscillator(), gain = audio.createGain(), at = audio.currentTime + i * 0.09;
      osc.type = 'triangle';
      osc.frequency.value = hz;
      gain.gain.setValueAtTime(0.09, at);
      gain.gain.exponentialRampToValueAtTime(0.001, at + 0.25);
      osc.connect(gain).connect(audio.destination);
      osc.start(at);
      osc.stop(at + 0.26);
    });
  }

  /* ---------- Companion bubble ---------- */
  const companion = (mood, text) => `<div class="q-companion">${Q.orbi(mood)}<p class="q-bubble">${text}</p></div>`;
  function mood(root, value, text) {
    const orbi = $('.orbi', root), bubble = $('.q-bubble', root);
    if (orbi) Q.setOrbi(orbi, value);
    if (bubble && text) { bubble.textContent = text; bubble.classList.remove('pop'); void bubble.offsetWidth; bubble.classList.add('pop'); }
  }

  /* ---------- Side menu and side panel ---------- */
  const menu = [['home', 'planet-math'], ['league', 'trophy'], ['quests', 'chest'], ['hangar', 'hangar'], ['badges', 'medal-pathfinder'], ['practice', 'target']];
  let view = 'home';

  function drawNav() {
    const active = Q.planets[view] ? 'home' : view;
    nav.innerHTML = `
      <button type="button" class="q-brand" data-view="home"><img src="/brand/orbit-symbol.svg" alt="" /><span><b dir="ltr">ORBIT Quest</b><small>${t('brandSub')}</small></span></button>
      <div class="q-menu">${menu.map(([key, art]) => `<button type="button" data-view="${key}" ${key === active ? 'aria-current="page"' : ''}>${Q.art(art)}<span>${t(key)}</span>
        ${key === 'practice' && state.mistakes.length ? `<em>${state.mistakes.length}</em>` : ''}</button>`).join('')}</div>
      <div class="q-tools">
        ${config ? '' : `<a href="/culture?culture=${Q.lang === 'ar' ? 'en' : 'ar'}&returnUrl=/preview/quest" lang="${Q.lang === 'ar' ? 'en' : 'ar'}">${t('otherLang')}</a>
        <button type="button" data-tool="theme" aria-label="${t('theme')}" title="${t('theme')}">◐</button>`}
        <button type="button" data-tool="sound" aria-pressed="${state.sound}" aria-label="${t('sound')}" title="${t('sound')}">${Q.speaker}</button>
        ${config ? '' : `<button type="button" data-tool="reset" aria-label="${t('reset')}" title="${t('reset')}">↺</button>`}
        ${config ? '' : `<span class="q-sample">${t('sample')}</span>`}
      </div>`;
  }

  function nextUpgrade() {
    const next = Q.upgrades.find((u) => level() < u[2]);
    if (!next) return `<p class="q-soft">${t('allUpgrades')}</p>`;
    const goal = (next[2] - 1) * PER_LEVEL;
    return `<p><b>${tx(next[1])}</b> · ${config ? '<bdi>' + goal + ' XP</bdi>' : t('atLevel') + ' ' + next[2]}</p><progress max="${goal}" value="${state.xp}" aria-label="${t('nextUpgrade')}"></progress>`;
  }
  const quest = (art, title, text, value, max) => `<div class="q-quest">${Q.art(art)}<div><b>${title}</b><small>${text} · <bdi>${Math.min(value, max)}/${max}</bdi></small>
    <progress max="${max}" value="${value}" aria-label="${title}"></progress></div></div>`;
  const dailyQuest = () => quest('bolt', t('daily'), t('dailyText'), state.daily ? 1 : 0, 1);
  const weeklyQuest = () => quest('chest', t('weekly'), config ? t('weeklyText') : tx(['اجمع 600 نقطة', 'Earn 600 XP']), state.weekXp, config ? 200 : 600);

  /* ---------- The student's real record (Data/StudentProgress.cs), separate from the practice game ---------- */
  const escape = (value) => String(value).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const recordBox = () => !config ? '' : `<section class="q-box q-record"><header><h2>${t('record')}</h2><a href="${config.record.url}">${t('seeAll')}</a></header>
    <dl><div><dt>${t('xp')}</dt><dd>${config.record.xp}</dd></div><div><dt>${t('level')}</dt><dd>${config.record.level}</dd></div>
    <div><dt>${t('streak')}</dt><dd>${config.record.streak}</dd></div></dl><p class="q-soft">${t('recordText')}</p></section>`;

  function leagueBox() {
    if (config) return `<div class="q-quest">${Q.art('trophy')}<div><b>${t('leagueClosed')}</b></div></div>`;
    const rows = [...Q.league.platform.map((r) => r[1]), state.weekXp].sort((a, b) => b - a);
    return `<div class="q-quest">${Q.art('trophy')}<div><b>${t('rank')}: <bdi>${rows.indexOf(state.weekXp) + 1}</bdi></b><small><bdi>${state.weekXp}</bdi> ${t('xp')} · ${t('endsIn')}</small></div></div>`;
  }

  function drawRail() {
    rail.innerHTML = `
      ${config ? `<p class="q-practice-label">${t('practiceOnly')}</p>` : ''}
      <div class="q-stats">
        <span title="${t('streak')}">${Q.art('flame', '', t('streak'))}<b>${state.streak}</b></span>
        <span title="${t('xp')}">${Q.art('bolt', '', t('xp'))}<b>${state.xp}</b></span>
        <span title="${t('level')}">${Q.art('star', '', t('level'))}<b>${config ? config.record.level : level()}</b></span>
      </div>
      <section class="q-box"><header><h2>${t('quests')}</h2><button type="button" data-view="quests">${t('seeAll')}</button></header>${dailyQuest()}${weeklyQuest()}</section>
      <section class="q-box q-shipbox"><header><h2>${t('nextUpgrade')}</h2><button type="button" data-view="hangar">${t('hangar')}</button></header>
        <div>${ship()}<div>${nextUpgrade()}</div></div></section>
      ${recordBox()}
      <section class="q-box"><header><h2>${t('league')}</h2><button type="button" data-view="league">${t('seeAll')}</button></header>
        ${leagueBox()}</section>`;
  }
  const drawHud = () => { drawNav(); drawRail(); };

  function go(name, fresh) {
    closeLayer();
    view = name;
    document.body.dataset.view = name;
    drawHud();
    if (standalone) window.scrollTo(0, 0);
    else stage.scrollTop = 0;
    if (Q.planets[name]) showMap(name, fresh);
    else views[name]();
  }

  document.addEventListener('click', (e) => {
    const b = e.target.closest('#q-nav button, #q-rail button');
    if (!b) return;
    if (b.dataset.view) return go(b.dataset.view);
    if (b.dataset.tool === 'theme') {
      const next = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
      document.documentElement.dataset.theme = document.body.dataset.theme = next;
      try { localStorage.setItem('orbitTheme', next); } catch { /* ignore */ }
    } else if (b.dataset.tool === 'sound') { state.sound = !state.sound; save(); drawNav(); }
    else if (b.dataset.tool === 'reset') { state = seed(); save(); go('home'); }
  });

  /* ---------- Home: choose a planet ---------- */
  function showHome() {
    const next = currentOf(state.last) || currentOf(state.last === 'math' ? 'lang' : 'math');
    stage.innerHTML = `<section class="q-home">
      ${companion('welcome', t('hello'))}
      <h1>${t('choose')}</h1>
      <div class="q-planets">${['math', 'lang'].map((key) => {
        const planet = Q.planets[key], pct = progress(key);
        return `<button type="button" class="q-planet q-${key}" data-planet="${key}">${Q.globe(key)}
          <strong>${tx(planet.name)}</strong><span>${tx(planet.subject)}</span>
          <span class="q-meter"><progress max="100" value="${pct}" aria-label="${t('done')}"></progress><bdi>${pct}%</bdi></span></button>`;
      }).join('')}</div>
      ${next ? `<button type="button" class="q-primary q-continue" data-continue>${ship()}<span><b>${t('continue')}</b><small>${tx(next.regionName)} · ${next.gate ? t('gate') : t('mission') + ' ' + (next.i + 1)}</small></span></button>` : ''}
    </section>`;
    stage.querySelectorAll('[data-planet]').forEach((b) => b.addEventListener('click', () => travel(b.dataset.planet, b)));
    $('[data-continue]', stage)?.addEventListener('click', async () => {
      if (await travel(next.planet, $(`[data-planet="${next.planet}"]`, stage))) missionDialog(next);
    });
  }

  // A short hop: the ship flies to the chosen planet, then the path opens.
  let busy = false;
  async function travel(planet, target) {
    if (busy || !target) return false;
    busy = true;
    chime([330, 440, 660]);
    if (!calm) {
      target.classList.add('is-picked');
      $('.q-globe', target).classList.add('is-picked');
      const goal = $('.q-globe', target).getBoundingClientRect(), flyer = el('div', 'q-flyer', ship());
      document.body.append(flyer);
      const x = goal.left + goal.width / 2 - 60, y = goal.top + goal.height / 2 - 60;
      const flight = flyer.animate([
        { transform: `translate(${innerWidth / 2 - 60}px, ${innerHeight - 90}px) scale(1.3)` },
        { transform: `translate(${x}px, ${y}px) scale(.35)`, opacity: 0.4 }
      ], { duration: 800, easing: 'cubic-bezier(.45,.05,.35,1)', fill: 'forwards' });
      // A hidden tab never finishes animations, so a timer is the backstop.
      await Promise.race([flight.finished, new Promise((done) => setTimeout(done, 1000))]);
      Q.burst($('.q-globe', target), 22, 150);
      await wait(220);
      flyer.remove();
    }
    if (!target.isConnected) { busy = false; return false; }
    state.last = planet;
    save();
    go(planet);
    busy = false;
    return true;
  }

  /* ---------- Planet path: one winding column, unit by unit ---------- */
  const SWAY = [0, 58, 84, 30];

  function showMap(planetKey, fresh) {
    const planet = Q.planets[planetKey], missions = missionsOf(planetKey), current = currentOf(planetKey);
    stage.innerHTML = `<section class="q-path q-${planetKey}">
      <header class="q-path-head"><button type="button" class="q-ghost" data-back>${rtl ? '→' : '←'} ${t('back')}</button>
        ${Q.globe(planetKey)}<h1>${tx(planet.name)}<small>${tx(planet.subject)}</small></h1>
        <span class="q-meter"><progress max="100" value="${progress(planetKey)}" aria-label="${t('done')}"></progress><bdi>${progress(planetKey)}%</bdi></span></header>
      ${planet.regions.map(([region, name], r) => {
        const own = missions.filter((m) => m.region === region), open = own.some((m) => statusOf(m) !== 'locked');
        const count = own.filter((m) => state.done[m.id]).length, side = r % 2 ? -1 : 1;
        return `<div class="q-unit ${open ? '' : 'is-locked'} ${side > 0 ? 'bends-end' : 'bends-start'} ${fresh === region ? 'is-new' : ''}" data-region="${region}">
          <div class="q-banner"><span><small>${t('unit')} <bdi>${r + 1}</bdi></small><b>${tx(name)}</b></span>
            ${open ? `<span class="q-pips" role="img" aria-label="${count} / ${own.length}">${own.map((m, i) => `<i class="${i < count ? 'on' : ''}"></i>`).join('')}</span>` : Q.lock}</div>
          <div class="q-land">${Q.art('land-' + region, 'q-landmark')}
          <ol><svg class="q-trail" aria-hidden="true"></svg>${own.map((m, i) => {
            const status = statusOf(m), stars = state.done[m.id] || 0;
            const label = `${tx(name)} · ${m.gate ? t('gate') : t('mission') + ' ' + (i + 1)} · ${t(status === 'done' ? 'completed' : status === 'open' ? 'available' : 'locked')}`;
            const face = m.gate ? Q.art(status === 'locked' ? 'medal-locked' : 'chest') : status === 'locked' ? Q.lock : status === 'done' ? Q.tick : Q.art('star');
            return `<li style="--sway:${SWAY[i] * side * (rtl ? -1 : 1)}px">
              ${status === 'open' ? `<span class="q-start" aria-hidden="true">${t('start')}</span>` : ''}
              <button type="button" class="q-node is-${status} ${m.gate ? 'is-gate' : ''}" data-mission="${m.id}" aria-label="${label}" title="${label}">${face}</button>
              ${status === 'done' ? `<span class="q-node-stars" aria-hidden="true">${[1, 2, 3].map((n) => Q.art('star', n <= stars ? '' : 'off')).join('')}</span>` : ''}
              ${status === 'open' ? `<div class="q-guide">${Q.orbi('ready')}</div>` : ''}
            </li>`;
          }).join('')}</ol></div></div>`;
      }).join('')}
    </section>`;
    drawTrails();
    const focus = fresh ? $(`[data-region="${fresh}"]`, stage) : current && $(`[data-mission="${current.id}"]`, stage);
    if (standalone && focus) {
      // Include the region's banner whenever the whole region fits below the sticky header.
      const unit = focus.closest('.q-unit');
      const header = $('.q-path-head', stage);
      const available = innerHeight - header.offsetHeight - parseFloat(getComputedStyle(header).top);
      const top = fresh || unit.offsetHeight <= available
        ? unit.getBoundingClientRect().top + scrollY
        : focus.getBoundingClientRect().top + scrollY - Math.max(0, available / 2 - 38);
      window.scrollTo(0, top - (innerHeight - available));
    } else if (focus) {
      stage.scrollTop += focus.getBoundingClientRect().top - stage.getBoundingClientRect().top - stage.clientHeight / 2 + 60;
    }
    $('[data-back]', stage).addEventListener('click', () => go('home'));
    stage.querySelectorAll('[data-mission]').forEach((node) => node.addEventListener('click', async () => {
      const m = missions.find((x) => x.id === node.dataset.mission);
      if (statusOf(m) !== 'locked') {
        chime([520, 780]);
        node.classList.remove('picked'); void node.offsetWidth; node.classList.add('picked');
        Q.burst(node, 12, 70);
        await wait(230);
        return node.isConnected && missionDialog(m);
      }
      node.classList.remove('shake'); void node.offsetWidth; node.classList.add('shake');
      say(t('lockedMsg'));
      const note = $('.q-toastline') || document.body.appendChild(el('p', 'q-toastline'));
      note.textContent = t('lockedMsg');
      clearTimeout(note.timer);
      note.timer = setTimeout(() => note.remove(), 2200);
    }));
  }

  // A winding trail through the mission buttons; the part already travelled is coloured in.
  function drawTrails() {
    stage.querySelectorAll('.q-unit ol').forEach((list) => {
      const box = list.getBoundingClientRect(), nodes = [...list.querySelectorAll('.q-node')];
      const points = nodes.map((n) => { const b = n.getBoundingClientRect(); return [b.left + b.width / 2 - box.left, b.top + b.height / 2 - box.top]; });
      const leg = (i) => { const [ax, ay] = points[i], [bx, by] = points[i + 1], mid = (ay + by) / 2; return `M${ax} ${ay}C${ax} ${mid} ${bx} ${mid} ${bx} ${by}`; };
      $('.q-trail', list).innerHTML = points.slice(1).map((p, i) => `<path d="${leg(i)}" class="${nodes[i + 1].classList.contains('is-locked') ? '' : 'on'}"/>`).join('');
    });
  }
  // The stage also changes size when the workspace menu opens or the side panel drops away.
  new ResizeObserver(() => Q.planets[view] && drawTrails()).observe(stage);

  /* ---------- Dialogs ---------- */
  let opener = null;
  function closeLayer() {
    layer.innerHTML = '';
    const trigger = opener;
    if (trigger) queueMicrotask(() => trigger.isConnected && trigger.focus({ preventScroll: true }));
    opener = null;
  }
  function openSheet(className, title, html) {
    opener ||= document.activeElement;
    layer.innerHTML = `<div class="q-shade"><section class="q-sheet ${className}" role="dialog" aria-modal="true" aria-label="${title}">
      <button type="button" class="q-x" aria-label="${t('close')}">✕</button>${html}</section></div>`;
    const sheet = $('.q-sheet', layer);
    $('.q-x', sheet).addEventListener('click', closeLayer);
    $('.q-shade', layer).addEventListener('click', (e) => { if (e.target.classList.contains('q-shade')) closeLayer(); });
    ($('[data-first]', sheet) || $('.q-x', sheet)).focus();
    return sheet;
  }
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Tab' && layer.firstElementChild) {
      const items = [...layer.querySelectorAll('button:enabled, input:enabled, [tabindex="0"]')]
        .filter(n => n.getClientRects().length && !n.closest('[inert]'));
      if (items.length && (e.shiftKey ? items[0] : items.at(-1)) === document.activeElement) {
        e.preventDefault();
        (e.shiftKey ? items.at(-1) : items[0]).focus();
      }
    }
    if (e.key === 'Escape' && $('.q-sheet', layer)) closeLayer();
  });

  async function post(endpoint, payload) {
    const response = await fetch(config.roundUrl + '/' + endpoint, {
      method: 'POST', credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', RequestVerificationToken: config.antiforgery },
      body: JSON.stringify(payload)
    });
    if (!response.ok || response.redirected) throw new Error([401,403,409].includes(response.status) || response.redirected ? 'expired' : 'roundUnavailable');
    return response.json();
  }

  async function launch(mission, mode, start, timed = false) {
    const parent = start.parentElement;
    const text = start.textContent;
    start.disabled = true;
    start.textContent = t('loadingRound');
    parent.querySelector('.q-network')?.remove();
    try {
      const flight = await post('start', { region: mission?.region || 'review', mission: mission?.i || 0, mode, timed });
      if (start.isConnected) play({ mission, mode, queue: flight.questions, flight });
    } catch (error) {
      start.disabled = false;
      start.textContent = text;
      const note = el('p', 'q-network', t(error.message === 'expired' ? 'expired' : 'roundUnavailable'));
      note.setAttribute('role', 'alert');
      parent.append(note);
    }
  }

  function missionDialog(m) {
    let mode = 'learn';
    const rank = m.r === 0 ? tx(['مبتدئ', 'Beginner']) : m.r === 1 ? tx(['متوسط', 'Intermediate']) : tx(['متقدّم', 'Advanced']);
    const title = `${tx(m.regionName)} · ${m.gate ? t('gate') : t('mission') + ' ' + (m.i + 1)}`;
    const sheet = openSheet('q-brief', title, `
      <div class="q-brief-art" data-region="${m.region}">${Q.art('land-' + m.region)}${Q.orbi('ready')}</div>
      ${config ? `<p class="q-soft">${rank}</p>` : ''}
      <h2>${title}</h2>
      ${config ? `<p class="q-soft">${t(state.done[m.id] ? 'passed' : 'target')}</p>` : ''}
      <div class="q-modes">${['learn', 'challenge'].map((key) => `<button type="button" data-mode="${key}" aria-pressed="${key === mode}">
        ${Q.art(key === 'learn' ? 'star' : 'bolt')}<b>${t(key)}</b><small>${t(key + 'Text')}</small></button>`).join('')}</div>
      ${config && m.planet === 'math' ? `<label class="q-sprint" hidden><input type="checkbox"> ${t('timed')}</label>` : ''}
      <button type="button" class="q-primary" data-first>${t('start')}</button>`);
    sheet.querySelectorAll('[data-mode]').forEach((b) => b.addEventListener('click', () => {
      if ($('[data-first]', sheet).disabled) return;
      mode = b.dataset.mode;
      const sprint = $('.q-sprint', sheet);
      if (sprint) sprint.hidden = mode !== 'challenge';
      sheet.querySelectorAll('[data-mode]').forEach((o) => o.setAttribute('aria-pressed', String(o === b)));
      mood(sheet, mode === 'challenge' ? 'ready' : 'welcome');
    }));
    $('.q-primary', sheet).addEventListener('click', async (event) => {
      if (config) return launch(m, mode, event.currentTarget, !!$('input:checked', sheet));
      const pool = Q.bank[m.region], count = m.gate ? 5 : 4;
      play({ mission: m, mode, queue: Array.from({ length: count }, (_, k) => pool[(m.i + k) % pool.length]) });
    });
  }

  /* ---------- Gameplay ---------- */
  function play({ mission, mode, queue, flight = null }) {
    opener = null;
    const run = { mission, mode, queue, flight, step: 0, at: 0, hearts: 3, xp: 0, firstTry: 0, mistakes: 0, combo: 0, best: 0, stumbled: false };
    layer.innerHTML = `<section class="q-play q-play-${mission ? mission.planet : 'review'}" role="dialog" aria-modal="true" aria-label="${mission ? tx(mission.regionName) : t('practice')}">
      <header><button type="button" class="q-x" aria-label="${t('quit')}">✕</button>
        <div class="q-track" role="progressbar" aria-label="${t('done')}" aria-valuemin="0" aria-valuemax="${queue.length}"><span></span></div>
        ${flight ? '<bdi class="q-flight-count" aria-hidden="true"></bdi>' : ''}
        <span class="q-combo" hidden></span><span class="q-hearts"></span><span class="q-mode">${flight?.timed ? '<bdi class="q-clock">1:30</bdi>' : mode === 'practice' ? t('practice') : t(mode)}</span></header>
      <div class="q-field"><div class="q-lesson">${companion('think', t('think'))}<div class="q-card"></div></div></div>
      <footer><p class="q-verdict" aria-live="polite"></p><button type="button" class="q-primary" data-action disabled>${t('check')}</button></footer>
    </section>`;
    const root = $('.q-play', layer), card = $('.q-card', root), action = $('[data-action]', root), verdict = $('.q-verdict', root), footer = $('footer', root);
    let game, onAction, timer;
    const release = () => {
      clearTimeout(run.idle);
      clearInterval(timer);
      game?.dispose?.();
      window.removeEventListener('pagehide', release);
    };
    window.addEventListener('pagehide', release);
    const leave = () => { release(); save(); go(mission ? mission.planet : 'practice'); };
    $('.q-x', root).onclick = leave;
    action.onclick = () => { if (!action.disabled) onAction(); };
    root.addEventListener('keydown', e => {
      if (e.key === 'Escape') leave();
      if (e.key === 'Enter' && !e.isComposing && e.target.matches('input')) {
        e.preventDefault();
        if (!e.repeat) action.click();
      }
    });
    if (flight?.timed) {
      const started = performance.now();
      timer = setInterval(() => {
        const left = Math.max(0, 90 - Math.floor((performance.now() - started) / 1000));
        $('.q-clock', root).textContent = Math.floor(left / 60) + ':' + String(left % 60).padStart(2, '0');
        if (!left) clearInterval(timer);
      }, 500);
    }
    function recover(error, retry) {
      const expired = error.message === 'expired';
      verdict.textContent = t(expired ? 'expired' : 'roundUnavailable');
      action.disabled = false;
      action.textContent = t(expired ? 'backMap' : 'retry');
      onAction = expired ? leave : retry;
      action.focus();
    }
    async function complete() {
      action.disabled = true;
      verdict.textContent = flight ? t('sync') : '';
      let result;
      try { result = flight ? await post('finish', { token: flight.token }) : null; }
      catch (error) { if (root.isConnected) recover(error, complete); return; }
      if (!root.isConnected) return;
      release();
      finish(run, result);
    }

    const hearts = () => {
      $('.q-hearts', root).innerHTML = mode === 'challenge' ? [0, 1, 2].map((i) => Q.art('heart', i < run.hearts ? '' : 'off')).join('') : '';
      $('.q-hearts', root).setAttribute('aria-label', mode === 'challenge' ? `${run.hearts} / 3` : '');
    };
    const track = () => {
      $('.q-track', root).style.setProperty('--at', (100 * run.at / run.queue.length) + '%');
      $('.q-track span', root).style.setProperty('--progress', run.at / run.queue.length);
      $('.q-track', root).setAttribute('aria-valuenow', run.at);
      if (flight) $('.q-flight-count', root).textContent = Math.min(run.at + 1, queue.length) + ' / ' + queue.length;
    };

    function show(retry, rehearsed = false) {
      const q = run.queue[run.at];
      card.inert = false;
      card.innerHTML = '';
      card.classList.remove('leaving', 'judged');
      footer.className = '';
      verdict.textContent = '';
      action.textContent = t('check');
      action.disabled = true;
      const rehearsal = q.repeat && !rehearsed && !retry;
      mood(root, rehearsal ? 'ready' : 'think', rehearsal ? tx(['دورك الآن!', 'Your turn!']) : t('think'));
      if (rehearsal) {
        const prompt = el('h2', 'g-prompt', tx(['استمع ثم كرّر', 'Listen and repeat']));
        const model = el('p', 'g-model');
        model.lang = 'en';
        model.dir = 'ltr';
        model.textContent = q.repeat;
        card.append(prompt, model);
        game = { dispose: Q.voice(q, card) };
        action.disabled = false;
        action.textContent = tx(['إلى التمرين', 'Continue to exercise']);
        onAction = async () => {
          action.disabled = true;
          game.dispose();
          card.inert = true;
          card.classList.add('leaving');
          await wait(185);
          if (root.isConnected) show(false, true);
        };
      } else {
        game = Q.renderQuestion(flight ? { ...q, repeat: null, server: true } : q, card, ok => { action.disabled = !ok; });
        onAction = () => judge(q, retry);
      }
      if (standalone) {
        const companion = $('.q-companion', root);
        $('.g-prompt', companion)?.remove();
        companion.append($('.g-prompt', card));
        const heading = $('.g-prompt', companion);
        heading.tabIndex = -1;
        heading.focus({ preventScroll: true });
        $('.q-field', root).scrollTop = 0;
      }
      hearts();
      track();
      clearTimeout(run.idle);
      run.idle = setTimeout(() => root.isConnected && !footer.className && mood(root, 'ready', t('idleHint')), 14000);
    }

    async function judge(q, retry) {
      clearTimeout(run.idle);
      action.disabled = true;
      game.dispose?.();
      card.inert = true;
      let right, decision;
      if (flight) {
        const answer = game.answer();
        verdict.textContent = t('checkingAnswer');
        try {
          decision = await post('answer', { token: flight.token, step: run.step, answer });
          if (!root.isConnected) return;
          right = decision.correct;
          run.step = decision.step;
          q.why = decision.why;
          state.mistakes = Array(decision.pending);
        } catch (error) {
          if (root.isConnected) recover(error, () => judge(q, retry));
          return;
        }
      } else right = game.check();
      run.combo = right ? run.combo + 1 : 0;
      card.querySelectorAll('button, input').forEach((b) => { b.disabled = true; });
      card.classList.add('judged');
      const target = game.picked?.();
      target?.classList.add(right ? 'is-right' : 'is-wrong');
      footer.className = right ? 'is-right' : 'is-wrong';
      if (right) {
        chime([660, 880, 1320]);
        if (!retry) run.firstTry++;
        const gained = flight ? 0 : mode === 'practice' ? 5 : (retry ? 5 : 10) * (mode === 'challenge' ? 2 : 1);
        run.xp += gained;
        if (!flight && mode === 'practice') {
          state.mistakes = state.mistakes.filter((id) => id !== q.id);
          if (!state.badges.includes('comeback')) state.badges.push('comeback');
        }
        const praise = Q.pick('right');
        const reaction = run.combo === 3 ? t('combo') : run.stumbled ? t('comeback') : praise;
        mood(root, 'celebrate', standalone ? null : reaction);
        run.stumbled = false;
        Q.burst(target || action, run.combo >= 3 ? 30 : 16, run.combo >= 3 ? 130 : 90);
        if (flight) verdict.replaceChildren(el('b', '', reaction));
        else verdict.innerHTML = `<b>${standalone ? reaction : praise}</b> <bdi>+${gained}</bdi> ${t('xp')}${mode !== 'challenge' ? `<small>${tx(q.why)}</small>` : ''}`;
        if (!flight) floatXp(action, gained);
      } else {
        chime([260, 200]);
        run.stumbled = true;
        run.mistakes++;
        if (!flight && !state.mistakes.includes(q.id)) state.mistakes.push(q.id);
        const comfort = Q.pick('wrong');
        mood(root, 'encourage', standalone ? null : comfort);
        if (mode === 'challenge') run.hearts--;
        if (flight) verdict.replaceChildren(el('b', '', comfort));
        else verdict.innerHTML = mode === 'learn'
          ? `<b>${comfort}</b><small>${tx(q.why)}</small>`
          : `<b>${comfort}</b><small>${t('answerIs')} <bdi>${game.solution}</bdi></small>`;
        hearts();
      }
      if (flight) {
        const headline = $('b', verdict);
        const note = el('small');
        note.textContent = tx(q.why);
        note.dir = 'auto';
        verdict.replaceChildren(headline, note);
      }
      const combo = $('.q-combo', root);
      combo.hidden = run.combo < 2;
      combo.innerHTML = `${Q.art('flame')}<bdi>${run.combo}</bdi> ${t('inARow')}`;
      combo.classList.remove('pop'); void combo.offsetWidth; combo.classList.add('pop');
      save();
      action.disabled = false;
      // Learning mode lets the student try the same question again; the other modes move on.
      const again = decision?.retry ?? (!right && mode === 'learn');
      action.textContent = t(again ? 'retry' : 'next');
      onAction = async () => {
        action.disabled = true;
        if (again) return show(true);
        if (decision?.failed || (mode === 'challenge' && run.hearts <= 0)) { release(); return outOfHearts(run); }
        run.at++;
        track();
        if (run.at >= run.queue.length) { await wait(220); if (root.isConnected) await complete(); return; }
        card.classList.add('leaving');
        await wait(185);
        if (root.isConnected) show(false);
      };
      action.focus();
    }
    show(false);
  }

  function floatXp(anchor, amount) {
    if (calm) return;
    const box = anchor.getBoundingClientRect(), chip = el('span', 'q-float', `+${amount}`);
    chip.dir = 'ltr';
    chip.style.left = box.left + box.width / 2 + 'px';
    chip.style.top = box.top + 'px';
    document.body.append(chip);
    chip.animate([{ transform: 'translate(-50%,0)', opacity: 1 }, { transform: 'translate(-50%,-140px) scale(1.3)', opacity: 0 }], { duration: 900, easing: 'ease-out' })
      .finished.then(() => chip.remove());
  }

  function outOfHearts(run) {
    layer.innerHTML = `<section class="q-finale" role="dialog" aria-modal="true" aria-label="${t('outOfHearts')}">
      ${Q.orbi('encourage')}<h1>${t('outOfHearts')}</h1><p>${t('outText')}</p>
      <div class="q-row"><button type="button" class="q-primary" data-learn>${t('learn')}</button><button type="button" class="q-ghost" data-map>${t('backMap')}</button></div></section>`;
    $('[data-learn]', layer).addEventListener('click', e => config ? launch(run.mission, 'learn', e.currentTarget) : play({ mission: run.mission, mode: 'learn', queue: run.queue }));
    $('[data-map]', layer).addEventListener('click', () => go(run.mission.planet));
    $('[data-learn]', layer).focus();
  }

  /* ---------- Mission complete ---------- */
  function finish(run, result) {
    const { mission, mode, queue } = run;
    const stars = result?.stars ?? (run.mistakes === 0 ? 3 : run.mistakes <= 2 ? 2 : 1);
    const before = level(), partsBefore = earned(), newBadges = [];
    const award = (key) => { if (!state.badges.includes(key)) { state.badges.push(key); newBadges.push(key); } };
    let bonus = 0, unlocked = null;

    if (result) {
      const first = mission && !state.done[mission.id];
      newBadges.push(...result.snapshot.badges.filter(b => !state.badges.includes(b)));
      sync(result.snapshot);
      if (first && result.passed && mission.gate) unlocked = Q.planets[mission.planet].regions[mission.r + 1];
    } else if (mission) {
      const first = !state.done[mission.id];
      state.done[mission.id] = Math.max(stars, state.done[mission.id] || 0);
      bonus = stars * 5 + (mission.gate ? 30 : 0);
      if (!state.daily) { state.daily = true; bonus += 50; }
      if (!state.planets.includes(mission.planet)) state.planets.push(mission.planet);
      award('liftoff');
      if (stars === 3) award('flawless');
      if (mode === 'challenge') award('brave');
      if (state.planets.length === 2) award('bilingual');
      const nextRegion = Q.planets[mission.planet].regions[mission.r + 1];
      if (first && mission.gate && nextRegion) { unlocked = nextRegion; award('pathfinder'); }
    }
    const total = result?.xp ?? (run.xp + bonus);
    if (!result) {
      if (!state.streakToday) { state.streak++; state.streakToday = true; }
      state.xp += total;
      state.weekXp += total;
    }
    save();
    drawHud();
    const newPart = earned() > partsBefore ? Q.upgrades[earned() - 1] : null;

    const accuracy = Math.round(100 * (result?.correct ?? run.firstTry) / queue.length);
    if (result && !result.passed) {
      layer.innerHTML = `<section class="q-finale" role="dialog" aria-modal="true" aria-label="${t('warmup')}">
        ${Q.orbi('encourage')}<h1>${t('warmup')}</h1><p><bdi>${accuracy}%</bdi> · ${t('accuracy')}</p>
        <p>${t(mission ? 'target' : 'session')}</p><button type="button" class="q-primary">${t('retry')}</button>
        <button type="button" class="q-ghost">${t('backMap')}</button></section>`;
      $('.q-primary', layer).onclick = e => launch(mission, mission ? 'learn' : 'practice', e.currentTarget);
      $('.q-ghost', layer).onclick = () => go(mission?.planet || 'practice');
      $('.q-primary', layer).focus();
      return;
    }
    const title = t(mission ? 'missionDone' : 'reviewDone');
    const next = mission && currentOf(mission.planet);
    const planet = mission ? mission.planet : null;
    layer.innerHTML = `<section class="q-finale" role="dialog" aria-modal="true" aria-label="${title}">
      <canvas class="q-confetti" aria-hidden="true"></canvas>
      <div class="q-big-stars" role="img" aria-label="${stars} / 3">${[1, 2, 3].map((i) => Q.art('star', i <= stars ? 'won' : 'off')).join('')}</div>
      ${Q.orbi('complete')}
      <h1>${title}</h1>
      ${result && mission && !total ? `<p class="q-soft">${t('passed')}</p>` : ''}
      ${run.flight?.timed ? `<p class="q-ribbon">${Q.art(result.seconds <= 90 ? 'bolt' : 'target')}<bdi>${result.seconds} / 90 s</bdi></p>` : ''}
      <div class="q-scores">
        <div><small>${t('xp')}</small><span>${Q.art('bolt')}<b data-count="${total}">0</b></span></div>
        <div><small>${t('accuracy')}</small><span>${Q.art('target')}<b data-count="${accuracy}" data-suffix="%">0</b></span></div>
        <div><small>${t('streak')}</small><span>${Q.art('flame')}<b>${state.streak}</b></span></div>
      </div>
      <div class="q-reward">${ship()}<div>${nextUpgrade()}</div></div>
      ${level() > before ? `<p class="q-ribbon">${config ? tx(['ترقية السفينة', 'Ship level up']) : t('levelUp')} <bdi>${level()}</bdi></p>` : ''}
      ${newBadges.map((key) => `<p class="q-ribbon">${Q.art('medal-' + key)}${t('newBadge')}: ${tx(Q.badges.find((x) => x[0] === key)[1])}</p>`).join('')}
      ${result?.snapshot.pending && mission ? `<button type="button" class="q-review-next" data-review>${Q.art('target')}${t('practice')} · ${result.snapshot.pending}</button>` : ''}
      <div class="q-row">${next && !unlocked && !newPart ? `<button type="button" class="q-primary" data-next>${t('nextMission')}</button>` : ''}
        <button type="button" class="${next && !unlocked && !newPart ? 'q-ghost' : 'q-primary'}" data-map>${unlocked || newPart ? t('next') : t('backMap')}</button></div>
    </section>`;
    if (standalone && newBadges.length) {
      const ribbons = layer.querySelectorAll('.q-ribbon');
      const group = el('div', 'q-ribbons');
      ribbons[0].before(group);
      group.append(...ribbons);
    }
    chime([523, 659, 784, 1046]);
    countUp();
    confetti($('.q-confetti', layer));
    layer.querySelectorAll('.q-big-stars .won').forEach((star, i) => setTimeout(() => { if (!star.isConnected) return; Q.burst(star, 14, 80); chime([760 + i * 180]); }, 260 + i * 280));
    const onward = () => unlocked ? chest(planet, unlocked) : go(planet || 'home');
    $('[data-map]', layer).addEventListener('click', () => newPart ? partReveal(newPart, onward) : onward());
    $('[data-review]', layer)?.addEventListener('click', e => launch(null, 'practice', e.currentTarget));
    $('[data-next]', layer)?.addEventListener('click', () => { go(planet); missionDialog(next); });
    $('.q-primary', layer).focus();
  }

  /* ---------- Reward moments ---------- */
  function reveal(label, html, onDone, button) {
    layer.innerHTML = `<section class="q-finale q-moment" role="dialog" aria-modal="true" aria-label="${label}">
      <canvas class="q-confetti" aria-hidden="true"></canvas><div class="q-rays" aria-hidden="true"></div>${html}
      <div class="q-row"><button type="button" class="q-primary" data-done>${button}</button></div></section>`;
    $('[data-done]', layer).addEventListener('click', onDone);
    $('[data-done]', layer).focus();
    chime([392, 523, 784, 1046, 1318]);
    confetti($('.q-confetti', layer));
    setTimeout(() => Q.burst($('.q-prize', layer), 30, 220), 450);
  }

  function partReveal([key, name], onDone) {
    state.off = state.off.filter((k) => k !== key);
    save();
    drawHud();
    reveal(t('newPart'), `<div class="q-prize">${ship('q-arrive')}</div><h1>${t('newPart')}</h1><h2>${tx(name)}</h2>`, onDone, t('great'));
  }

  // The gate's chest is opened by hand, then the next region appears.
  function chest(planet, [region, name]) {
    layer.innerHTML = `<section class="q-finale q-moment" role="dialog" aria-modal="true" aria-label="${t('chestTap')}">
      <div class="q-rays" aria-hidden="true"></div>
      <button type="button" class="q-chest" data-first aria-label="${t('chestTap')}">${Q.art('chest')}</button><p class="q-soft">${t('chestTap')}</p></section>`;
    const box = $('.q-chest', layer);
    box.addEventListener('click', async () => {
      box.classList.add('opening');
      chime([440, 554, 659]);
      await wait(700);
      Q.burst(box, 36, 260);
      await wait(150);
      reveal(t('newRegion'), `<div class="q-prize" data-region="${region}">${Q.art('land-' + region, 'q-arrive')}${Q.orbi('discover')}</div>
        <h1>${t('newRegion')}</h1><h2>${tx(name)}</h2>`, () => go(planet, region), t('explore'));
    }, { once: true });
    box.focus();
  }

  function countUp() {
    layer.querySelectorAll('[data-count]').forEach((node) => {
      const goal = Number(node.dataset.count), suffix = node.dataset.suffix || '', start = performance.now();
      const step = (now) => {
        const part = calm ? 1 : Math.min(1, (now - start) / 1100);
        node.textContent = Math.round(goal * part) + suffix;
        if (part < 1 && node.isConnected) requestAnimationFrame(step);
      };
      requestAnimationFrame(step);
    });
  }

  function confetti(canvas) {
    if (calm || !canvas) return;
    const context = canvas.getContext('2d');
    canvas.width = innerWidth;
    canvas.height = innerHeight;
    const css = getComputedStyle(document.documentElement);
    const colours = ['math', 'lang', 'sun', 'rose', 'orbi', 'leaf'].map((n) => css.getPropertyValue('--quest-' + n));
    const bits = Array.from({ length: 170 }, (_, i) => ({ x: innerWidth / 2, y: innerHeight * 0.32, vx: (Math.random() - 0.5) * 17, vy: -Math.random() * 13 - 2,
      size: 5 + Math.random() * 8, turn: Math.random() * 6, colour: colours[i % colours.length] }));
    let frame = 0;
    (function draw() {
      if (!canvas.isConnected || frame++ > 230) return context.clearRect(0, 0, canvas.width, canvas.height);
      context.clearRect(0, 0, canvas.width, canvas.height);
      for (const b of bits) {
        b.x += b.vx; b.y += b.vy; b.vy += 0.24; b.vx *= 0.985; b.turn += 0.15;
        context.save();
        context.translate(b.x, b.y);
        context.rotate(b.turn);
        context.fillStyle = b.colour;
        context.fillRect(-b.size / 2, -b.size / 4, b.size, b.size / 2 * Math.abs(Math.cos(b.turn)) + 2);
        context.restore();
      }
      requestAnimationFrame(draw);
    })();
  }

  /* ---------- Pages behind the side menu ---------- */
  const page = (title, sub, html) => {
    stage.innerHTML = `<section class="q-page"><h1>${title}</h1>${sub ? `<p class="q-soft">${sub}</p>` : ''}${html}</section>`;
    return stage.firstElementChild;
  };
  let scope = 'platform';
  const views = {
    home: showHome,

    league() {
      // No competition rules exist yet, so a signed-in student sees no ranks and no other names.
      if (config) return page(t('league'), t('leagueText'), `<div class="q-center">${Q.orbi('ready')}<b>${t('leagueClosed')}</b></div>`);
      if (state.independent) scope = 'platform';
      const rows = [...Q.league[scope], ['__you', state.weekXp, 2]].sort((a, b) => b[1] - a[1]);
      const who = (name) => name === '__you' ? t('you') : name;
      const face = (name) => `<span class="q-avatar" data-hue="${[...name].reduce((n, c) => n + c.charCodeAt(0), 0) % 5}">${name === '__you' ? [...t('you')][0] : [...name][0]}</span>`;
      const change = (n) => n > 0 ? `<i class="up">▲ ${n}</i>` : n < 0 ? `<i class="down">▼ ${-n}</i>` : '<i>–</i>';
      const root = page(t('league'), `${t('thisWeek')} · ${t('endsIn')}`, `
        <div class="q-tabs">${['platform', 'school', 'klass'].map((key) =>
          `<button type="button" data-scope="${key}" aria-pressed="${key === scope}" ${state.independent && key !== 'platform' ? 'disabled' : ''}>${t(key)}</button>`).join('')}</div>
        <ol class="q-podium">${[1, 0, 2].map((i) => `<li class="place-${i + 1} ${rows[i][0] === '__you' ? 'me' : ''}">${face(rows[i][0])}<b dir="auto">${who(rows[i][0])}</b><small><bdi>${rows[i][1]}</bdi> ${t('xp')}</small><span class="q-step">${i + 1}</span></li>`).join('')}</ol>
        <ol class="q-ranks">${rows.slice(3).map(([name, xp, move], i) => `<li class="${name === '__you' ? 'me' : ''}"><span>${i + 4}</span>${face(name)}<b dir="auto">${who(name)}</b>${change(move)}<small><bdi>${xp}</bdi> ${t('xp')}</small></li>`).join('')}</ol>
        <label class="q-check"><input type="checkbox" ${state.independent ? 'checked' : ''}/> ${t('independent')}</label>
        <p class="q-soft">${state.independent ? t('independentText') : t('privacy')}</p>`);
      root.querySelectorAll('[data-scope]').forEach((b) => b.addEventListener('click', () => { scope = b.dataset.scope; views.league(); }));
      $('input', root).addEventListener('change', (e) => { state.independent = e.target.checked; save(); views.league(); });
    },

    quests() {
      page(t('quests'), '', `<div class="q-box">${dailyQuest()}${config ? '' : `<p class="q-soft">${t('reward')}: <bdi>+50</bdi> ${t('xp')}</p>`}</div><div class="q-box">${weeklyQuest()}</div>
        ${config ? `<div class="q-box"><header><h2>${t('realWeek')}</h2></header>${config.record.challenges.map((c) => quest('target', escape(c.name), t('recorded'), c.shown, c.target)).join('')}</div>` : ''}`);
    },

    hangar(changed) {
      const owned = Q.upgrades.map(([key, name, need], i) => ({ key, name, need, bit: 1 << i, has: level() >= need, on: level() >= need && !state.off.includes(key) }));
      const root = page(t('hangar'), t('earnedOnly'), `
        <div class="q-bay ${changed ? 'is-changed' : ''}" data-paint="${state.paint}"><div class="q-rays" aria-hidden="true"></div><span class="q-pad" aria-hidden="true"></span>${ship()}</div>
        <div class="q-swatches" role="group" aria-label="${t('paint')}">${Q.paints.map(([key, name, need]) => `<button type="button" data-paint="${key}" ${level() >= need ? '' : 'disabled'} aria-pressed="${state.paint === key}">
          <i>${level() >= need ? '' : Q.lock}</i><b>${tx(name)}</b><small>${level() >= need ? '' : config ? (need - 1) * PER_LEVEL + ' XP' : t('atLevel') + ' ' + need}</small></button>`).join('')}</div>
        <h2>${t('parts')}</h2>
        <ul class="q-items">${owned.map((p) => `<li><button type="button" data-part="${p.key}" ${p.has ? '' : 'disabled'} aria-pressed="${p.on}">
          ${ship('', state.paint, fitted() | p.bit)}<b>${tx(p.name)}</b><small>${p.has ? (p.on ? Q.tick + t('fitted') : t('removed')) : Q.lock + config ? (p.need - 1) * PER_LEVEL + ' XP' : t('atLevel') + ' ' + p.need}</small></button></li>`).join('')}</ul>
        <div class="q-box">${nextUpgrade()}</div>`);
      const change = (apply) => { apply(); save(); chime([700, 990, 1320]); drawRail(); views.hangar(true); Q.burst($('.q-bay', stage), 26, 180); };
      root.querySelectorAll('button[data-paint]').forEach((b) => b.addEventListener('click', () => change(() => { state.paint = b.dataset.paint; })));
      root.querySelectorAll('[data-part]').forEach((b) => b.addEventListener('click', () => change(() => {
        const key = b.dataset.part;
        state.off = state.off.includes(key) ? state.off.filter((k) => k !== key) : [...state.off, key];
      })));
    },

    badges() {
      const real = config ? `<h2>${t('realBadges')}</h2><ul class="q-items q-medals">${config.record.badges.map((b) =>
        `<li class="${b.earned ? 'owned' : ''}">${Q.art(b.earned ? 'medal-pathfinder' : 'medal-locked')}<b>${escape(b.name)}</b><small>${escape(b.rule)}</small><small><bdi>${b.shown}/${b.target}</bdi></small></li>`).join('')}</ul>
        <h2>${t('practiceBadges')}</h2>` : '';
      page(t('badges'), '', `${recordBox()}${real}<ul class="q-items q-medals">${Q.badges.map(([key, name, how]) => {
        const owned = state.badges.includes(key);
        return `<li class="${owned ? 'owned' : ''}">${Q.art(owned ? 'medal-' + key : 'medal-locked')}<b>${tx(name)}</b><small>${tx(how)}</small></li>`;
      }).join('')}</ul>`);
    },

    practice() {
      const count = state.mistakes.length;
      const root = page(t('practice'), count ? `<bdi>${count}</bdi> ${t('waiting')}` : t('noMistakes'), `
        ${config ? `<p class="q-soft">${t('session')}</p>` : ''}<div class="q-center">${Q.orbi(count ? 'ready' : 'celebrate')}${count ? `<button type="button" class="q-primary" data-first>${t('review')}</button>` : ''}</div>`);
      $('[data-first]', root)?.addEventListener('click', e => config ? launch(null, 'practice', e.currentTarget) : play({ mission: null, mode: 'practice', queue: state.mistakes.slice(0, 6).map(Q.question) }));
    }
  };

  // On the student page the workspace owns the light and dark theme.
  if (!config) {
    let theme = 'light';
    try { theme = localStorage.getItem('orbitTheme') === 'dark' ? 'dark' : 'light'; } catch { /* light */ }
    document.documentElement.dataset.theme = document.body.dataset.theme = theme;
  }
  go('home');
})();
