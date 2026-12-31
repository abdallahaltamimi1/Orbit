(() => {
  const dialog = document.querySelector('#tai-explorer');
  document.querySelector('[data-explorer-open]')?.addEventListener('click', () => dialog?.showModal());
  document.querySelector('[data-explorer-close]')?.addEventListener('click', () => dialog?.close());
  dialog?.querySelectorAll('[data-node]').forEach(button => button.addEventListener('click', () => {
    document.querySelector('#tai-node-id').value = button.dataset.node;
    document.querySelector('#tai-selected').textContent = button.dataset.label;
    const topic = document.querySelector('#tai-topic');
    // Keep the teacher's custom title when switching lessons.
    if (!topic.value.trim() || topic.value === topic.dataset.suggested) {
      topic.value = button.dataset.topic.slice(0, topic.maxLength);
      topic.dataset.suggested = topic.value;
    }
    const nodeError = document.querySelector('#tai-node-error');
    if (nodeError) nodeError.hidden = true;
    dialog.close();
  }));

  const sections = document.querySelector('[data-sections]');
  let dirty = false;
  const savedOrder = Array.from(sections?.querySelectorAll('[data-section]') || []);
  const banner = document.querySelector('[data-tl-unsaved]');
  const share = document.querySelector('#tl-share-dialog');
  const approval = share?.querySelector('[name="approved"]');

  // Compare with the rendered revision so undo and browser-restored fields work too.
  function checkEdits() {
    if (!sections) return false;
    const order = sections.querySelectorAll('[data-section]');
    const changed = savedOrder.some((section, index) =>
      section !== order[index] ||
      Array.from(section.querySelectorAll('[data-field]')).some(field => field.value !== field.defaultValue));
    if (changed !== dirty) {
      dirty = changed;
      banner.hidden = !dirty;
      document.querySelectorAll('[data-o-open="#tl-preview"], [data-o-open="#tl-share-dialog"]').forEach(button => {
        button.disabled = dirty;
      });
      if (dirty && approval) approval.checked = false;
    }
    return dirty;
  }
  sections?.addEventListener('input', checkEdits);
  window.addEventListener('pageshow', checkEdits);
  share?.addEventListener('change', event => {
    if (event.target !== approval) approval.checked = false;
  });
  share?.addEventListener('close', () => { approval.checked = false; });
  share?.querySelector('form').addEventListener('submit', event => {
    if (checkEdits()) {
      event.preventDefault();
      share.close();
      banner.querySelector('button').focus();
    }
  });
  sections?.addEventListener('click', event => {
    const button = event.target.closest('[data-move]');
    if (!button) return;
    const current = button.closest('[data-section]');
    const other = button.dataset.move === 'up' ? current.previousElementSibling : current.nextElementSibling;
    if (!other) return;
    if (button.dataset.move === 'up') sections.insertBefore(current, other);
    else sections.insertBefore(other, current);
    sections.querySelectorAll('[data-section]').forEach((section, index) => {
      section.querySelector('.tai-number').textContent = `${index + 1}.`;
      section.querySelectorAll('[data-field]').forEach(field => field.name = `sections[${index}].${field.dataset.field}`);
    });
    checkEdits();
    button.focus();
  });
  window.addEventListener('beforeunload', event => {
    if (!dirty) return;
    event.preventDefault();
    event.returnValue = '';
  });
  document.querySelector('.tai-edit-form')?.addEventListener('submit', () => { dirty = false; });
  // A download link serves the last SAVED lesson, so unsaved edits must be saved first.
  document.querySelectorAll('[data-tl-download]').forEach(link => link.addEventListener('click', event => {
    if (!dirty) return;
    event.preventDefault();
    window.OrbitUI.toast(document.querySelector('.tai-page').dataset.saveFirstDownload, { tone: "danger" });
  }));
  document.querySelectorAll('form[action$="/regenerate"]').forEach(form => form.addEventListener('submit', event => {
    if (!dirty) return;
    event.preventDefault();
    window.OrbitUI.toast(document.querySelector('.tai-page').dataset.saveFirst, { tone: "danger" });
  }));

  document.querySelectorAll('[data-ai-form]').forEach(form => form.addEventListener('submit', event => {
    if (event.defaultPrevented) return;
    if (form.dataset.submitting) { event.preventDefault(); return; }
    // The chosen lesson is a hidden field, which the browser never checks: explain it here instead of sending a request the server would refuse.
    const lesson = form.querySelector('#tai-node-id');
    if (lesson && !lesson.value) {
      event.preventDefault();
      const nodeError = form.querySelector('#tai-node-error');
      if (nodeError) { nodeError.textContent = nodeError.dataset.message; nodeError.hidden = false; }
      form.querySelector('[data-explorer-open]')?.focus();
      return;
    }
    if (!form.reportValidity() || form.dataset.job) return;
    event.preventDefault();
    form.dataset.submitting = 'true';
    form.setAttribute('aria-busy', 'true');
    const button = form.querySelector('[type="submit"]') || document.querySelector(`[form="${form.id}"]`);
    if (button) button.disabled = true;
    const status = document.createElement('p');
    status.setAttribute('role', 'status');
    status.textContent = document.querySelector('.tai-page').dataset.working;
    const cancel = document.createElement('button');
    cancel.type = 'button';
    cancel.className = 'o-btn secondary sm';
    cancel.textContent = document.querySelector('.tai-page').dataset.cancel;
    // Cancel before the request has even left the page must also stop it (the send itself is delayed by a few milliseconds).
    let cancelled = false;
    cancel.addEventListener('click', () => { cancelled = true; location.assign('/teacher/ai-studio'); });
    form.append(status, cancel);
    requestAnimationFrame(() => setTimeout(() => { if (!cancelled) HTMLFormElement.prototype.submit.call(form); }, 30));
  }));
})();

// Question dialog: show only the answer fields of the chosen type (multiple choice, true/false, short answer). The shared dialog
// fills the fields from the edit button (data-o-set-*) and then announces orbit:open, so the visible group follows the stored type.
(() => {
  const form = document.querySelector("[data-tl-question]");
  if (!form) return;
  const type = form.querySelector("[data-tl-qtype]");
  const sync = () => form.querySelectorAll("[data-tl-for]").forEach(group => {
    const on = group.dataset.tlFor === type.value;
    group.hidden = !on;
    group.querySelectorAll("input, select, textarea").forEach(field => { field.disabled = !on; });
  });
  type.addEventListener("change", sync);
  form.closest("dialog")?.addEventListener("orbit:open", sync);
  sync();
})();
