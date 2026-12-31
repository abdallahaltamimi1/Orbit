// The student learning pages: the setup dialog and the forms that ask the server for help or check an answer. Those forms work without this
// script (the page loads again); with it only the changed part of the page is replaced, so the student keeps the place in the lesson.
(() => {
  // The shared assistant mounts only for eligible accounts. Reuse its own open and focus behavior.
  const assistant = document.querySelector('[data-sa-assistant]');
  const launcher = document.getElementById('oc-launcher');
  if (assistant && launcher) {
    assistant.hidden = false;
    assistant.addEventListener('click', () => launcher.click());
  }

  // The library and creation shortcuts share a lesson picker but open different sections.
  document.querySelectorAll('[data-o-open="#sa-practice"]').forEach(opener => {
    opener.addEventListener('click', () => {
      const history = opener.hasAttribute('data-sa-history');
      document.querySelectorAll('#sa-practice a[href$="#sa-quiz"], #sa-practice a[href$="#sq-history"]').forEach(link => {
        link.hash = history ? 'sq-history' : 'sa-quiz';
      });
    });
  });

  const videos = document.querySelector('[data-sa-videos]');
  if (videos) {
    document.addEventListener('orbit:student-jobs', ({ detail }) => {
      videos.textContent = detail.offline || detail.busy ? '' : '(' + detail.videoCount + ')';
    });
  }

  // ---- From your teachers: asked for after the lesson is on the screen. Without a match, or without an answer, nothing is shown. ----
  const more = document.querySelector('[data-sl-more]');
  if (more) {
    fetch(more.dataset.slMore, { headers: { Accept: 'text/html' } })
      .then(response => response.status === 200 && !response.redirected ? response.text() : '')
      .then(html => { more.innerHTML = html; more.hidden = !html; })
      .catch(() => { /* the lesson is complete without it */ });
  }

  // ---- The setup dialog ----
  const startForm = document.getElementById('sa-start-form');
  const setup = document.getElementById('sa-setup');
  if (startForm && setup) {
    const alert = document.getElementById('sa-feedback');
    const topic = document.getElementById('sa-topic');
    const clear = () => { alert.hidden = true; topic.removeAttribute('aria-invalid'); };
    // Shows under the title why the lesson did not start. The texts come from the server or are the student's own, so they are never written as HTML.
    // Without an answer from the server it is a failure of the service.
    const explain = feedback => {
      feedback ||= { title: alert.dataset.failedTitle, text: alert.dataset.failedText, problem: true, icon: 'alert', topics: [] };
      alert.classList.toggle('danger', feedback.problem);
      alert.classList.toggle('warning', !feedback.problem);
      alert.querySelectorAll('[data-icon]').forEach(icon => { icon.hidden = icon.dataset.icon !== feedback.icon; });
      alert.querySelector('[data-sa-title]').textContent = feedback.title;
      alert.querySelector('[data-sa-text]').textContent = feedback.text;
      const topics = alert.querySelector('[data-sa-topics]');
      topics.hidden = !feedback.label;
      const label = document.createElement('span');
      label.textContent = feedback.label || '';
      topics.replaceChildren(label, ...feedback.topics.map(name => {
        const chip = document.createElement('button');
        chip.type = 'button';
        chip.className = 'o-chip';
        chip.dir = 'auto';
        chip.textContent = name;
        // The student decides: the click fills the title and opens the dialog again, with the choices made before.
        chip.addEventListener('click', () => { topic.value = name; startForm.querySelector('[data-sa-setup]').click(); });
        return chip;
      }));
      setup.close();
      alert.hidden = false;
      if (!feedback.problem) topic.setAttribute('aria-invalid', 'true');
      topic.focus();
      alert.scrollIntoView({ block: 'nearest' });
    };
    topic.addEventListener('input', clear);
    startForm.querySelector('[data-sa-setup]').addEventListener('click', event => {
      event.preventDefault();
      // The browser names the field that is missing before the dialog opens.
      if (!startForm.reportValidity()) return;
      clear();
      setup.showModal();
      setup.querySelector('[name=mode]:checked').focus();
    });
    // First the server checks the title and opens the session, while the dialog can still show why not. Then interactive learning continues on its own page,
    // and the other two ways are written in the background by the job tracker, which gets the session that was just opened.
    const sessions = startForm.dataset.jobInput;
    delete startForm.dataset.jobInput;
    startForm.addEventListener('submit', async event => {
      const data = new FormData(startForm);
      if (startForm.dataset.sessionId) { setTimeout(() => { delete startForm.dataset.sessionId; }); setup.close(); return; }
      event.preventDefault();
      const button = setup.querySelector('[data-sa-generate]');
      if (button.getAttribute('aria-busy') === 'true') return;
      button.setAttribute('aria-busy', 'true');
      clear();
      try {
        const response = await fetch(sessions, { method: 'POST', body: data, headers: { Accept: 'application/json' } });
        const answer = response.headers.get('content-type')?.includes('json') ? await response.json() : null;
        if (response.ok && answer?.sessionId) {
          if (data.get('mode') === 'Together') { location.assign('/student/ai-learning/tutor?session=' + answer.sessionId); return; }
          startForm.dataset.sessionId = answer.sessionId;
          startForm.requestSubmit();
        } else explain(answer?.feedback);
      } catch { explain(); }
      button.removeAttribute('aria-busy');
    }, { capture: true });
  }

  // ---- Help, questions and practice answers ----
  const page = document.querySelector('.sa-page');
  const aiAction = /\/(explain|example|follow-up|practice|simpler|complete|ask|answer)$/;

  function loading(form, stop) {
    const spinner = document.createElement('span');
    spinner.className = 'sa-spinner';
    spinner.setAttribute('aria-hidden', 'true');
    const message = document.createElement('span');
    message.setAttribute('role', 'status');
    message.textContent = form.dataset.saWorking || page.dataset.saWorking;
    const cancel = document.createElement('a');
    cancel.href = '/student/ai-learning';
    cancel.textContent = page.dataset.saCancel;
    cancel.addEventListener('click', event => { event.preventDefault(); stop(); });
    const box = document.createElement('div');
    box.className = 'sa-loading';
    box.append(spinner, message, cancel);
    return box;
  }

  // Puts the new version of the named parts into this page and shows the newest text, or the reason why there is none.
  function update(html, form, target) {
    const fresh = new DOMParser().parseFromString(html, 'text/html');
    const ids = form.dataset.saLive.split(' ');
    if (!fresh.getElementById(ids[0])) return false;
    const status = fresh.getElementById('sa-status');
    for (const id of ids) {
      const next = fresh.getElementById(id);
      const old = document.getElementById(id);
      if (next && old) old.replaceWith(document.adoptNode(next));
    }
    const place = document.getElementById(ids[0]);
    if (status) { status.removeAttribute('id'); status.tabIndex = -1; place.append(document.adoptNode(status)); }
    const shown = status ? place.lastElementChild : document.getElementById(target) || [...place.querySelectorAll('.sl-note, .sl-turn')].at(-1);
    shown?.focus({ preventScroll: true });
    shown?.scrollIntoView({ block: 'center', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    return true;
  }

  document.addEventListener('submit', async event => {
    const form = event.target;
    if (event.defaultPrevented || form.dataset.job || !page?.contains(form) || !aiAction.test(new URL(form.action).pathname)) return;
    event.preventDefault();
    if (form.dataset.submitting) return;
    const data = new FormData(form);
    const live = form.dataset.saLive;
    const controller = new AbortController();
    let cancelled = false;
    const box = loading(form, () => {
      cancelled = true;
      controller.abort();
      if (!live) { window.stop(); location.assign('/student/ai-learning'); }
    });
    form.dataset.submitting = 'true';
    form.setAttribute('aria-busy', 'true');
    const button = form.querySelector('[type="submit"]');
    button.disabled = true;
    const host = form.matches('.sl-askbar') ? document.getElementById(live) : form;
    host.append(box);
    box.scrollIntoView({ block: 'nearest' });
    await window.OrbitLessonPosition?.pause();
    if (!live) {
      // Allow one paint before navigation, so a slow model call has visible feedback.
      requestAnimationFrame(() => setTimeout(() => { if (!cancelled) HTMLFormElement.prototype.submit.call(form); }, 30));
      return;
    }
    let done = false;
    try {
      const response = await fetch(form.action, { method: 'POST', body: data, signal: controller.signal });
      done = response.ok && update(await response.text(), form, form.dataset.saFocusOn);
      if (done && form.isConnected) form.reset();
    } catch { /* the message below says it */ }
    window.OrbitLessonPosition?.resume();
    box.remove();
    delete form.dataset.submitting;
    form.removeAttribute('aria-busy');
    button.disabled = false;
    if (done || cancelled) return;
    const problem = document.createElement('p');
    problem.className = 'o-alert warning';
    problem.setAttribute('role', 'alert');
    problem.textContent = page.dataset.saFailed;
    host.querySelector(':scope > .o-alert')?.remove();
    host.append(problem);
  });

  // Coming back with the browser's Back button must not leave a form stuck in its "working" state.
  window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    document.querySelectorAll('form[data-submitting]').forEach(form => {
      delete form.dataset.submitting;
      form.removeAttribute('aria-busy');
      form.querySelector('.sa-loading')?.remove();
      const button = form.querySelector('[type="submit"]');
      if (button) button.disabled = false;
    });
    setup?.querySelector('[aria-busy]')?.removeAttribute('aria-busy');
  });
})();
