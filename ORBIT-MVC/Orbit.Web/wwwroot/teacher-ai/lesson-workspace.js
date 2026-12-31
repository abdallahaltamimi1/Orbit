/* The page of a created lesson (Views/TeacherAiStudio/Lesson.cshtml) and of a saved preparation (Draft.cshtml).
   Every form is posted in the background. The server answers with the page as it is after the change, and the page is drawn again from that answer:
   the script never guesses what the lesson looks like. Without this script the same forms work with a normal page load. */
(() => {
  const ui = window.OrbitUI;
  const main = () => document.querySelector('[data-lw-page]');
  const word = key => document.getElementById('lw-words').dataset[key] || '';
  let opener = null, busy = false;
  const opened = new WeakMap();   // what a dialog's form held when it was opened

  /* ---------- Talking to the server ---------- */
  async function send(url, body) {
    const response = await fetch(url, { method: body ? 'POST' : 'GET', body, headers: { 'X-Orbit-Async': '1' }, credentials: 'same-origin' });
    const version = response.headers.get('x-lesson-version');
    if (version) main().querySelectorAll('input[name="version"]').forEach(field => { field.value = version; });
    if (response.ok) return response;
    const answer = await response.json().catch(() => null);
    const error = new Error(answer?.message || word(response.status === 429 ? 'limit' : 'failed'));
    error.code = answer?.status;
    throw error;
  }

  /* Puts the page of the answer in place of this one, keeps the place the teacher was reading, and says what happened. */
  function show(html, url) {
    const next = new DOMParser().parseFromString(html, 'text/html').querySelector('[data-lw-page]');
    if (!next) { location.assign(url); return; }   // signed out, or the lesson is gone: the server's own page says it
    const section = opener?.closest('.lw-part');
    const place = section && { id: section.id, at: [...section.querySelectorAll('button')].indexOf(opener.closest('.o-menu') ? opener.closest('.o-pop').querySelector('button') : opener) };
    const status = next.querySelector('[data-lw-status]');
    const message = status?.textContent.trim(), tone = status?.dataset.lwStatus;
    const stageChanged = !!next.querySelector('.lw-docs') !== !!main().querySelector('.lw-docs');
    const top = scrollY;
    if (tone === 'success' && !status.querySelector('a')) status.remove();
    main().replaceWith(document.adoptNode(next));
    if (stageChanged) {
      history.pushState(null, '', url);
      scrollTo(0, 0);
      main().querySelector('h1').tabIndex = -1;
      main().querySelector('h1').focus({ preventScroll: true });
    } else {
      scrollTo(0, top);
      const same = place && document.getElementById(place.id);
      (same?.querySelectorAll('button')[place.at] || same?.querySelector('button'))?.focus({ preventScroll: true });
    }
    if (message) ui.toast(message, { tone });
    mark();
  }

  const setBusy = (button, on) => {
    busy = on;
    if (!button?.isConnected) return;
    button.disabled = on;
    button.toggleAttribute('aria-busy', on);
    if (on) button.setAttribute('aria-busy', 'true');
  };

  function showError(form, message) {
    const box = form.closest('dialog')?.querySelector('.o-modal-error');
    if (!box) { ui.toast(message, { tone: 'danger' }); return; }
    box.querySelector('.o-modal-error-text').textContent = message;
    box.classList.add('on');
    box.scrollIntoView({ block: 'nearest' });
  }

  // orbit-ui.js asks for the confirmation first and then sends the form again; until then the event is already cancelled.
  document.addEventListener('submit', async event => {
    const form = event.target;
    if (event.defaultPrevented || !form.matches('[data-lw-async], form[data-lw-file]')) return;
    event.preventDefault();
    if (busy) return;
    const button = event.submitter;
    if (form.matches('[data-lw-file]')) { await makeFile(button, form.action, new FormData(form)); return; }
    const url = button?.getAttribute('formaction') || form.getAttribute('action');
    if (button?.closest('.lw-part')) opener = button;
    const writing = button?.matches('[data-lw-ai]');
    const note = writing ? ui.toast(word('writing'), { tone: 'info', timeout: 0 }) : null;
    main().classList.toggle('is-writing', !!writing);
    const dialog = form.closest('dialog');
    setBusy(button, true);
    try {
      const response = await send(url, new FormData(form));
      const html = await response.text();
      if (dialog) { opened.delete(dialog); dialog.close(); }
      show(html, response.url);
    } catch (error) {
      showError(form, error.message || word('failed'));
    } finally {
      setBusy(button, false);
      main().classList.remove('is-writing');
      note?.remove?.();
    }
  });

  /* ---------- Files ---------- */
  document.addEventListener('click', event => {
    const link = event.target.closest('a[data-lw-file]');
    if (!link) return;
    event.preventDefault();
    if (!busy) makeFile(link, link.href);
  });

  function nameOf(response) {
    const header = response.headers.get('content-disposition') || '';
    const encoded = header.match(/filename\*=UTF-8''([^;]+)/i)?.[1];
    return encoded ? decodeURIComponent(encoded) : header.match(/filename="?([^";]+)"?/i)?.[1] || 'ORBIT';
  }

  async function makeFile(button, url, body) {
    const card = button.closest('.lw-file');
    const label = button.lastChild, text = label.textContent;
    setBusy(button, true);
    card?.classList.add('is-making');
    label.textContent = word('making');
    try {
      const response = await send(url, body);
      if ((response.headers.get('content-type') || '').includes('text/html')) { show(await response.text(), response.url); return; }
      const link = document.createElement('a');
      link.href = URL.createObjectURL(await response.blob());
      link.download = nameOf(response);
      link.click();
      setTimeout(() => URL.revokeObjectURL(link.href), 60000);
      ui.toast(word('made'), { tone: 'success' });
    } catch (error) {
      if (error.code === 'PreparationEdited' && body && await ui.confirm({ message: word('replace'), ok: word('replaceOk'), tone: 'danger' })) {
        body.set('replace', 'true');
        label.textContent = text;
        setBusy(button, false);
        await makeFile(button, url, body);
        return;
      }
      if (error.code !== 'PreparationEdited') ui.toast(error.message || word('failed'), { tone: 'danger' });
    } finally {
      label.textContent = text;
      card?.classList.remove('is-making');
      setBusy(button, false);
    }
  }

  /* ---------- Dialogs ---------- */
  // Shows the fields of the chosen kind. The others are switched off, so they are neither required nor sent.
  function showKind(dialog) {
    const kind = dialog.querySelector('[data-lw-kind]')?.value;
    if (kind === undefined) return;
    dialog.querySelectorAll('[data-lw-for]').forEach(group => {
      const on = group.dataset.lwFor.split(' ').includes(kind);
      group.hidden = !on;
      if (group.matches('details')) return;
      group.querySelectorAll('input, select, textarea').forEach(field => { field.disabled = !on; });
    });
  }

  function limit(list) {
    const boxes = [...list.querySelectorAll('input')], full = boxes.filter(x => x.checked).length >= Number(list.dataset.lwMax);
    boxes.forEach(x => { x.disabled = full && !x.checked; });
  }

  function some(list) {
    const boxes = [...list.querySelectorAll('input')];
    boxes[0]?.setCustomValidity(boxes.some(x => x.checked) ? '' : word('choose'));
  }

  const state = dialog => new URLSearchParams([...new FormData(dialog.querySelector('form'))].map(([k, v]) => [k, String(v)])).toString();
  const changed = dialog => dialog?.open && opened.has(dialog) && opened.get(dialog) !== state(dialog);

  document.addEventListener('click', event => {
    const button = event.target.closest('[data-o-open]');
    if (button) opener = button;
    const closer = event.target.closest('[data-o-close]'), dialog = closer?.closest('dialog[data-lw-guard]');
    if (dialog && changed(dialog)) { event.preventDefault(); event.stopImmediatePropagation(); leave(dialog); }
  }, true);
  document.addEventListener('cancel', event => {
    if (event.target.matches?.('dialog[data-lw-guard]') && changed(event.target)) { event.preventDefault(); leave(event.target); }
  }, true);
  async function leave(dialog) {
    if (await ui.confirm({ message: word('discard'), ok: word('discardOk'), tone: 'danger' })) { opened.delete(dialog); ui.close(dialog); }
  }
  addEventListener('beforeunload', event => {
    if ([...document.querySelectorAll('dialog[data-lw-guard][open]')].some(changed)) event.preventDefault();
  });

  document.addEventListener('orbit:open', event => {
    const dialog = event.target;
    if (!dialog.closest('[data-lw-page]')) return;
    const kinds = opener?.dataset.lwKinds?.split(','), select = dialog.querySelector('#lw-kind');
    if (kinds && select) {
      [...select.options].forEach(option => { option.hidden = option.disabled = !kinds.includes(option.value); });
      dialog.querySelector('[data-lw-kind-field]').hidden = kinds.length < 2;
      select.value = opener.dataset.oSetKind;
      dialog.querySelectorAll('details').forEach(x => { x.open = false; });
    }
    const right = dialog.querySelector('[data-lw-correct-value]')?.value;
    if (right) dialog.querySelectorAll('[data-lw-correct]').forEach(radio => { radio.checked = radio.value === right; });
    dialog.querySelectorAll('[data-lw-new-only]').forEach(field => { field.hidden = opener?.dataset.oSetNumber !== '0'; });
    dialog.querySelectorAll('[data-lw-max]').forEach(limit);
    dialog.querySelectorAll('[data-lw-some]').forEach(some);
    showKind(dialog);
    if (dialog.hasAttribute('data-lw-guard')) opened.set(dialog, state(dialog));
    [...dialog.querySelectorAll('.o-modal-b :is(input:not([type="hidden"], [type="radio"], [type="checkbox"]), textarea, select)')].find(x => !x.disabled && x.offsetParent)?.focus();
  });
  document.addEventListener('change', event => {
    if (event.target.matches('[data-lw-kind]')) showKind(event.target.closest('dialog'));
    const strategies = event.target.closest('[data-lw-max]'), choices = event.target.closest('[data-lw-some]');
    if (strategies) limit(strategies);
    if (choices) some(choices);
    // Agreeing is about what is chosen now: another choice asks for it again.
    const share = event.target.closest('#tl-share-dialog');
    if (share && event.target.name !== 'approved') share.querySelector('[name="approved"]').checked = false;
  });

  /* ---------- The list of parts follows the reading position ---------- */
  let watcher;
  function mark() {
    watcher?.disconnect();
    const links = new Map([...document.querySelectorAll('.lw-nav a')].map(link => [link.hash.slice(1), link]));
    if (!links.size) return;
    const inView = new Set();
    watcher = new IntersectionObserver(entries => {
      entries.forEach(entry => inView[entry.isIntersecting ? 'add' : 'delete'](entry.target.id));
      const current = [...links.keys()].find(id => inView.has(id));
      links.forEach((link, id) => link.toggleAttribute('aria-current', id === current));
      links.get(current)?.setAttribute('aria-current', 'true');
    }, { rootMargin: '-15% 0px -70% 0px' });
    document.querySelectorAll('.lw-part').forEach(part => watcher.observe(part));
  }
  addEventListener('popstate', () => location.reload());
  mark();
})();
