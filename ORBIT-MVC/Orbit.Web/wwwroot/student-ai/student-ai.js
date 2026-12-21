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

  const dialog = document.querySelector('#sa-explorer');
  const open = document.querySelector('[data-sa-open]');
  const nodeField = document.querySelector('#sa-node-id');
  const startForm = document.querySelector('#sa-start-form');
  const needMessage = document.querySelector('#sa-need');

  // Choosing a lesson in the explorer fills the hidden field and the visible "selected curriculum" card.
  if (dialog && open) {
    open.addEventListener('click', () => dialog.showModal());
    dialog.querySelector('[data-sa-close]')?.addEventListener('click', () => dialog.close());
    dialog.querySelectorAll('[data-sa-node]').forEach(button => {
      button.addEventListener('click', () => {
        nodeField.value = button.dataset.saNode;
        document.querySelector('#sa-selected-path').textContent = button.dataset.saPath;
        document.querySelector('#sa-selected-grade').textContent = button.dataset.saGrade;
        document.querySelector('#sa-selected-subject').textContent = button.dataset.saSubject;
        document.querySelector('#sa-auto-note')?.remove();
        if (needMessage) needMessage.hidden = true;
        dialog.close();
        document.querySelector('.sa-facts').hidden = false;
        document.querySelector('[data-sa-setup]')?.focus();
      });
    });
  }

  // No lesson chosen yet: say so on the page (and open the explorer when there is one) instead of doing nothing.
  startForm?.addEventListener('submit', event => {
    if (nodeField?.value) return;
    event.preventDefault();
    if (needMessage) { needMessage.textContent = startForm.dataset.saNeed; needMessage.hidden = false; }
    if (dialog) { dialog.showModal(); dialog.querySelector('[data-sa-node]')?.focus(); }
  });

  // Only synchronous tutor actions use this loading state. Lesson generation uses the shared job tracker.
  const page = document.querySelector('.sa-page');
  const aiAction = /\/(explain|example|follow-up|practice|simpler|complete|ask)$/;
  document.querySelectorAll('form[action^="/student/ai-learning/"]').forEach(form => {
    if (form.dataset.job || !aiAction.test(form.action)) return;
    form.addEventListener('submit', event => {
      if (event.defaultPrevented) return;
      if (form.dataset.submitting) { event.preventDefault(); return; }
      event.preventDefault();
      form.dataset.submitting = 'true';
      form.setAttribute('aria-busy', 'true');
      const button = form.querySelector('[type="submit"]');
      if (button) button.disabled = true;

      const spinner = document.createElement('span');
      spinner.className = 'sa-spinner';
      spinner.setAttribute('aria-hidden', 'true');
      const message = document.createElement('span');
      message.setAttribute('role', 'status');
      message.textContent = form.dataset.saWorking || page.dataset.saWorking;
      const cancel = document.createElement('a');
      cancel.href = '/student/ai-learning';
      cancel.textContent = page.dataset.saCancel;
      let cancelled = false;
      cancel.addEventListener('click', event => {
        event.preventDefault();
        cancelled = true;
        window.stop();
        location.assign(cancel.href);
      });
      const loading = document.createElement('div');
      loading.className = 'sa-loading';
      loading.append(spinner, message, cancel);
      form.append(loading);
      loading.scrollIntoView({ block: "nearest" });
      // Allow one paint before navigation, so a slow model call has visible feedback.
      requestAnimationFrame(() => setTimeout(() => {
        if (!cancelled) HTMLFormElement.prototype.submit.call(form);
      }, 30));
    });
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
  });
})();
