// The creation response contains a credential. Keep it only in the open dialog.
(() => {
  function showIssuedAccount(dialog) {
    const password = dialog.querySelector('#issued-password');
    const copy = dialog.querySelector('#copy-issued-password');
    copy.addEventListener('click', async () => {
      try {
        await navigator.clipboard.writeText(password.textContent);
        OrbitUI.toast(copy.dataset.copied, { tone: 'success' });
      } catch {
        const selection = window.getSelection();
        selection.selectAllChildren(password);
        OrbitUI.toast(copy.dataset.manual, { tone: 'warning' });
      }
    });
    function clear() {
      password.textContent = '';
      dialog.remove();
    }
    window.addEventListener('pagehide', clear, { once: true });
    dialog.addEventListener('close', () => {
      clear();
      location.replace(dialog.dataset.back);
    }, { once: true });
    OrbitUI.open(dialog);
  }

  const issued = document.querySelector('#issued-account');
  if (issued) showIssuedAccount(issued);

  const results = document.querySelector('#import-results');
  if (results) {
    OrbitUI.open(results);
    const download = results.querySelector('[download]');
    const reopen = document.querySelector('[data-o-open="#import-results"]');
    results.addEventListener('close', () => {
      if (download.hasAttribute('href')) {
        reopen.hidden = false;
        reopen.focus();
      }
    });
    download.addEventListener('click', () => {
      reopen.hidden = true;
      download.setAttribute('aria-disabled', 'true');
      setTimeout(() => {
        download.removeAttribute('href');
        download.textContent = download.dataset.used;
      }, 0);
    }, { once: true });
    window.addEventListener('pagehide', () => results.remove(), { once: true });
  }

  const form = document.querySelector('[data-issue-account]');
  if (!form) return;
  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (form.ariaBusy === 'true') return;
    const submit = form.querySelector('[type=submit]');
    const error = form.querySelector('.o-modal-error');
    const body = new FormData(form);
    form.ariaBusy = 'true';
    submit.disabled = true;
    error.classList.remove('on');
    try {
      const response = await fetch(form.action, {
        method: 'POST', body, cache: 'no-store', redirect: 'error',
        headers: { 'X-Requested-With': 'XMLHttpRequest', 'X-Orbit-Validation': 'fields' }
      });
      if (!response.ok && await window.OrbitValidation?.response(form, response)) return;
      const text = await response.text();
      if (!response.ok) {
        const plain = response.headers.get('content-type')?.startsWith('text/plain');
        error.querySelector('.o-modal-error-text').textContent = plain && text ? text : form.dataset.issueAccount;
        error.classList.add('on');
        return;
      }
      const page = document.createElement('template');
      page.innerHTML = text;
      const result = page.content.querySelector('#issued-account');
      if (!result) throw new Error();
      for (const active of document.querySelectorAll('dialog[open]')) OrbitUI.close(active);
      document.getElementById("main-content").append(result);
      showIssuedAccount(result);
    } catch {
      error.querySelector('.o-modal-error-text').textContent = form.dataset.issueAccount;
      error.classList.add('on');
    } finally {
      form.ariaBusy = 'false';
      submit.disabled = false;
    }
  });
})();
