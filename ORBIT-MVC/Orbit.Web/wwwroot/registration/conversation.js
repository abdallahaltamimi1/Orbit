// The registration as a conversation with the ORBIT robot (shared/orbit-ai-guide, contract 1.1).
//   talk   three short questions: who, name, one more that depends on the role
//   paper  the real form. Everything that was said is already written in it.
// The form, its rules and the server stay as they are: unified.js checks the fields, this file only fills some of them
// and lets the robot react. No animation holds anybody up: the next field can always be used at once.
(() => {
  'use strict';
  const page = document.querySelector('.signup'), stage = page?.querySelector('.join-stage');
  if (!stage) return;
  const find = (selector, root = page) => root.querySelector(selector), all = (selector, root = page) => [...root.querySelectorAll(selector)];
  const still = matchMedia('(prefers-reduced-motion: reduce)'), mouse = matchMedia('(hover: hover)');
  const words = JSON.parse(document.getElementById('join-words').textContent);
  const storage = {
    take(key) { try { const value = JSON.parse(sessionStorage.getItem(key)); sessionStorage.removeItem(key); return value; } catch { return null; } },
    keep(key, value) { try { sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* without storage it only forgets */ } }
  };
  const KEEP = 'orbit.join.language', DONE = 'orbit.join.done';

  /* ---------- the robot ---------- */
  const box = find('.join-robot'), mount = find('#registration-guide'), toText = document.dir === 'rtl' ? 'left' : 'right', away = document.dir === 'rtl' ? 'right' : 'left';
  let guide = null, turn = 0, arrived = null;
  if (window.OrbitAiGuide) {
    guide = window.OrbitAiGuide.mount(mount, { size: box.offsetHeight, stage: 'wide', side: toText, messagePlace: 'none', enter: true });
    arrived = new Promise(resolve => mount.addEventListener('orbit-ai-guide:complete', resolve, { once: true }));
    new ResizeObserver(() => guide.setSize(box.offsetHeight)).observe(box);
    addEventListener('pagehide', event => { if (!event.persisted) guide.destroy(); });
  }
  /** One reaction: a gesture, then calm attention. A newer reaction replaces it. */
  async function act(gesture, { look = 'visitor', object, rest = 'idle' } = {}) {
    if (!guide) return;
    const mine = ++turn;
    if (object !== undefined) guide.present(object);
    guide.lookAt(look);
    await arrived;                             // first it comes in, then it does something
    if (mine !== turn) return;
    if (OrbitAiGuide.durations[gesture]) await guide.play(gesture);
    else { guide.play(gesture, { target: look }); await new Promise(resolve => setTimeout(resolve, 2300)); }
    if (mine === turn) guide.play(rest);
  }
  const progress = value => stage.style.setProperty('--way', value);

  /* ---------- words ---------- */
  /** "Abd Allah" and "Abu Bakr" belong together, so the first name is not always the first word. */
  const PREFIX = /^(عبد|أبو|ابو|أم|ام|ابن|بنت|abd|abdul|abu|abo|umm|dr\.?|د\.?|mr\.?|ms\.?|mrs\.?)$/i;
  function firstName(name) {
    const parts = name.trim().split(/\s+/);
    return PREFIX.test(parts[0]) && parts[1] ? parts[0] + ' ' + parts[1] : parts[0];
  }
  const shortName = () => said.role === 'School' ? said.name.trim() : firstName(said.name);
  // The two marks keep an English name in an Arabic sentence in order, and the other way round.
  const fill = text => text.replace('{name}', '\u2068' + shortName() + '\u2069');
  /** Writes a sentence word by word, as it is spoken. */
  function write(element, text, start = 0) {
    const parts = text.split(/\s+/);
    element.replaceChildren(...parts.flatMap((part, i) => {
      const span = document.createElement('span');
      span.textContent = part; span.style.setProperty('--n', start + i);
      return i ? [' ', span] : [span];
    }));
    return start + parts.length;
  }
  const say = find('.join-say'), spoken = find('[data-spoken]');
  /** Words next to the robot while somebody fills in the form. Only important ones are read aloud: a hint for every field would be too much. */
  function speak(text, aloud = false) {
    say.hidden = !text;
    if (!text) return;
    const line = say.firstElementChild, copy = line.cloneNode();
    write(copy, text); line.replaceWith(copy);
    if (aloud) spoken.textContent = text;
  }

  /* ---------- the last page ---------- */
  const done = find('[data-complete]');
  if (done) {
    const last = storage.take(DONE) ?? {}, school = done.dataset.complete === 'School', title = find('h1', done);
    if (last.name && !school) write(title, words['Done.Student'].replace('{name}', '\u2068' + last.name + '\u2069'));
    progress(100);
    stage.classList.add('is-done');
    (async () => {
      await act('celebrate');
      act('speaking', { object: school ? 'school' : last.object ?? (done.dataset.complete === 'Teacher' ? 'board' : 'book') });
    })();
    return;
  }

  /* ---------- what was said ---------- */
  const talk = find('.join-talk'), paper = find('.join-paper'), form = find('#registration-form'), fields = form.elements;
  const rail = find('.join-rail'), line = find('[data-line]'), ask = find('[data-ask]'), nameForm = find('.join-name-form'), nameInput = find('#join-name'), nameError = find('#join-name-error');
  const fact = find('.join-fact'), go = find('[data-go]'), language = find('[data-language]'), floorName = find('.join-floor-name span');
  const BEATS = ['who', 'name', 'about'];
  const said = { role: null, name: '', topic: null, subject: null, kind: null };
  let beat = 'who';

  const button = {
    role: () => find(`[data-choice="${said.role}"]`), topic: () => find(`[data-topic="${said.topic}"]`),
    subject: () => find(`[data-subject="${said.subject}"]`), kind: () => find(`[data-kind="${said.kind}"]`)
  };
  const objectNow = () => (button.topic() ?? button.subject() ?? button.role())?.dataset.object ?? null;
  const roleSuffix = () => said.role ?? 'Student';

  /** The visitor's name lies on the floor in front of the robot, like light. */
  function showName(text) {
    floorName.textContent = text.length > 26 ? text.slice(0, 25) + '…' : text;
    floorName.parentElement.style.setProperty('--long', Math.max(7, floorName.textContent.length));
  }
  function drawRail() {
    const answers = [];
    if (said.role && beat !== 'who') answers.push(['who', button.role().textContent.trim()]);
    if (said.name && beat === 'about') answers.push(['name', said.name]);
    rail.hidden = !answers.length;
    rail.replaceChildren(...answers.map(([target, text]) => {
      const item = document.createElement('button');
      item.type = 'button'; item.dataset.to = target; item.textContent = text; item.dir = 'auto';
      item.setAttribute('aria-label', words.Change.replace('{name}', text));
      item.addEventListener('click', () => show(target));
      return item;
    }));
  }

  /* ---------- the questions ---------- */
  const remember = name => history.pushState({ join: name }, '');
  function setLanguage() {
    const url = new URL(language.href);
    url.searchParams.set('returnUrl', talk.hidden ? '/account/register?role=' + fields.Role.value : '/account/register');
    language.href = url.href;
  }
  /** The robot, its size and the whole room change with one attribute. The robot walks there instead of jumping. */
  function move(phase) {
    if (page.dataset.phase === phase) return;
    const from = box.getBoundingClientRect();
    page.dataset.phase = phase;
    const to = box.getBoundingClientRect();
    if (still.matches || !from.height) return;
    box.getAnimations().forEach(animation => animation.cancel());
    box.animate([{ transform: `translate(${from.left + from.width / 2 - to.left - to.width / 2}px, ${from.bottom - to.bottom}px) scale(${from.height / to.height})` }, { transform: 'none' }], { duration: 760, easing: 'cubic-bezier(.45, .05, .15, 1)' });
  }
  function show(name, { push = true, focus = true } = {}) {
    beat = name;
    stopShowing();
    if (push) remember(name);
    if (!paper.hidden) learnFromForm();
    paper.hidden = true; talk.hidden = false; say.hidden = true;
    page.dataset.beat = name;
    move('talk');
    for (const part of all('[data-beat]', talk)) part.hidden = part.dataset.beat !== name;
    const role = roleSuffix(), kind = role === 'School' ? 'School' : 'Person';
    const next = write(line, name === 'who' ? words['Who.Line'] : name === 'name' ? words['Name.Line' + role] : fill(words['About.Line' + role]));
    write(ask, name === 'who' ? words['Who.Ask'] : name === 'name' ? words['Name.Ask' + kind] : words['About.Ask' + role], next);
    drawRail(); setLanguage(); showName(said.name ? shortName() : '');
    scrollTo(0, 0);

    if (name === 'who') { progress(4); act('welcome', { object: null }); }
    if (name === 'name') {
      progress(32);
      nameInput.value = said.name; nameInput.autocomplete = kind === 'School' ? 'organization' : 'name';
      find('[data-name-label]').textContent = kind === 'School' ? fields.Name.closest('.signup-field').querySelector('[data-school]').textContent : fields.Name.closest('.signup-field').querySelector('[data-person]').textContent;
      find('[data-name-done]').textContent = words['Name.Done' + kind];
      setError('');
      act('speaking', { object: button.role().dataset.object, look: 'visitor', rest: 'listening' });
    }
    if (name === 'about') {
      progress(56);
      for (const group of all('[data-for]')) group.hidden = group.dataset.for !== role;
      find('[data-private]').hidden = role !== 'Student';
      marked(); answerAbout(false);
      act(role === 'School' ? 'speaking' : 'wave', { object: objectNow() });
    }
    if (focus) (name === 'name' ? nameInput : find('#join-line')).focus({ preventScroll: true });
  }
  function marked() {
    for (const item of all('[data-topic],[data-kind]')) item.setAttribute('aria-pressed', String(item === button.topic() || item === button.kind()));
  }
  /** The third question: the chosen instrument is explained, and one button leads on. */
  function answerAbout(fresh = true) {
    const key = said.role === 'School' ? said.kind : said.role === 'Student' ? said.topic : null;
    if (key) write(fact, words['Fact.' + key]); else fact.replaceChildren();
    go.hidden = said.role === 'Teacher' && !said.subject;
    go.firstElementChild.textContent = said.role === 'School' ? (said.kind ? words['About.Ready'] : words['About.Pass']) : key || said.subject ? words['About.Go'] : words['About.Pass'];
    go.classList.toggle('secondary', !key && !said.subject);
    if (fresh) progress(66);
  }

  for (const item of all('[data-choice]')) item.addEventListener('click', () => {
    if (said.role !== item.dataset.choice) Object.assign(said, { role: item.dataset.choice, topic: null, subject: null, kind: null, name: (said.role === 'School') === (item.dataset.choice === 'School') ? said.name : '' });
    show('name');
  });
  const letters = text => (text.match(/\p{L}/gu) || []).length;
  function setError(message) {
    nameError.textContent = message;
    nameInput.classList.toggle('input-validation-error', !!message);
    nameInput.toggleAttribute('aria-invalid', !!message);
    if (message) nameInput.setAttribute('aria-invalid', 'true');
  }
  nameInput.addEventListener('input', () => {
    said.name = nameInput.value; setError('');
    showName(nameInput.value.trim() ? shortName() : '');
    guide?.lookAt(nameInput);
  });
  nameForm.addEventListener('submit', event => {
    event.preventDefault();
    const text = nameInput.value.trim(), school = said.role === 'School';
    // The same rule as in unified.js and on the server, so the form never has to ask for the name again.
    const fine = school ? letters(text) >= 2 : /^[\p{L}\p{M}][\p{L}\p{M} .'’\-]+$/u.test(text) && letters(text) >= 2;
    if (!fine) {
      setError(!text ? form.dataset.required : school ? form.dataset.text : form.dataset.nameInvalid);
      nameInput.focus();
      return void act('pointing', { look: nameInput, rest: 'listening' });
    }
    said.name = text;
    show('about');
  });
  for (const item of all('[data-topic]')) item.addEventListener('click', () => { said.topic = item.dataset.topic; marked(); answerAbout(); act('speaking', { object: item.dataset.object }); });
  for (const item of all('[data-kind]')) item.addEventListener('click', () => { said.kind = item.dataset.kind; marked(); answerAbout(); act('speaking', { object: 'school' }); });
  for (const item of all('[data-subject]')) item.addEventListener('click', () => { said.subject = item.dataset.subject; toForm(); });
  go.addEventListener('click', () => toForm());
  find('[data-skip]').addEventListener('click', () => toForm({ skipped: true }));

  /* ---------- the robot shows what an answer is about ---------- */
  let preview = 0, showing = 0;
  function look(item) {
    stopShowing(); clearTimeout(preview);
    preview = setTimeout(() => { turn++; guide?.play('idle'); guide?.present(item.dataset.object); guide?.lookAt(item); }, 90);
  }
  function lookBack() { clearTimeout(preview); preview = setTimeout(() => { if (!talk.hidden) { guide?.present(beat === 'who' ? null : objectNow()); guide?.lookAt('visitor'); } }, 260); }
  for (const item of all('.join-talk [data-object]')) {
    item.addEventListener('pointerenter', event => { if (event.pointerType === 'mouse') look(item); });
    item.addEventListener('pointerleave', lookBack);
    item.addEventListener('focus', () => { if (item.matches(':focus-visible')) look(item); });
  }
  /** Nobody answers yet? Then it shows the three worlds once, one after the other. */
  function startShowing() {
    let index = 0;
    const next = () => {
      if (talk.hidden || beat !== 'who') return;
      const items = all('[data-choice]');
      items.forEach((item, i) => item.toggleAttribute('data-shown', i === index));
      if (index >= items.length) return void guide?.present(null);
      turn++; guide?.play('speaking'); guide?.present(items[index].dataset.object); guide?.lookAt(items[index]);
      index++; showing = setTimeout(next, 2900);
    };
    showing = setTimeout(next, 6500);
  }
  function stopShowing() { clearTimeout(showing); all('[data-shown]').forEach(item => item.removeAttribute('data-shown')); }
  let moved = 0;
  if (mouse.matches) page.addEventListener('pointermove', ({ clientX: x, clientY: y, timeStamp, target }) => {
    if (!guide || timeStamp - moved < 130 || guide.state !== 'idle' || talk.hidden || target.closest('[data-object]')) return;
    moved = timeStamp; guide.lookAt({ x, y });
  }, { passive: true });

  /* ---------- from the conversation to the form ---------- */
  function setField(field, value) {
    if (!value || field.value === value) return;
    field.value = value;
    field.dispatchEvent(new Event('input', { bubbles: true }));
    if (field.matches('select')) field.dispatchEvent(new Event('change', { bubbles: true }));
  }
  function setRole(role) {
    const radio = find(`[name=Role][value="${role}"]`, form);
    if (!radio.checked) { radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); }
  }
  /** Somebody may have changed something in the form before going back to the conversation. */
  function learnFromForm() {
    const role = fields.Role.value;
    if (said.role !== role) Object.assign(said, { role, topic: null });
    said.name = fields.Name.value.trim();
    said.subject = role === 'Teacher' ? fields.SubjectId.value || null : null;
    said.kind = role === 'School' ? fields.SchoolType.value || null : null;
  }
  function heading() {
    const school = fields.Role.value === 'School';
    for (const title of all('.join-heading h1')) title.hidden = title.hasAttribute('data-school') !== school;
    return find('.join-heading h1:not([hidden])');
  }
  /** What was said flies to its place in the form. The fields are already filled: this is only for the eye. */
  function fly(from, field) {
    if (!from || still.matches || !field.offsetParent) return;
    const to = field.getBoundingClientRect(), text = field.matches('select') ? field.selectedOptions[0].textContent : field.value;
    const letter = document.createElement('span');
    letter.className = 'join-flying'; letter.setAttribute('aria-hidden', 'true'); letter.textContent = text;
    Object.assign(letter.style, { top: to.top + 'px', height: to.height + 'px', [document.dir === 'rtl' ? 'right' : 'left']: (document.dir === 'rtl' ? document.documentElement.clientWidth - to.right : to.left) + 'px' });
    page.append(letter);
    const own = letter.getBoundingClientRect();
    field.classList.add('is-landing');
    letter.animate([{ transform: `translate(${from.left - own.left}px, ${from.top - own.top}px) scale(1.25)`, opacity: .9 }, { transform: 'none', opacity: 1 }], { duration: 720, easing: 'cubic-bezier(.4, .05, .15, 1)' })
      .finished.catch(() => {}).finally(() => { letter.remove(); field.classList.remove('is-landing'); });
  }
  function toForm({ skipped = false, push = true, words: text = null, focus = true } = {}) {
    stopShowing(); clearTimeout(preview);
    if (push) remember('form');
    const place = element => element?.getClientRects().length ? element.getBoundingClientRect() : null;
    const starts = { name: place(find('[data-to=name]')) ?? place(nameInput), subject: place(button.subject()), kind: place(button.kind()) };
    const role = said.role ?? fields.Role.value;
    setRole(role);
    setField(fields.Name, said.name.trim());
    if (role === 'Teacher') setField(fields.SubjectId, said.subject);
    if (role === 'School') setField(fields.SchoolType, said.kind);
    talk.hidden = true; paper.hidden = false; page.dataset.beat = 'form';
    move('form');
    scrollTo(0, 0);
    if (said.name.trim()) fly(starts.name, fields.Name);
    if (role === 'Teacher' && said.subject) fly(starts.subject, fields.SubjectId);
    if (role === 'School' && said.kind) fly(starts.kind, fields.SchoolType);
    setLanguage(); showName(said.name ? shortName() : '');
    const complete = said.name.trim() && (role === 'Student' || said.subject || said.kind);
    speak(text ?? words['Form.' + (!skipped && complete ? role : 'Plain')], true);
    progress(74);
    const title = heading();
    if (!focus) return;
    title.focus({ preventScroll: true });
    // The first empty field is where the visitor goes on. The robot points there.
    const next = all('.signup-grid:not([hidden]) :is(input, select):enabled', form).find(field => !field.value && field.offsetParent);
    act('pointing', { look: next ?? title, object: null, rest: 'listening' });
  }

  /* ---------- company while the form is filled in ---------- */
  const isSchool = () => fields.Role.value === 'School';
  const hint = field => words['Hint.' + (isSchool() && ['Name', 'Email', 'Phone'].includes(field.name) ? 'School' : '') + field.name];
  form.addEventListener('focusin', ({ target }) => {
    if (!target.matches('.signup-field input, .signup-field select')) return;
    turn++;
    const secret = target === fields.Password || target === fields.ConfirmPassword;
    guide?.present(null); guide?.play('listening'); guide?.lookAt(secret ? away : target);   // nobody likes to be watched while typing a password
    if (!target.hasAttribute('aria-invalid')) speak(hint(target));
  });
  let strong = false;
  form.addEventListener('input', ({ target }) => {
    if (target === fields.Name) showName(fields.Name.value.trim() ? (isSchool() ? fields.Name.value.trim() : firstName(fields.Name.value)) : '');
    if (target !== fields.Password) return;
    const now = !find('[data-rule]:not(.met)', form);
    if (now && !strong) { act('success', { rest: 'listening', look: away }); speak(words['Hint.Strong'], true); }
    strong = now;
  });
  form.addEventListener('change', ({ target }) => {
    if (target.name === 'Role' && !paper.hidden) { heading(); setLanguage(); showName(''); said.role = target.value; act('speaking', { object: button.role().dataset.object, rest: 'listening' }); speak(words['Form.Plain']); }
    if (target.type === 'file' && target.files.length && !target.hasAttribute('aria-invalid')) act('success', { rest: 'listening' });
  });
  const stepNow = () => all('.signup-progress li').findIndex(item => item.hasAttribute('aria-current'));
  function followStep() { progress(isSchool() ? [74, 83, 92][stepNow()] : 74); }
  form.addEventListener('registration:advanced', () => { followStep(); speak(words['Step.' + stepNow()], true); act('success', { rest: 'listening' }); });
  find('[data-back]', form).addEventListener('click', followStep);
  form.addEventListener('registration:saving', () => {
    progress(100); turn++;
    guide?.lookAt('visitor'); guide?.play('thinking'); speak(words['Step.Saving']);
    storage.keep(DONE, { name: isSchool() ? null : firstName(fields.Name.value), object: isSchool() ? null : button.topic()?.dataset.object ?? find(`[data-subject="${fields.SubjectId.value}"]`)?.dataset.object ?? null });
  });
  // unified.js has already checked the fields. Here the robot shows where something is missing.
  form.addEventListener('submit', event => {
    const wrong = event.defaultPrevented && all('[aria-invalid=true]:enabled', form).find(field => field.offsetParent);
    if (wrong) { speak(words['Form.Missing']); act('pointing', { look: wrong, rest: 'listening' }); }
  });

  /* ---------- back, forward, and the other language ---------- */
  find('[data-return]', form).addEventListener('click', () => show('who'));
  addEventListener('popstate', ({ state }) => {
    if (state?.join === 'form') toForm({ push: false, words: words['Form.Plain'] });
    else if (BEATS.includes(state?.join)) { if (state.join !== 'who' && !said.role) learnFromForm(); show(state.join === 'about' && !said.name ? 'name' : state.join, { push: false }); }
  });
  addEventListener('pageshow', event => { if (event.persisted) { guide?.play('idle'); progress(74); } });
  // The page is loaded again in the other language. What was written comes along, except passwords and files.
  language.addEventListener('click', () => storage.keep(KEEP, {
    at: Date.now(), beat: talk.hidden ? 'form' : beat, said,
    fields: Object.fromEntries([...new FormData(form)].filter(([name, value]) => typeof value === 'string' && !/password|token/i.test(name)))
  }));

  /* ---------- the beginning ---------- */
  const kept = storage.take(KEEP), returning = kept && Date.now() - kept.at < 120000 ? kept : null;
  if (returning) {
    Object.assign(said, returning.said);
    if (returning.fields.Role) setRole(returning.fields.Role);
    for (const [name, value] of Object.entries(returning.fields)) if (name !== 'Role' && fields[name]) setField(fields[name], value);
  }
  if (returning && returning.beat !== 'form' && !talk.hidden) {
    history.replaceState({ join: returning.beat }, '');
    page.dataset.phase = 'talk'; show(returning.beat, { push: false, focus: false });
  } else if (!talk.hidden) {
    history.replaceState({ join: 'who' }, '');
    page.dataset.phase = 'talk'; page.dataset.beat = 'who'; progress(4); setLanguage();
    write(ask, words['Who.Ask'], write(line, words['Who.Line']));
    act('wave').then(startShowing);
  } else {
    history.replaceState({ join: 'form' }, '');
    page.dataset.phase = 'form'; page.dataset.beat = 'form'; heading(); followStep();
    said.role = fields.Role.value;
    const failed = find('main').dataset.failed, wrong = all('[aria-invalid=true]:enabled', form).find(field => field.offsetParent);
    showName(fields.Name.value.trim() ? (isSchool() ? fields.Name.value.trim() : firstName(fields.Name.value)) : '');
    speak(words[failed ? 'Form.Failed' : returning ? 'Form.Welcome' : 'Form.Plain'], !!failed);
    if (failed) act('pointing', { look: wrong ?? find('.validation-summary-errors') ?? 'visitor', rest: 'listening' });
    else act('wave', { rest: 'listening' });
  }
  for (const type of ['pointerdown', 'keydown']) page.addEventListener(type, stopShowing);
})();
