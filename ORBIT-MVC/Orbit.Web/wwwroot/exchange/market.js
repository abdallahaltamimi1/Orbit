(() => {
  const market = document.querySelector('[data-market]');
  if (!market) return;
  const form = market.querySelector('form');
  const results = market.querySelector('.ex-results');
  const pending = market.querySelector('.ex-loading');
  const tabs = market.querySelectorAll('[data-type]');
  let current;

  // Keep normal GET URLs and server-side permissions. Only refresh the results, so
  // keyboard focus and any open request controls outside the shelf are preserved.
  async function refresh(type, reset = false) {
    current?.abort();
    const request = new AbortController();
    current = request;
    const url = new URL(form.action);
    if (!reset) {
      for (const [key, value] of new FormData(form)) {
        if (value && key !== 'type') url.searchParams.set(key, value);
      }
    }
    if (type) url.searchParams.set('type', type);
    form.elements.type.value = type;
    for (const tab of tabs) {
      if (tab.dataset.type === type) tab.setAttribute('aria-current', 'page');
      else tab.removeAttribute('aria-current');
    }
    results.setAttribute('aria-busy', 'true');
    const timer = setTimeout(() => {
      results.hidden = true;
      pending.hidden = false;
    }, 180);
    try {
      const response = await fetch(url, { signal: request.signal });
      if (!response.ok || response.redirected) throw new Error();
      const page = new DOMParser().parseFromString(await response.text(), 'text/html');
      const next = page.querySelector('.ex-results');
      if (!next) throw new Error();
      if (request.signal.aborted) return;
      results.replaceChildren(...next.childNodes);
      for (const tab of tabs) tab.href = page.querySelector('[data-type="' + tab.dataset.type + '"]').getAttribute('href');
      if (reset) {
        for (const field of form.querySelectorAll('input:not([type=hidden]), select')) {
          if (field.type === 'checkbox') field.checked = false;
          else field.value = '';
        }
        form.elements.search.focus();
      }
      if (url.href !== location.href) history.pushState(null, '', url);
    } catch {
      if (!request.signal.aborted) location.assign(url);
    } finally {
      clearTimeout(timer);
      if (current === request) {
        pending.hidden = true;
        results.hidden = false;
        results.removeAttribute('aria-busy');
      }
    }
  }

  form.addEventListener('submit', event => {
    event.preventDefault();
    refresh(form.elements.type.value);
  });
  market.addEventListener('click', event => {
    const link = event.target.closest('[data-type], .ex-reset');
    if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
    event.preventDefault();
    refresh(link.dataset.type || '', link.classList.contains('ex-reset'));
  });
  window.addEventListener('popstate', () => location.reload());
})();
