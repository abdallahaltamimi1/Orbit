// The written lesson. Reading: the whole lesson is on the page, and the progress line, the saved position and the question field follow the part
// that is being read. Focus mode: one part at a time, with previous / next and the arrow keys in the direction of the page.
(() => {
  const player = document.querySelector('[data-sa-player]');
  if (player) {
    const scenes = [...player.querySelectorAll('[data-sa-scene]')];
    const jump = player.querySelector('[data-sa-jump]');
    const prev = player.querySelector('[data-sa-prev]');
    const next = player.querySelector('[data-sa-next]');
    const count = player.querySelector('[data-sa-count]');
    const bar = player.querySelector('[data-sa-bar]');
    const ask = player.querySelector('[data-sa-ask]');
    const review = player.closest('details');
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    let current = 0, saveTimer, sending = Promise.resolve(), paused = false, focused = false, saved = Number(player.dataset.saStart || 0);

    const save = () => {
      clearTimeout(saveTimer);
      saveTimer = setTimeout(() => {
        if (!token || paused || saved === current) return;
        saved = current;
        const body = new URLSearchParams({ index: String(current), __RequestVerificationToken: token });
        sending = fetch(player.dataset.saPosition, { method: 'POST', body, credentials: 'same-origin' }).catch(() => { /* the position is a convenience */ });
      }, 700);
    };
    // Both the position and an answer change the same lesson. While student-ai.js waits for an answer, the position is not sent.
    window.OrbitLessonPosition = {
      pause() { paused = true; clearTimeout(saveTimer); return sending; },
      resume() { paused = false; save(); }
    };
    // Which part is being read now.
    const mark = (index, remember = true) => {
      current = Math.max(0, Math.min(scenes.length - 1, index));
      jump.selectedIndex = current;
      prev.disabled = current === 0;
      next.disabled = current === scenes.length - 1;
      count.textContent = player.dataset.saOf.replace('{0}', current + 1).replace('{1}', scenes.length);
      bar.style.setProperty('--p', Math.round((current + 1) * 100 / scenes.length) + '%');
      if (ask) {
        const id = scenes[current].dataset.sceneId;
        ask.action = ask.dataset.saAsk.replace('{0}', id);
        ask.dataset.saLive = 'thread-' + id;
      }
      if (remember) save();
    };
    const open = (index, { focus = true, remember = true } = {}) => {
      mark(index, remember);
      if (focused) scenes.forEach((scene, i) => { scene.hidden = i !== current; });
      if (focus) scenes[current].querySelector('h3').focus({ preventScroll: true });
      if (!focused) scenes[current].scrollIntoView({ block: 'start', behavior: calm.matches ? 'auto' : 'smooth' });
    };

    // Reading: the last part whose top has passed the upper third of the window.
    let waiting = false;
    const follow = () => {
      waiting = false;
      if (focused || review && !review.open) return;
      const line = innerHeight / 3;
      const index = scenes.findLastIndex(scene => scene.getBoundingClientRect().top <= line);
      if (index >= 0 && index !== current) mark(index);
    };
    addEventListener('scroll', () => { if (!waiting) { waiting = true; requestAnimationFrame(follow); } }, { passive: true });

    scenes.forEach(scene => scene.querySelector('h3').setAttribute('tabindex', '-1'));
    jump.addEventListener('change', () => open(jump.selectedIndex));
    prev.addEventListener('click', () => open(current - 1));
    next.addEventListener('click', () => open(current + 1));

    // Focus is local to the lesson. Do not overwrite the user's global sidebar preference.
    const button = document.querySelector('[data-sa-focus]');
    const focusMode = enabled => {
      focused = enabled;
      document.body.classList.toggle('sa-focused', enabled);
      if (review && enabled) review.open = true;
      scenes.forEach((scene, i) => { scene.hidden = enabled && i !== current; });
      button.querySelector('span').textContent = enabled ? button.dataset.exit : button.dataset.enter;
      button.setAttribute('aria-pressed', String(enabled));
      if (!enabled) scenes[current].scrollIntoView({ block: 'start' });
    };
    if (button) {
      button.hidden = false;
      button.addEventListener('click', () => focusMode(!focused));
      document.addEventListener('keydown', event => {
        if (!focused || event.defaultPrevented || event.target.closest('select, input, textarea') || document.querySelector('dialog[open], #orbit-chat[data-state="open"]')) return;
        if (event.key === 'Escape') { focusMode(false); button.focus(); }
        const rtl = getComputedStyle(player).direction === 'rtl';
        if (event.key === 'ArrowRight') { event.preventDefault(); open(current + (rtl ? -1 : 1)); }
        if (event.key === 'ArrowLeft') { event.preventDefault(); open(current + (rtl ? 1 : -1)); }
      });
    }

    // Opening: the part named in the address, or the part the student was reading last time.
    const named = scenes.findIndex(scene => '#' + scene.id === location.hash);
    if (review) {
      if (named >= 0 || location.hash === '#sa-player') review.open = true;
      document.addEventListener('click', event => { if (event.target.closest('a[href="#sa-player"]')) review.open = true; });
    }
    if (named >= 0) open(named);
    else if (saved > 0 && !review && !location.hash) open(saved, { focus: false, remember: false });
    else mark(saved, false);
    if (button && new URLSearchParams(location.search).get('present') === '1') focusMode(true);
  }

  // A reference in an assistant reply belongs to that reply's own sources.
  document.addEventListener('click', event => {
    const link = event.target.closest('.sa-cite a');
    if (!link) return;
    const local = link.closest('.sl-note, .sl-turn, .sa-turn')?.querySelector('details.sa-citations');
    const sources = local || document.querySelector(link.hash)?.querySelector('details.sa-citations');
    if (!sources) return;
    event.preventDefault();
    sources.open = true;
    sources.querySelector('summary').focus();
    sources.scrollIntoView({ block: 'nearest' });
  });
})();
