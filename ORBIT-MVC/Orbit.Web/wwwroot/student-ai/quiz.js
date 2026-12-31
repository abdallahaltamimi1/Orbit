// This script is included only in the explicitly enabled development preview.
// The server owns verification and grading. A draft lives only in this page.
(() => {
  const root = document.querySelector('[data-sa-quiz]');
  if (!root) return;
  const find = selector => root.querySelector(selector);
  const labels = JSON.parse(find('#sq-labels').textContent);
  const text = (key, ...values) => labels[key].replace(/\{(\d+)\}/g, (_, i) => values[i]);
  const body = find('#sq-body');
  const status = find('#sq-status');
  const error = find('#sq-error');
  const create = find('#sq-create');
  const config = find('#sq-config');
  const form = config.querySelector('form');
  const tracker = document.getElementById('ai-jobs');
  const history = find('#sq-history');
  const token = form.querySelector('[name="__RequestVerificationToken"]').value;
  const date = new Intl.DateTimeFormat(document.documentElement.lang, { dateStyle: 'medium', timeStyle: 'short' });
  let quiz;
  let answers = {};
  let pending = false;
  let taking = false;
  let generating = false;
  let waitingForJob = false;
  let historyVersion = 0;

  function element(tag, content, className) {
    const node = document.createElement(tag);
    if (content != null) node.textContent = content;
    if (className) node.className = className;
    return node;
  }

  function button(label, action, primary = false) {
    const node = element('button', label, primary ? 'o-btn' : 'o-btn secondary');
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
  }

  function focus(node) {
    node.tabIndex = -1;
    node.focus({ preventScroll: true });
    node.scrollIntoView({ block: 'nearest' });
  }

  function showError(message = '') {
    error.hidden = !message;
    error.textContent = message;
    if (message) focus(error);
  }

  // A 404 is an empty state only for GET /quiz. Start and submit must never
  // treat a lost session, login redirect or empty response as a saved attempt.
  async function request(path, payload) {
    const headers = { Accept: 'application/json' };
    const options = { headers, cache: 'no-store', signal: AbortSignal.timeout(20000), redirect: 'error' };
    if (payload) {
      options.method = 'POST';
      headers.RequestVerificationToken = token;
      headers['Content-Type'] = 'application/json';
      options.body = JSON.stringify(payload);
    }
    const response = await fetch(root.dataset.saQuiz + path, options);
    if (response.status === 404 && !path) return null;
    if (response.status === 204 && path.endsWith('/start')) return;
    const data = response.headers.get('content-type')?.includes('application/json') ? await response.json() : null;
    if (!response.ok || !data || path.endsWith('/start')) {
      const fallback = { 404: 'Unavailable', 409: 'Busy', 429: 'Limit' };
      const code = data?.status || fallback[response.status];
      const failure = new Error();
      if (['Invalid', 'SourcesChanged', 'Busy', 'Limit', 'Unavailable'].includes(code)) failure.code = code;
      throw failure;
    }
    return data;
  }

  function updateActions() {
    create.hidden = !tracker || taking || pending || generating || quiz === undefined;
    body.inert = pending;
    body.setAttribute('aria-busy', String(pending));
    if (!pending) status.textContent = generating ? labels.QuizWorking : '';
  }

  async function run(message, action, fallback = 'Error') {
    if (pending) return;
    pending = true;
    showError();
    status.textContent = message;
    updateActions();
    try {
      await action();
    } catch (failure) {
      const code = failure.code || fallback;
      if (['Limit', 'Unavailable', 'SourcesChanged'].includes(code)) {
        taking = false;
        answers = {};
        quiz = code === 'Limit' ? quiz : undefined;
        body.replaceChildren();
      } else if (!body.childElementCount) {
        body.append(button(labels.Retry, loadQuiz));
      }
      if (code === 'Unknown' || code === 'Busy') {
        if (history.open) loadHistory();
        else history.open = true;
      }
      showError(labels[code]);
    } finally {
      pending = false;
      updateActions();
    }
  }

  function loadQuiz() {
    return run(labels.Loading, async () => {
      const current = await request('');
      if (current && (!['ar', 'en'].includes(current.language) || !/^[a-f0-9]{32}$/i.test(current.quizId) || !current.questions?.length ||
          current.questions.length !== current.available || current.available > current.requested ||
          !current.questions.every(q => /^[a-f0-9]{12}$/i.test(q.id) && ['mcq','tf','num'].includes(q.kind) &&
            (q.kind !== 'mcq' || (q.options.length >= 2 && q.options.length <= 4))))) throw new Error();
      if (generating) return;
      quiz = current;
      body.replaceChildren();
      create.querySelector('button span').textContent = quiz ? labels.New : labels.Generate;
      find('#sq-replace').hidden = !quiz;
      if (!quiz) {
        body.append(element('p', labels.Empty, 'sa-muted'));
        return;
      }
      body.append(element('p', text('Verified', quiz.available, quiz.requested), 'o-alert success'));
      if (quiz.attempts) body.append(element('p', text('Record', quiz.attempts, quiz.bestScore ?? '—')));
      if (quiz.attempts >= 20) body.append(element('p', labels.Limit));
      else body.append(button(quiz.attempts ? labels.Retake : labels.Start, start, true));
    });
  }

  // Share the owner-scoped tracker and its idempotency key, even across page reloads.
  form.addEventListener('submit', event => {
    if (!tracker || generating || pending || taking) { event.preventDefault(); return; }
    waitingForJob = true;
    config.close();
  });
  document.addEventListener('orbit:student-jobs', ({ detail }) => {
    if (!tracker || detail.busy) return;
    if (detail.offline) {
      if (generating) status.textContent = labels.Paused;
      return;
    }
    const job = detail.quizJob;
    const wasWaiting = generating || waitingForJob;
    waitingForJob = false;
    generating = !!job && ['Running', 'Queued'].includes(job.status);
    if (generating && !taking) body.replaceChildren();
    if (wasWaiting && !generating && !taking) {
      if (history.open) loadHistory();
      loadQuiz();
    }
    updateActions();
  });

  function start() {
    if (generating) return;
    run(labels.Starting, async () => {
      await request('/' + quiz.quizId + '/start', {});
      answers = {};
      taking = true;
      history.open = false;
      body.inert = false;
      question(0);
    });
  }

  function answerText(q, value) {
    if (value == null || value === '') return labels.Skipped;
    if (q.kind === 'mcq') return q.options[Number(value) - 1] ?? value;
    if (q.kind === 'tf') return labels[String(value)] || value;
    return value;
  }

  function prompt(q, index) {
    const heading = element('h3', (index + 1) + '. ' + q.prompt);
    heading.lang = quiz.language;
    heading.dir = quiz.language === 'ar' ? 'rtl' : 'ltr';
    return heading;
  }

  function question(index) {
    showError();
    const questions = quiz.questions;
    const q = questions[index];
    const total = questions.length;
    const count = element('p');
    count.setAttribute('role', 'status');
    const progress = element('progress');
    progress.max = total;
    const nav = element('nav', null, 'sa-links');
    nav.setAttribute('aria-label', labels.Nav);
    questions.forEach((item, i) => {
      const link = button('', () => question(i), i === index);
      if (i === index) link.setAttribute('aria-current', 'step');
      nav.append(link);
    });
    function update() {
      const summary = text('Answered', Object.keys(answers).length, total);
      count.textContent = summary;
      progress.value = Object.keys(answers).length;
      progress.setAttribute('aria-label', summary);
      questions.forEach((item, i) => {
        const answered = !!answers[item.id];
        const link = nav.children[i];
        link.textContent = String(i + 1) + (answered ? ' ✓' : '');
        link.setAttribute('aria-label', text('Question', i + 1, total) + ' · ' + (answered ? labels.Done : labels.Skipped));
      });
    }
    const heading = prompt(q, index);
    heading.id = 'sq-prompt';
    const fields = element('fieldset', null, 'sa-stack sq-fields');
    fields.setAttribute('aria-labelledby', heading.id);
    if (q.kind === 'num') {
      const input = element('input', null, 'sa-input');
      input.type = 'text';
      input.dir = 'auto';
      input.autocomplete = 'off';
      input.maxLength = 60;
      input.value = answers[q.id] || '';
      input.setAttribute('aria-labelledby', heading.id);
      const hint = element('p', labels.NumberHint, 'sa-muted');
      hint.id = 'sq-number';
      input.setAttribute('aria-describedby', hint.id);
      input.addEventListener('input', () => {
        if (input.value.trim()) answers[q.id] = input.value.trim();
        else delete answers[q.id];
        update();
      });
      fields.append(input, hint);
    } else {
      const values = q.kind === 'tf' ? ['true', 'false'] : q.options.map((_, i) => String(i + 1));
      for (const value of values) {
        const choice = element('label', null, 'sa-choice');
        const radio = element('input');
        radio.type = 'radio';
        radio.name = 'sq-answer';
        radio.value = value;
        radio.checked = answers[q.id] === value;
        radio.addEventListener('change', () => { answers[q.id] = value; update(); });
        const option = element('bdi', answerText(q, value));
        if (q.kind === 'mcq') option.lang = quiz.language;
        choice.append(radio, option);
        fields.append(choice);
      }
    }
    const actions = element('div', null, 'sa-links');
    if (index > 0) actions.append(button(labels.Previous, () => question(index - 1)));
    if (index < total - 1) actions.append(button(labels.Next, () => question(index + 1), true));
    actions.append(button(labels.Review, review, index === total - 1));
    update();
    body.replaceChildren(count, progress, nav, element('p', text('Question', index + 1, total) + ' · ' + labels[q.kind], 'sa-muted'), heading, fields, actions);
    focus(heading);
  }

  function review() {
    const heading = element('h3', labels.Review);
    body.replaceChildren(heading, element('p', text('Answered', Object.keys(answers).length, quiz.available)));
    if (Object.keys(answers).length < quiz.available) body.append(element('p', labels.Missing, 'o-alert warning'));
    quiz.questions.forEach((q, i) => {
      const row = element('div', null, 'sq-row');
      const label = element('div');
      label.append(prompt(q, i), element('bdi', answerText(q, answers[q.id])));
      row.append(label, button(labels.Change + ' ' + (i + 1), () => question(i)));
      body.append(row);
    });
    body.append(button(labels.Submit, submit, true));
    focus(heading);
  }

  function submit() {
    run(labels.Submitting, async () => {
      const result = await request('/' + quiz.quizId + '/submit', { answers });
      if (result.quizId !== quiz.quizId || !result.attemptId || result.questions?.length !== quiz.available ||
          result.total !== quiz.available || !Number.isInteger(result.score)) throw new Error();
      answers = {};
      taking = false;
      body.inert = false;
      results(result);
      if (history.open) loadHistory();
      else history.open = true;
    }, 'Unknown');
  }

  function fact(container, label, value) {
    if (!value) return;
    const line = element('p');
    line.append(element('strong', label + ' · '), element('bdi', value));
    container.append(line);
  }

  // Only a submit response can reach this renderer. Never infer a grade from the draft.
  function results(result) {
    const heading = element('h3', labels.Score + ' · ', 'sa-progress-number');
    const score = element('bdi', result.score + ' / ' + result.total);
    score.dir = 'ltr';
    heading.append(score);
    body.replaceChildren(heading, element('p', text('Attempt', result.quizNumber, result.attemptNumber)));
    if (result.canRetake) body.append(button(labels.Retake, start, true));
    else body.append(element('p', labels.Limit));
    result.questions.forEach((q, i) => {
      const card = element('article', null, 'sa-practice-item');
      card.append(prompt(q, i), element('strong', q.correct ? labels.Correct : labels.Incorrect,
        q.correct ? 'sa-correct' : 'sq-wrong'));
      fact(card, labels.Given, answerText(q, q.given));
      fact(card, labels.Key, answerText(q, q.correctAnswer));
      fact(card, labels.Correction, q.corrected);
      fact(card, labels.Relation, q.relation);
      fact(card, labels.Explanation, q.explanation);
      const source = q.evidence;
      if (source) {
        const evidence = element('div', null, 'sq-source');
        const pages = source.pageEnd > source.pageStart ? source.pageStart + '–' + source.pageEnd : source.pageStart;
        fact(evidence, labels.Evidence, source.sourceTitle);
        evidence.append(element('small', text('Pages', source.version, '\u2066' + pages + '\u2069')));
        function arabic(value) {
          const quote = element('blockquote', value);
          quote.lang = 'ar';
          quote.dir = 'rtl';
          return quote;
        }
        if (source.quote) evidence.append(arabic(source.quote));
        if (source.passage && source.passage !== source.quote) {
          const details = element('details', null, 'sa-citations');
          details.append(element('summary', labels.Passage), arabic(source.passage));
          evidence.append(details);
        }
        card.append(evidence);
      }
      body.append(card);
    });
    focus(heading);
  }

  async function loadHistory() {
    const version = ++historyVersion;
    const list = find('[data-history]');
    list.replaceChildren(element('p', labels.LoadHistory));
    list.setAttribute('aria-busy', 'true');
    try {
      const attempts = await request('/attempts');
      if (version !== historyVersion) return;
      if (!Array.isArray(attempts)) throw new Error();
      list.replaceChildren();
      if (!attempts.length) list.append(element('p', labels.NoHistory, 'sa-muted'));
      let shown = 0;
      function more() {
        const entries = attempts.slice(shown, shown + 10);
        const rows = entries.map(item => {
          const row = element('div', null, 'sq-row');
          const label = element('div', text('Attempt', item.quizNumber, item.attemptNumber));
          label.append(element('div', date.format(new Date(item.submittedAt)), 'sa-muted'));
          const score = element('bdi', item.score + ' / ' + item.total);
          score.dir = 'ltr';
          row.append(label, score);
          return row;
        });
        list.append(...rows);
        if (shown) focus(rows[0]);
        shown += rows.length;
        if (shown < attempts.length) {
          const next = button(labels.More, () => { next.remove(); more(); });
          list.append(next);
        }
      }
      more();
    } catch {
      if (version === historyVersion) list.replaceChildren(element('p', labels.HistoryError, 'o-alert warning'));
    } finally {
      if (version === historyVersion) {
        list.removeAttribute('aria-busy');
        list.prepend(button(labels.Refresh, loadHistory));
      }
    }
  }

  history.addEventListener('toggle', () => { if (history.open) loadHistory(); });
  if (location.hash === '#sq-history') {
    history.open = true;
    focus(history.querySelector('summary'));
  }
  if (tracker) loadQuiz();
  else showError(labels.Unavailable);
})();
