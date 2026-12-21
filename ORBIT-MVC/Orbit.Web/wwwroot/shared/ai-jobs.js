// One owner-scoped tracker for the planner, studio and personal lessons.
// Only the server knows the job's progress, available actions and result URL.
(() => {
  const panel = document.getElementById('ai-jobs');
  if (!panel) return;
  const text = JSON.parse(document.getElementById('ai-job-labels').textContent);
  const announce = document.getElementById('ai-job-announcement');
  const heading = panel.querySelector('strong');
  const current = panel.querySelector('[data-current]');
  const recent = panel.querySelector('[data-recent]');
  const history = panel.querySelector('details');
  const dismiss = panel.querySelector('[data-dismiss]');
  const alert = panel.querySelector('[role="alert"]');
  const token = panel.querySelector('[name="__RequestVerificationToken"]').value;
  const onLessons = document.body.matches('.teacher-lessons, .teacher-ai, .student-ai');
  const completed = element('button', 'o-btn aj-notice', '');
  completed.type = 'button';
  completed.hidden = true;
  panel.after(completed);
  completed.addEventListener('click', () => {
    heading.focus();
    panel.scrollIntoView({ block: 'nearest' });
    completed.hidden = true;
  });
  new IntersectionObserver(entries => {
    if (entries[0].isIntersecting) completed.hidden = true;
  }).observe(panel);

  const prefix = 'orbit.jobs.' + panel.dataset.owner + '.';
  const videoKind = kind => kind === 'TeacherLessonVideo' || kind === 'StudentLessonVideo';
  const jobName = job => videoKind(job.kind) ? text['Video' + job.kind] : text[job.kind];
  const studio = document.querySelector('[data-video-studio]');
  if (studio) studio.querySelector('[data-vs-activity]').append(panel);
  const active = job => job.status === 'Queued' || job.status === 'Running';
  const time = new Intl.DateTimeFormat(document.documentElement.lang, { dateStyle: 'short', timeStyle: 'medium' });
  let jobs = [], busy = false, timer, revision = 0, delay = 1500;
  let notice = '', offline = false;

  // Storage can be unavailable in private windows. The API still restores the job list.
  const memory = new Map();
  function remember(key, value) {
    memory.set(key, value);
    try {
      if (value) localStorage.setItem(prefix + key, value);
      else localStorage.removeItem(prefix + key);
    } catch { /* use the in-page copy */ }
  }
  function read(key) {
    try { return localStorage.getItem(prefix + key); }
    catch { return memory.get(key); }
  }

  function reason(code, video = false) {
    if (video) {
      if (code === 'NarrationUnavailable') return text.VideoNoVoice;
      if (code === 'InvalidCurriculum') return text.VideoInvalid;
      if (text['Video' + code]) return text['Video' + code];
      if (!['Limit', 'NotFound', 'AccessChanged', 'SourcesChanged', 'AlreadyRunning', 'NotRetryable', 'KeyReused'].includes(code))
        return text.VideoRetryLater;
    }
    switch (code) {
      case 'SourcesChanged': return text.SourcesChanged;
      case 'NotFound': case 'AccessChanged': return text.Unavailable;
      case 'AlreadyRunning': case 'NotRetryable': case 'KeyReused': return text.Changed;
      case 'Invalid': case 'TemplateMissing': case 'QuotaClosed': case 'Limit': return text[code];
      default: return Object.hasOwn(text, code) ? text[code] : text.Temporary;
    }
  }

  async function request(url, body, key) {
    const headers = { Accept: 'application/json' };
    if (body != null) headers.RequestVerificationToken = token;
    if (key) {
      headers['Idempotency-Key'] = key;
      headers['Content-Type'] = 'application/json';
    }
    const response = await fetch(url, {
      method: body == null ? 'GET' : 'POST', headers, body, cache: 'no-store',
      signal: AbortSignal.timeout(20000)
    });
    const data = response.headers.get('content-type')?.includes('application/json') ? await response.json() : null;
    if (!response.ok || !data) {
      const code = data?.status || ({ 400: 'Invalid', 404: 'NotFound', 429: 'Limit' })[response.status];
      const error = new Error(response.redirected ? text.Unavailable : reason(code, !!studio));
      error.localized = true;
      throw error;
    }
    return data;
  }

  function label(job) {
    if (job.kind === 'StudentQuiz') {
      if (job.status === 'Completed') return job.outcome === 'QuizReady' ? text.QuizSaved : text.Unavailable;
      if (job.status === 'Failed') return text.QuizFailed;
      if (job.status === 'Running' && job.canCancel) return text.QuizWorking;
    }
    if (active(job) && !job.canCancel) return text.Cancelling;
    if (videoKind(job.kind)) {
      if (job.status === 'Failed') return text.VideoFailed;
      if (job.status === 'Running' && text['Video' + job.stage]) return text['Video' + job.stage];
    }
    if (job.status === 'Running' && job.stage === 'Starting') return text.Starting;
    if (job.status === 'Completed' && job.outcome === 'LessonFallback') return text.LessonFallback;
    return text[job.status];
  }

  function element(tag, className, content) {
    const node = document.createElement(tag);
    node.className = className;
    node.textContent = content;
    return node;
  }

  function jobRow(job) {
    const video = videoKind(job.kind);
    const row = element('div', 'aj-row', '');
    row.dataset.id = job.id;
    row.dataset.status = job.status;
    const info = element('div', 'aj-info', '');
    const quiz = job.kind === 'StudentQuiz';
    // Student generation reports stage markers, not a measured percentage of work.
    const measured = !job.kind.startsWith('Student') && Number.isFinite(job.progress) && job.progress >= 0 && job.progress <= 100;
    const status = label(job) + (active(job) && measured ? ' · ' + job.progress + '%' : '');
    info.append(element('b', '', jobName(job) + ' · ' + status));
    const attempt = text.Attempt.replace('{0}', job.attempt).replace('{1}', job.maxAttempts);
    info.append(element('span', 'aj-meta', time.format(new Date(job.createdAt)) + (job.attempt ? ' · ' + attempt : '')));
    if (active(job)) {
      const bar = document.createElement('progress');
      bar.max = 100;
      if (measured) bar.value = job.progress;
      bar.setAttribute('aria-label', jobName(job));
      const hint = job.canCancel ? 'Background' : 'Pending';
      info.append(bar, element('span', '', quiz ? text.QuizBackground : text[video ? 'Video' + hint : hint]));
    }
    if (job.status === 'Failed') info.append(element('span', '', reason(job.errorCode, video)));
    if (job.canRetry) info.append(element('span', 'aj-meta', quiz ? text.QuizCost : video ? text.VideoCost : panel.dataset.price));
    row.append(info);
    if (job.canCancel || job.canRetry) {
      const button = element('button', 'o-btn secondary', job.canCancel ? text.Cancel : text.Retry);
      button.type = 'button';
      button.dataset.action = job.canCancel ? 'cancel' : 'retry';
      row.append(button);
    } else if (job.resultUrl && job.status === 'Completed' && (!quiz || job.outcome === 'QuizReady')) {
      const link = element('a', 'o-btn', video ? text.VideoPlay : text.Open);
      const home = job.kind === 'TeacherLessonVideo' ? '/teacher/ai-studio' : '/student/ai-learning';
      link.href = video ? home + '?studio=video&watch=' + job.id : job.resultUrl;
      row.append(link);
    }
    return row;
  }

  // Reuse unchanged rows so polling never interrupts keyboard users or closes the history.
  function updateRows(container, rows) {
    const existing = new Map(Array.from(container.children, row => [row.dataset.id, row]));
    rows.forEach((job, index) => {
      const previous = existing.get(job.id);
      const signature = JSON.stringify(job);
      let row = previous;
      if (previous?.signature !== signature) {
        row = jobRow(job);
        row.signature = signature;
        const focused = previous?.contains(document.activeElement);
        previous?.replaceWith(row);
        if (focused) (row.querySelector('button,a') || heading).focus({ preventScroll: true });
      }
      if (container.children[index] !== row) container.insertBefore(row, container.children[index] || null);
      existing.delete(job.id);
    });
    existing.forEach(row => row.remove());
  }

  function render() {
    const visible = [], past = [];
    for (const job of jobs) {
      if (active(job)) remember('watch.' + job.id, '1');
      if (studio && videoKind(job.kind) && job.status === 'Completed') {
        remember('watch.' + job.id, null);
        continue;
      }
      if (active(job) || read('watch.' + job.id)) visible.push(job);
      else if (!studio || (videoKind(job.kind) && job.canRetry)) past.push(job);
    }
    const message = notice || (offline && (onLessons || visible.length) ? text.Offline : '');
    const showHistory = onLessons && past.length > 0;
    panel.hidden = !visible.length && !showHistory && !message;
    panel.classList.toggle('aj-compact', !visible.length && !message);
    dismiss.hidden = !notice && !visible.some(job => !active(job));
    history.hidden = !showHistory;
    if (alert.textContent !== message) alert.textContent = message;
    updateRows(current, visible);
    updateRows(recent, showHistory ? past : []);
    if (!visible.some(job => !active(job))) completed.hidden = true;
    if (studio) {
      const videos = jobs.filter(job => job.kind === studio.dataset.kind);
      studio.dispatchEvent(new CustomEvent('orbit:videos', { detail: { videos, offline, busy } }));
    }
    if (document.querySelector('[data-sa-videos], [data-sa-quiz]')) {
      // Only share the current lesson's quiz job. The tracker also works when browser storage is blocked.
      const session = document.querySelector('[data-sa-quiz] [data-session-id]')?.dataset.sessionId;
      const quizJob = session && jobs.find(job => job.kind === 'StudentQuiz' && read('source.' + job.id) === session);
      const videos = jobs.filter(job => job.kind === 'StudentLessonVideo' && job.status === 'Completed' && job.resultUrl);
      document.dispatchEvent(new CustomEvent('orbit:student-jobs', { detail: { quizJob, videoCount: videos.length, offline, busy } }));
    }
    const summary = visible.map(job => jobName(job) + ' · ' + label(job)).join(' / ');
    if (announce.textContent !== summary) announce.textContent = summary;
  }

  function schedule() {
    clearTimeout(timer);
    if (!document.hidden && (offline || jobs.some(active))) timer = setTimeout(refresh, delay);
  }

  async function refresh() {
    if (busy || document.hidden) return;
    const version = ++revision;
    try {
      const list = await request('/ai/jobs');
      if (version !== revision) return;
      // The live region announces all transitions. Also surface an off-screen completion
      // without stealing focus or forcing the user away from their current work.
      const finished = list.find(job => !active(job) && jobs.some(old => old.id === job.id && active(old)));
      if (finished && panel.getBoundingClientRect().bottom < 0) {
        completed.textContent = jobName(finished) + ' · ' + label(finished);
        completed.hidden = false;
      }
      jobs = list.filter(job => {
        if (job.kind === 'StudentQuiz') return !!text.StudentQuiz;
        return !videoKind(job.kind) || panel.dataset.video === 'true';
      });
      offline = false;
      delay = 1500;
    } catch {
      if (version !== revision) return;
      offline = true;
      delay = Math.min(delay * 2, 30000);
    }
    render();
    schedule();
  }

  // Store an opaque request key against a digest, never form data. Preserve it across
  // navigation and lost responses until the server confirms a terminal state.
  async function submit(form) {
    const data = new FormData(form);
    const kind = form.dataset.job;
    if (form.dataset.readable === 'false') {
      notice = text.SourcesChanged;
      return;
    }
    let input;
    if (form.dataset.jobInput) input = await request(form.dataset.jobInput, data);
    if (videoKind(kind)) {
      const field = kind === 'TeacherLessonVideo' ? 'draftId' : 'sessionId';
      input = { [field]: data.get('lesson') };
    } else if (kind === 'StudentQuiz' && text.StudentQuiz) {
      input = { sessionId: form.dataset.sessionId };
    } else if (kind === 'StudentLesson') {
      input = { sessionId: input?.sessionId || form.dataset.sessionId, length: data.get('length') };
    } else if (form.dataset.preparation) {
      input = JSON.parse(form.dataset.preparation);
    } else if (!input) {
      input = { durationMinutes: Number(data.get('DurationMinutes')) };
      for (const name of ['NodeId', 'Topic', 'Language', 'Workflow', 'Format', 'Strategy']) input[name] = data.get(name);
    }
    const body = JSON.stringify({ kind, input });
    const hash = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(body));
    const slot = 'submit.' + btoa(String.fromCharCode(...new Uint8Array(hash)));
    const [previous, id, submitted] = (read(slot) || '').split(':');
    const existing = jobs.find(job => job.id === id);
    if (existing && active(existing)) return existing;
    const recentRequest = Date.now() - Number(submitted) < 24 * 60 * 60 * 1000;
    const key = previous && !existing && recentRequest ? previous : crypto.randomUUID();
    remember(slot, key + '::' + Date.now());
    const job = await request('/ai/jobs', body, key);
    remember(slot, key + ':' + job.id + ':' + Date.now());
    // The API deliberately omits job inputs. Keep only the source ID, never the title or lesson text.
    if (videoKind(kind)) remember('source.' + job.id, data.get('lesson'));
    if (kind === 'StudentQuiz') remember('source.' + job.id, input.sessionId);
    return job;
  }

  async function run(action, form) {
    if (busy) return;
    busy = true;
    ++revision;
    clearTimeout(timer);
    form?.setAttribute('aria-busy', 'true');
    panel.setAttribute('aria-busy', 'true');
    notice = text.Sending;
    render();
    heading.focus();
    panel.scrollIntoView({ block: 'nearest' });
    try {
      const job = await action();
      if (job) {
        notice = '';
        remember('watch.' + job.id, '1');
        jobs = [job, ...jobs.filter(item => item.id !== job.id)];
      }
    } catch (error) {
      notice = error.localized ? error.message : text.Network;
    } finally {
      form?.removeAttribute('aria-busy');
      panel.removeAttribute('aria-busy');
      busy = false;
      render();
      refresh();
    }
  }

  document.querySelectorAll('form[data-job]').forEach((form, index) => {
    if (videoKind(form.dataset.job) || form.dataset.job === 'StudentQuiz') return;
    const hint = element('p', 'aj-price', panel.dataset.price);
    hint.id = 'aj-price-' + index;
    const button = form.querySelector('[data-sa-generate]') || form.querySelector('[type="submit"]');
    if (button) {
      button.setAttribute('aria-describedby', hint.id);
      if (button.hasAttribute('data-sa-generate')) form.querySelector('.sa-setup').append(hint);
      else button.after(hint);
    }
  });
  // Page-specific validation runs on the form first. Non-lesson AI actions keep their own handlers.
  document.addEventListener('submit', event => {
    const form = event.target;
    if (!form.dataset.job || event.defaultPrevented) return;
    event.preventDefault();
    if (form.dataset.job === 'StudentQuiz' && (!text.StudentQuiz || busy)) return;
    if (form.hasAttribute('data-video-form') && form.querySelector('[type=submit]').disabled) return;
    run(() => submit(form), form);
  });
  panel.addEventListener('click', event => {
    const link = event.target.closest('[data-id] a');
    if (link) remember('watch.' + link.closest('[data-id]').dataset.id, null);
    const button = event.target.closest('[data-action]');
    if (button) run(() => request('/ai/jobs/' + button.closest('[data-id]').dataset.id + '/' + button.dataset.action, ''));
  });
  dismiss.addEventListener('click', () => {
    notice = '';
    for (const job of jobs) if (!active(job)) remember('watch.' + job.id, null);
    render();
    if (!panel.hidden) (current.children.length ? heading : history.querySelector('summary')).focus();
    else document.querySelector('main a, main button')?.focus({ preventScroll: true });
  });
  window.addEventListener('pageshow', refresh);
  window.addEventListener('online', refresh);
  document.addEventListener('visibilitychange', refresh);
  window.addEventListener('storage', event => {
    if (event.key?.startsWith(prefix + 'submit.') || event.key?.startsWith(prefix + 'watch.')) refresh();
  });
})();
