// The job tracker owns submission and polling. This view only selects an existing lesson
// and presents completed results from the signed-in user's recent jobs.
(() => {
  const studio = document.querySelector('[data-video-studio]');
  if (!studio) return;
  const find = selector => studio.querySelector(selector);
  const labels = JSON.parse(find('#vs-labels').textContent);
  const tracker = find('#ai-jobs') || document.getElementById('ai-jobs');
  const picker = find('#vs-lesson');
  const create = find('[data-vs-create]');
  const watch = find('[data-vs-watch]');
  const player = find('[data-vs-watch] video');
  const playError = find('[data-play-error]');
  const trackError = find('[data-track-error]');
  const captions = find('[data-captions]');
  const items = find('.vs-list');
  const status = find('[data-library-status]');
  const time = new Intl.DateTimeFormat(document.documentElement.lang, { dateStyle: 'medium', timeStyle: 'medium' });
  const query = new URLSearchParams(location.search);
  let pending = query.get('watch');
  let jobs = [];
  let playing = null;
  let busy = false;

  function sourceId(job) {
    try { return localStorage.getItem('orbit.jobs.' + tracker.dataset.owner + '.source.' + job.id); }
    catch { return null; }
  }

  function selection() {
    if (!picker) return;
    const lesson = picker.selectedOptions[0]?.dataset;
    const id = picker.value;
    const active = jobs.some(job => ['Queued', 'Running'].includes(job.status) && sourceId(job) === id);
    find('[data-video-form] button').disabled = busy || !id || lesson.state === 'NoVoice' || active;
    find('.vs-facts').hidden = find('.vs-links').hidden = !id;
    const updated = find('[data-selected-date]');
    if (updated) {
      updated.hidden = !id;
      updated.querySelector('bdi').textContent = lesson?.updated || '';
    }
    const note = find('#vs-note');
    note.classList.toggle('vs-warning', ['EvalNote', 'NoVoice'].includes(lesson?.state));
    note.textContent = !id ? labels.Missing : active ? labels.Processing : labels[lesson.state];
    const title = find('[data-topic]');
    title.textContent = id ? lesson.topic : labels[studio.dataset.kind];
    if (!id) return;
    title.lang = lesson.lang;
    find('dd[data-language]').textContent = lesson.language;
    find('dd[data-voice]').textContent = lesson.voice;
    const url = studio.dataset.home + '/' + id;
    find('[data-source]').href = url;
    if (find('[data-slides]')) {
      find('[data-slides]').href = url + '/export/pptx';
      find('[data-assessment]').href = url + '#tl-assessment';
    } else {
      find('[data-quiz]').hidden = !lesson.target || lesson.target === 'sa-results';
      find('[data-quiz]').href = url + '#' + lesson.target;
      find('[data-results]').hidden = lesson.target !== 'sa-results';
      find('[data-results]').href = url + '#sa-results';
    }
  }

  picker?.addEventListener('change', selection);
  selection();

  function clearPlayer() {
    player.pause();
    player.replaceChildren();
    player.removeAttribute('src');
    player.load();
    playing = null;
    watch.hidden = true;
    create.hidden = false;
  }

  function play(job, title, lang) {
    playing = job.id;
    if (status.textContent === labels.Ready) status.hidden = true;
    for (const item of items.children) {
      if (item.dataset.videoId === job.id) item.setAttribute('aria-current', 'true');
      else item.removeAttribute('aria-current');
    }
    create.hidden = true;
    watch.hidden = false;
    playError.hidden = trackError.hidden = true;
    captions.disabled = false;
    captions.checked = true;
    const heading = find('#vs-watch-title');
    heading.textContent = title;
    heading.lang = lang || document.documentElement.lang;
    const url = job.resultUrl;
    find('[data-mp4]').href = url;
    find('[data-vtt]').href = url + '/captions.vtt';
    const track = document.createElement('track');
    track.kind = 'captions';
    track.label = find('[data-vtt]').textContent;
    if (lang) track.srclang = lang;
    track.default = true;
    track.src = url + '/captions.vtt';
    player.replaceChildren(track);
    player.src = url;
    player.load();
    heading.focus();
    watch.scrollIntoView({ block: 'nearest' });
    // Never start audio automatically. The viewer controls playback, volume and speed.
  }

  player.addEventListener('error', () => { if (playing && player.error) playError.hidden = false; });
  player.addEventListener('error', event => {
    if (event.target.tagName === 'TRACK' && playing) {
      trackError.hidden = false;
      captions.disabled = true;
      captions.checked = false;
    }
  }, true);
  captions.addEventListener('change', () => {
    if (player.textTracks[0]) player.textTracks[0].mode = captions.checked ? 'showing' : 'disabled';
  });
  player.textTracks.addEventListener('change', () => {
    captions.checked = player.textTracks[0]?.mode === 'showing';
  });
  find('[data-reload]').addEventListener('click', () => {
    const job = jobs.find(job => job.id === playing);
    if (job) play(job, find('#vs-watch-title').textContent, find('#vs-watch-title').lang);
  });
  find('[data-vs-back]').addEventListener('click', () => {
    const card = items.querySelector('[data-video-id="' + playing + '"]');
    clearPlayer();
    card?.removeAttribute('aria-current');
    const url = new URL(location.href);
    url.searchParams.delete('watch');
    history.replaceState(null, '', url);
    (card || picker)?.focus();
  });

  // Fetch only visible thumbnails, using the protected video itself as the preview.
  const thumbnails = new IntersectionObserver(entries => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      const preview = entry.target;
      thumbnails.unobserve(preview);
      preview.src = preview.dataset.src;
    }
  });
  function addCard(job, first) {
    const button = find('#vs-item').content.firstElementChild.cloneNode(true);
    button.dataset.videoId = job.id;
    const date = time.format(new Date(job.finishedAt || job.createdAt));
    const source = Array.from(picker?.options || []).find(option => option.value === sourceId(job));
    const title = source?.dataset.topic || labels[job.kind];
    button.querySelector('bdi').textContent = title;
    button.querySelector('time').textContent = date;
    if (source) button.querySelector('bdi').lang = source.dataset.lang;
    const preview = button.querySelector('video');
    preview.dataset.src = job.resultUrl + '#t=0.1';
    preview.addEventListener('loadedmetadata', () => {
      if (!Number.isFinite(preview.duration)) return;
      const seconds = Math.floor(preview.duration);
      preview.currentTime = Math.min(12, preview.duration / 10);
      button.querySelector('.vs-duration').textContent = Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0');
    });
    preview.addEventListener('error', () => { preview.hidden = true; });
    thumbnails.observe(preview);
    button.addEventListener('click', () => play(job, title, source?.dataset.lang));
    items.insertBefore(button, first);
    return button;
  }

  studio.addEventListener('orbit:videos', event => {
    const { videos, offline } = event.detail;
    busy = event.detail.busy;
    const finished = videos.filter(job => job.status === 'Completed' && job.resultUrl);
    const completed = finished.find(job => jobs.some(old => old.id === job.id && old.status !== 'Completed'));
    jobs = videos;
    selection();
    if (busy) return;
    const known = new Map(Array.from(items.children, item => [item.dataset.videoId, item]));
    for (const [id, button] of known) {
      if (!finished.some(job => job.id === id)) {
        thumbnails.unobserve(button.querySelector('video'));
        button.remove();
      }
    }
    finished.forEach((job, index) => {
      const card = known.get(job.id) || addCard(job, items.children[index] || null);
      if (pending === job.id) {
        pending = null;
        card.click();
      }
    });
    let message = offline ? labels.LoadError : !finished.length ? labels.Empty : '';
    if (pending && !offline) { message = labels.PlayerMissing; pending = null; }
    if (completed && !playing) {
      message = labels.Ready;
      const card = items.querySelector('[data-video-id="' + completed.id + '"]');
      if (tracker.contains(document.activeElement)) card?.focus();
    }
    status.textContent = message;
    status.hidden = !message;
  });
})();
