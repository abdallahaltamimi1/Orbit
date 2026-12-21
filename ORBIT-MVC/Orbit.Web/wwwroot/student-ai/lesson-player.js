// Student lesson player: shows one scene at a time (progress, previous / next, the scene list, arrow keys that follow the page
// direction) and remembers the open scene on the server so "continue" resumes there. Without this script every scene stays visible.
// The lesson setup dialog on the start page is opened here too. Layout and colours come from student-ai.css and the shared o-* components.
(() => {
  const player = document.querySelector('[data-sa-player]');
  if (player) {
    // Focus is local to the lesson. Do not overwrite the user's global sidebar preference.
    const focusButton = document.querySelector('[data-sa-focus]');
    if (focusButton) {
      focusButton.hidden = false;
      const setFocusMode = enabled => {
        document.body.classList.toggle('sa-focused', enabled);
        focusButton.querySelector('span').textContent = enabled ? focusButton.dataset.exit : focusButton.dataset.enter;
      };
      if (new URLSearchParams(location.search).get('present') === '1') setFocusMode(true);
      focusButton.addEventListener('click', () => setFocusMode(!document.body.classList.contains('sa-focused')));
      document.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || event.defaultPrevented || !document.body.classList.contains('sa-focused')) return;
        if (document.querySelector('dialog[open], #orbit-chat[data-state="open"]') || event.target.closest('select')) return;
        setFocusMode(false);
        focusButton.focus();
      });
    }

    const scenes = [...player.querySelectorAll('[data-sa-scene]')];
    const links = [...player.querySelectorAll('[data-sa-goto]')];
    const jump = player.querySelector('[data-sa-jump]');
    const prev = player.querySelector('[data-sa-prev]');
    const next = player.querySelector('[data-sa-next]');
    const count = player.querySelector('[data-sa-count]');
    const bar = player.querySelector('[data-sa-bar]');
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
    const template = player.dataset.saOf || '{0} / {1}';
    let current = 0;
    let saveTimer;

    const fromHash = () => scenes.findIndex(scene => `#${scene.id}` === location.hash);
    const save = index => {
      clearTimeout(saveTimer);
      saveTimer = setTimeout(() => {
        if (!token) return;
        const body = new URLSearchParams({ index: String(index), __RequestVerificationToken: token });
        fetch(player.dataset.saPosition, { method: 'POST', body, credentials: 'same-origin' }).catch(() => { /* the position is a convenience */ });
      }, 400);
    };
    const show = (index, { focus = false, remember = true } = {}) => {
      current = Math.max(0, Math.min(scenes.length - 1, index));
      scenes.forEach((scene, i) => { scene.hidden = i !== current; });
      links.forEach((link, i) => { if (i === current) link.setAttribute('aria-current', 'step'); else link.removeAttribute('aria-current'); });
      jump.selectedIndex = current;
      prev.disabled = current === 0;
      next.disabled = current === scenes.length - 1;
      count.textContent = template.replace('{0}', current + 1).replace('{1}', scenes.length);
      bar?.style.setProperty('--p', `${Math.round((current + 1) * 100 / scenes.length)}%`);
      if (focus) scenes[current].querySelector('h3')?.focus({ preventScroll: false });
      if (remember) save(current);
    };

    scenes.forEach(scene => scene.querySelector('h3')?.setAttribute('tabindex', '-1'));
    player.classList.add('is-enhanced');
    jump.addEventListener('change', () => show(jump.selectedIndex, { focus: true }));
    prev.addEventListener('click', () => show(current - 1, { focus: true }));
    next.addEventListener('click', () => show(current + 1, { focus: true }));
    links.forEach((link, i) => link.addEventListener('click', event => { event.preventDefault(); show(i, { focus: true }); }));
    player.addEventListener('keydown', event => {
      if (event.target.closest('input, textarea, select, button, a, dialog')) return;
      const rtl = getComputedStyle(player).direction === 'rtl';
      if (event.key === 'ArrowRight') { event.preventDefault(); show(current + (rtl ? -1 : 1), { focus: true }); }
      if (event.key === 'ArrowLeft') { event.preventDefault(); show(current + (rtl ? 1 : -1), { focus: true }); }
    });
    const hashed = fromHash();
    const review = player.closest('details');
    if (review) {
      if (hashed >= 0 || location.hash === '#sa-player') review.open = true;
      document.querySelector('a[href="#sa-player"]')?.addEventListener('click', () => { review.open = true; });
    }
    show(hashed >= 0 ? hashed : Number(player.dataset.saStart || 0), { remember: hashed >= 0 });
  }

  // A reference in an assistant reply belongs to that reply's own sources.
  document.querySelectorAll('.sa-cite a').forEach(link => {
    link.addEventListener('click', event => {
      const local = link.closest('.sa-help, .sa-turn')?.querySelector('details.sa-citations');
      const sources = local || document.querySelector(link.hash)?.querySelector('details.sa-citations');
      if (!sources) return;
      event.preventDefault();
      sources.open = true;
      sources.querySelector('summary').focus();
      sources.scrollIntoView({ block: 'nearest' });
    });
  });

  // Start page: the main button opens the lesson setup dialog (language, depth, length); "Generate" in the dialog submits the form.
  const setup = document.querySelector('#sa-setup');
  const opener = document.querySelector('[data-sa-setup]');
  if (setup && opener) {
    opener.addEventListener('click', event => {
      const form = opener.form;
      if (!form?.querySelector('#sa-node-id')?.value) return;   // the existing check explains that a lesson must be chosen first
      event.preventDefault();
      setup.showModal();
      setup.querySelector('input:checked')?.focus();
    });
    // The loading message is shown on the page, so the dialog closes once the lesson is requested.
    opener.form?.addEventListener('submit', () => { if (setup.open) setup.close(); });
  }
})();
