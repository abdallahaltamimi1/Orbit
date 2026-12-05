(() => {
  const dialog = document.querySelector('#sa-explorer');
  const open = document.querySelector('[data-sa-open]');
  if (dialog && open) {
    open.addEventListener('click', () => dialog.showModal());
    dialog.querySelector('[data-sa-close]')?.addEventListener('click', () => dialog.close());
    dialog.querySelectorAll('[data-sa-node]').forEach(button => {
      button.addEventListener('click', () => {
        document.querySelector('#sa-node-id').value = button.dataset.saNode;
        document.querySelector('#sa-selected').textContent = button.dataset.saLabel;
        dialog.close();
        document.querySelector('#sa-topic')?.focus();
      });
    });
  }

  document.querySelector('#sa-start-form')?.addEventListener('submit', event => {
    if (document.querySelector('#sa-node-id')?.value) return;
    event.preventDefault();
    dialog?.showModal();
    dialog?.querySelector('[data-sa-node]')?.focus();
  });

  const page = document.querySelector('.sa-page');
  const aiAction = /\/(start|explain|follow-up|practice|simpler|complete)$/;
  document.querySelectorAll('form[action^="/student/ai-learning/"]').forEach(form => {
    if (!aiAction.test(form.action)) return;
    form.addEventListener('submit', event => {
      if (event.defaultPrevented) return;
      if (form.dataset.submitting) { event.preventDefault(); return; }
      event.preventDefault();
      form.dataset.submitting = 'true';
      form.setAttribute('aria-busy', 'true');
      const button = form.querySelector('[type="submit"]');
      if (button) button.disabled = true;

      const message = document.createElement('span');
      message.setAttribute('role', 'status');
      message.textContent = page.dataset.saWorking;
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
      loading.append(message, cancel);
      form.append(loading);
      // Allow one paint before navigation, so a slow model call has visible feedback.
      requestAnimationFrame(() => setTimeout(() => {
        if (!cancelled) HTMLFormElement.prototype.submit.call(form);
      }, 30));
    });
  });
})();
