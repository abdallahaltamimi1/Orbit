(() => {
  "use strict";
  const maxFileSize = 5 * 1024 * 1024;
  const maxTotalSize = 15 * 1024 * 1024;
  const acceptedTypes = new Set(["application/pdf", "image/png", "image/jpeg", "image/webp"]);
  const filters = document.querySelector(".sa-filters");
  if (filters) {
    const progress = document.querySelector(".sa-loading");
    let timer;
    // Keep fast navigations steady and restore the toolbar on back/forward navigation.
    filters.addEventListener("submit", () => {
      timer = window.setTimeout(() => { progress.hidden = false; }, 220);
    });
    window.addEventListener("pageshow", () => { clearTimeout(timer); progress.hidden = true; });
  }

  document.querySelectorAll("[data-announcement-form]").forEach((form) => {
    const error = form.querySelector("[data-announcement-error]");
    const submit = form.querySelector("[data-submit]");
    const progress = form.querySelector("[data-progress]");
    const fileInput = form.querySelector("[name=Files]");
    let files = [];
    const showError = (message) => { error.textContent = message; error.hidden = false; error.scrollIntoView({ block: "nearest" }); };
    const clearError = () => { error.hidden = true; error.textContent = ""; };

    const updateSchedule = () => {
      const scheduled = form.querySelector('[name=PublishChoice]:checked')?.value === "schedule";
      const input = form.querySelector('[name=Schedule]');
      if (!input) return;
      input.hidden = !scheduled;
      input.disabled = !scheduled;
      input.required = scheduled;
      const publishNow = form.querySelector('[data-publish-now]');
      if (publishNow) publishNow.disabled = scheduled;
      if (publishNow) submit.textContent = scheduled ? form.dataset.scheduleLabel : form.dataset.publishLabel;
    };
    form.querySelectorAll('[name=PublishChoice]').forEach((radio) => radio.addEventListener("change", updateSchedule));
    updateSchedule();

    const refreshPickers = () => {
      const gradeIds = new Set([...form.querySelectorAll('[name=GradeIds]:checked')].map((input) => input.value));
      form.querySelectorAll("[data-picker]").forEach((picker) => {
        const search = picker.querySelector("[data-picker-search]");
        const query = search.value.trim().toLocaleLowerCase();
        const selected = [];
        picker.querySelectorAll(".o-announcement-options label").forEach((label) => {
          const gradeId = label.dataset.gradeId;
          const allowed = !gradeId || gradeIds.size === 0 || gradeIds.has(gradeId) || label.querySelector('input').checked;
          label.hidden = !allowed || !label.textContent.toLocaleLowerCase().includes(query);
          if (label.querySelector('input').checked) selected.push(label);
        });
        picker.querySelector('[data-count]').textContent = selected.length ? `(${selected.length})` : "";
        const chips = picker.querySelector('[data-chips]');
        chips.replaceChildren();
        selected.forEach((label) => {
          const chip = document.createElement('button');
          chip.type = 'button'; chip.className = 'o-announcement-chip';
          chip.textContent = `${label.textContent.trim()} ×`;
          chip.addEventListener('click', () => { label.querySelector('input').checked = false; refreshPickers(); });
          chips.append(chip);
        });
      });
    };
    form.querySelectorAll('[data-picker]').forEach((picker) => {
      const button = picker.querySelector('.o-announcement-picker-button');
      const panel = picker.querySelector('.o-announcement-picker-panel');
      button.addEventListener('click', () => { panel.hidden = !panel.hidden; button.setAttribute('aria-expanded', String(!panel.hidden)); });
      picker.querySelector('[data-picker-search]').addEventListener('input', refreshPickers);
      picker.querySelector('[data-select-all]')?.addEventListener('click', () => { picker.querySelectorAll('.o-announcement-options label:not([hidden]) input').forEach((input) => { input.checked = true; }); refreshPickers(); });
      picker.querySelector('[data-clear]')?.addEventListener('click', () => { picker.querySelectorAll('.o-announcement-options input').forEach((input) => { input.checked = false; }); refreshPickers(); });
      picker.addEventListener('change', refreshPickers);
    });
    refreshPickers();

    const updateFiles = () => {
      const list = form.querySelector('[data-upload-list]');
      list.replaceChildren();
      files.forEach((file, index) => {
        const item = document.createElement('li');
        const type = document.createElement('span'); type.className = 'o-announcement-filetype'; type.textContent = file.type === 'application/pdf' ? 'PDF' : 'IMG'; type.setAttribute('aria-hidden', 'true');
        const name = document.createElement('span'); name.textContent = file.name;
        const size = document.createElement('small'); size.textContent = `${(file.size / 1024).toFixed(1)} KB`;
        const remove = document.createElement('button'); remove.type = 'button'; remove.className = 'o-btn ghost sm'; remove.textContent = '×';
        remove.setAttribute('aria-label', `${file.name} ×`);
        remove.addEventListener('click', () => { files.splice(index, 1); updateFiles(); });
        item.append(type, name, size, remove); list.append(item);
      });
      const transfer = new DataTransfer();
      files.forEach((file) => transfer.items.add(file));
      fileInput.files = transfer.files;
    };
    const addFiles = (incoming) => {
      const next = [...files, ...incoming];
      const existingCount = form.querySelectorAll('.o-announcement-files:not([data-upload-list]) li').length;
      const existingSize = [...form.querySelectorAll('.o-announcement-files:not([data-upload-list]) li')].reduce((sum, li) => sum + Number(li.dataset.size || 0), 0);
      if (next.length + existingCount > 5 || next.reduce((sum, file) => sum + file.size, existingSize) > maxTotalSize ||
          next.some((file) => !acceptedTypes.has(file.type) || file.size < 1 || file.size > maxFileSize)) {
        showError(form.dataset.fileError); updateFiles(); return;
      }
      clearError(); files = next; updateFiles();
    };
    form.querySelector('[data-upload-pick]').addEventListener('click', () => fileInput.click());
    fileInput.addEventListener('change', () => { const incoming = [...fileInput.files]; addFiles(incoming); });
    const drop = form.querySelector('[data-upload-drop]');
    drop.addEventListener('dragover', (event) => { event.preventDefault(); drop.classList.add('is-dragging'); });
    drop.addEventListener('dragleave', () => drop.classList.remove('is-dragging'));
    drop.addEventListener('drop', (event) => { event.preventDefault(); drop.classList.remove('is-dragging'); addFiles([...event.dataTransfer.files]); });

    form.addEventListener('submit', async (event) => {
      event.preventDefault();
      if (submit.disabled) return;
      clearError();
      window.OrbitValidation?.clear(form);
      if (form.querySelector('.sa-options [name=TargetKinds]') && !form.querySelector('[name=TargetKinds]:checked, [name=GradeIds]:checked, [name=SectionIds]:checked, [name=PersonIds]:checked')) {
        if (!window.OrbitValidation?.show(form, { TargetKinds: form.dataset.audienceError })) showError(form.dataset.audienceError);
        return;
      }
      submit.disabled = true; submit.setAttribute('aria-busy', 'true');
      progress.hidden = false;
      try {
        const response = await fetch(form.action, { method: 'POST', body: new FormData(form), credentials: 'same-origin', headers: { 'X-Orbit-Validation': 'fields' } });
        if (!response.ok) {
          if (await window.OrbitValidation?.response(form, response)) return;
          const message = response.headers.get("content-type")?.startsWith("text/plain") ? await response.text() : "";
          showError(message.trim() || form.dataset.networkError);
          return;
        }
        window.location.assign(response.url);
      } catch { showError(form.dataset.networkError); }
      finally { progress.hidden = true; submit.disabled = false; submit.removeAttribute('aria-busy'); }
    });
  });
  const previewDialog = document.getElementById('announcement-preview');
  if (previewDialog) {
    const image = previewDialog.querySelector('[data-preview-image]');
    const status = previewDialog.querySelector('[data-preview-status]');
    image.addEventListener('load', () => { image.hidden = false; status.hidden = true; });
    image.addEventListener('error', () => {
      if (!image.hasAttribute("src")) return;
      status.classList.add('failed');
      status.textContent = status.dataset.failed;
    });
    document.querySelectorAll('[data-announcement-preview]').forEach((link) => {
      link.addEventListener('click', (event) => {
        event.preventDefault();
        image.hidden = true;
        status.hidden = false;
        status.classList.remove('failed');
        status.textContent = status.dataset.loading;
        image.src = link.href;
        image.alt = link.dataset.previewName;
        previewDialog.showModal();
      });
    });
    previewDialog.addEventListener('close', () => { image.removeAttribute('src'); });
  }
})();
