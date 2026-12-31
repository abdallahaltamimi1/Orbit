// Loaded only for the server-selected student workspace. No student input is stored or sent.
(() => {
  'use strict';
  const ar = document.querySelector('meta[name=orbit-culture]')?.content === 'ar';
  const t = (en, arabic) => ar ? arabic : en;
  const script = document.currentScript;
  const pageName = document.querySelector('[data-orbit-page]')?.dataset.orbitPage;
  const body = document.body;
  const calm = matchMedia('(prefers-reduced-motion: reduce)');
  function create(tag, name, text) {
    const node = document.createElement(tag);
    node.className = name;
    if (text) node.textContent = text;
    return node;
  }

  // Keep the reading area above a short phone dock. Reuse the authorized rail and its localized icons.
  const rail = document.querySelector('#orbit-rail[data-workspace=student] nav');
  if (rail && document.getElementById('orbit-chat')) {
    const dock = create('nav','study-dock');
    dock.setAttribute('aria-label',t('Quick access','وصول سريع'));
    for (const link of [...rail.querySelectorAll('a.orbit-nav-link')].slice(0,3)) {
      const shortcut = link.cloneNode(true);
      shortcut.className = 'study-shortcut';
      dock.append(shortcut);
    }
    body.append(dock);
  }

  // Only copy destinations the workspace has already authorized. Never enumerate hidden routes.
  function pageFinder() {
    const header = document.querySelector('.orbit-workspace-topbar');
    const destinations = [...document.querySelectorAll('[data-workspace="student"] nav a.orbit-nav-link')];
    if (!header || !destinations.length) return;
    const title = t('Find a page', 'ابحث عن صفحة');
    const opener = create('button', 'study-open');
    opener.type = 'button';
    opener.setAttribute('aria-label', title);
    opener.setAttribute('aria-haspopup', 'dialog');
    opener.setAttribute('aria-keyshortcuts', 'Control+k Meta+k');
    opener.append(create('span','study-lens'), create('span','study-label',title),
      create('kbd','',/Mac/.test(navigator.platform) ? '⌘ K' : 'Ctrl K'));
    // Keep the account and language controls reachable on small screens.
    const narrow = matchMedia('(max-width: 480px)');
    function placeFinder() {
      if (narrow.matches) destinations[0].parentElement.prepend(opener);
      else header.prepend(opener);
    }
    narrow.addEventListener('change', placeFinder);
    placeFinder();

    const dialog = create('dialog','study-find o-modal');
    dialog.setAttribute('aria-label',title);
    const query = create('input','o-input');
    Object.assign(query,{type:'search',placeholder:title,autocomplete:'off',autofocus:true});
    query.setAttribute('aria-label',title);
    const close = create('button','o-btn ghost icon','×');
    close.type = 'button';
    close.setAttribute('aria-label',t('Close','إغلاق'));
    close.onclick = () => dialog.close();
    const top = create('div','study-query');
    top.append(query,close);
    const links = create('nav','study-results');
    links.setAttribute('aria-label',title);
    const entries = destinations.map(source => {
      const link = create('a','study-destination');
      link.href = source.href;
      const icon = source.querySelector('svg');
      if (icon) link.append(icon.cloneNode(true));
      link.append(create('span','',source.textContent.trim()));
      if (source.hasAttribute('aria-current')) link.setAttribute('aria-current','page');
      links.append(link);
      return link;
    });
    const empty = create('p','study-missing',t('No matching pages.','لا توجد صفحات مطابقة.'));
    empty.setAttribute('role','status');
    dialog.append(top,links,empty);
    body.append(dialog);
    const normal = value => value.trim().toLowerCase().replace(/[\u064B-\u065F]/g,'').replace(/[أإآ]/g,'ا');
    function filter() {
      for (const link of entries) link.hidden = !normal(link.textContent).includes(normal(query.value));
      empty.hidden = entries.some(link => !link.hidden);
    }
    function open() {
      if (document.querySelector('dialog[open]')) return;
      query.value = '';
      filter();
      dialog.showModal();
      links.scrollTop = 0;
      query.focus();
    }
    opener.onclick = open;
    query.oninput = filter;
    document.addEventListener('keydown', event => {
      if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'k' || event.isComposing) return;
      if (event.target.closest('input, textarea, select, [contenteditable=true], dialog')) return;
      event.preventDefault();
      open();
    });
    dialog.addEventListener('keydown', event => {
      if (event.key === 'Escape') event.stopPropagation();
      if (event.isComposing) return;
      const matches = entries.filter(link => !link.hidden);
      if (event.key === 'Enter' && event.target === query) {
        event.preventDefault();
        matches[0]?.click();
      }
      if (!['ArrowUp','ArrowDown'].includes(event.key) || !matches.length) return;
      event.preventDefault();
      const i = matches.indexOf(event.target);
      if (event.key === 'ArrowDown') (matches[i + 1] || query).focus();
      else (i === -1 ? matches.at(-1) : matches[i - 1] || query).focus();
    });
    dialog.addEventListener('click', event => {
      if (event.target.closest('a') || event.target === dialog) dialog.close();
    });
  }
  pageFinder();

  // Use the server's existing radio options and copy. A preview changes the setup selection only.
  const setup = document.querySelector('#sa-setup');
  const start = document.querySelector('[data-sa-setup]');
  if (setup && start && !start.disabled) {
    const choices = [...setup.querySelectorAll('.sl-way')];
    const switcher = create('div','study-ways');
    switcher.setAttribute('role','group');
    switcher.setAttribute('aria-label',setup.querySelector('h2').textContent);
    const caption = create('p','study-caption');
    caption.setAttribute('role','status');
    function refresh() {
      for (const [index, option] of choices.entries()) {
        const selected = option.querySelector('input').checked;
        switcher.children[index].setAttribute('aria-pressed',String(selected));
        if (!selected) continue;
        const description = option.querySelector('.sl-way-text span').textContent;
        if (caption.textContent && caption.textContent !== description && !calm.matches) {
          const atom = document.querySelector('.sa-atom');
          atom.getAnimations().forEach(animation => animation.cancel());
          atom.animate([{transform:'rotate(-9deg) scale(.94)'},{transform:'none'}],{duration:250,easing:'cubic-bezier(.23,1,.32,1)'});
          caption.animate([{opacity:.35,transform:'translateY(4px)'},{opacity:1,transform:'none'}],{duration:180,easing:'cubic-bezier(.23,1,.32,1)'});
        }
        caption.textContent = description;
      }
    }
    for (const choice of choices) {
      const button = create('button','study-way');
      button.type = 'button';
      button.append(choice.querySelector('svg').cloneNode(true),choice.querySelector('strong').textContent);
      button.addEventListener('click', () => {
        choice.querySelector('input').click();
        refresh();
      });
      switcher.append(button);
    }
    setup.addEventListener('change',refresh);
    refresh();
    document.querySelector('.sa-sky').append(switcher,caption);
  }

  const search = document.querySelector('[data-study-filter]');
  if (search) {
    const lessons = [...document.querySelectorAll('.sa-history-row')];
    const empty = document.querySelector('[data-study-empty]');
    search.addEventListener('input', () => {
      const match = search.value.toLowerCase().trim();
      lessons.forEach(row => { row.hidden = !row.textContent.toLowerCase().includes(match); });
      empty.hidden = lessons.some(row => !row.hidden);
    });
  }

  // Legacy lessons render asynchronously. Preserve their event handlers and storage contract.
  function prepareReading() {
    const topic = new URLSearchParams(location.search).get('topic') || 'forces';
    if (['forces','waves','energy','circuits'].includes(topic)) body.dataset.studyTopic = topic;
    const article = document.querySelector('.lesson-reading, .learn-practice-layout');
    if (!article || document.querySelector('.study-focus')) return;
    const button = create('button','study-focus o-btn secondary sm');
    button.type = 'button';
    button.textContent = t('Focus mode','وضع التركيز');
    function focus(active) {
      body.classList.toggle('study-reading', active);
      button.setAttribute('aria-pressed', String(active));
      button.textContent = active ? t('Exit focus','إنهاء التركيز') : t('Focus mode','وضع التركيز');
    }
    button.setAttribute('aria-pressed','false');
    button.onclick = () => {
      focus(!body.classList.contains('study-reading'));
      button.scrollIntoView({block:'nearest',behavior:calm.matches?'auto':'smooth'});
    };
    document.addEventListener('keydown', event => {
      if (event.key === 'Escape' && !document.querySelector('dialog[open]')) focus(false);
    });
    // The practice runner replaces its content on every answer. Keep the toggle outside that region.
    const host = document.querySelector('.lesson-tools') || document.querySelector('#learn-practice-root')?.parentElement;
    if (host?.matches('.lesson-tools')) host.append(button);
    else if (host) host.insertBefore(button,host.querySelector('#learn-practice-root'));
  }
  // Only highlight today for a published grid. Preserve the user's mobile day picker.
  const published = document.querySelector('.sp-grid');
  if (published) {
    const day = new Date().getDay();
    published.querySelectorAll('[data-grid-day="' + day + '"]').forEach(cell => {
      cell.classList.add('study-today');
      if (cell.tagName === 'TH') cell.setAttribute('aria-current','date');
    });
  }

  const preferences = [...document.querySelectorAll('.st-nav a[href^="#"]')];
  if (preferences.length) {
    function markSection() {
      for (const link of preferences) {
        if (link.hash === (location.hash || '#appearance')) link.setAttribute('aria-current','location');
        else link.removeAttribute('aria-current');
      }
    }
    markSection();
    window.addEventListener('hashchange',markSection);
  }

  function enhance() {
    if (pageName === 'car-lab' && script.dataset.legacyQuiz === 'off') {
      for (const link of document.querySelectorAll('.next-link[href*="/student/quiz"]')) {
        link.href = '/student/practice?topic=forces&level=secondary&subject=physics';
        const label = [...link.childNodes].find(node => node.nodeType === Node.TEXT_NODE);
        if (label) label.textContent = t('Practice forces','تدرّب على القوى');
      }
    }
    if (pageName === 'lesson' || pageName === 'practice') prepareReading();
  }
  if (['lesson','practice','car-lab'].includes(pageName)) {
    const app = document.querySelector('#app, #lab-app');
    if (app) {
      const observer = new MutationObserver(() => {
        enhance();
        if (app.querySelector('.study-focus, .next-link')) observer.disconnect();
      });
      observer.observe(app,{childList:true,subtree:true});
    }
    enhance();
  }
})();
