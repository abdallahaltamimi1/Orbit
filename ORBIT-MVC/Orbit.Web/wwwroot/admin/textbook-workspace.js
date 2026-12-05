(() => {
  "use strict";
  const query = new URLSearchParams(location.search);
  if (query.get("edit") === "1") document.querySelector("#source-edit")?.showModal();
  const structure = document.querySelector("[data-tx-structure]");
  if (structure) {
    const search = structure.querySelector("[data-tx-tree-search]");
    const rows = [...structure.querySelectorAll("[data-tx-tree-row]")];
    search.addEventListener("input", () => {
      const term = search.value.trim().toLocaleLowerCase();
      let count = 0;
      for (const row of rows) {
        row.hidden = !row.dataset.text.toLocaleLowerCase().includes(term);
        if (!row.hidden) count++;
      }
      const empty = structure.querySelector("[data-tx-tree-empty]");
      if (empty) empty.hidden = count !== 0;
    });
  }
  const page = document.querySelector("[data-tx-workspace]");
  if (!page) return;

  const cards = [...page.querySelectorAll("[data-tx-book]")];
  const search = page.querySelector("[data-tx-search]");
  const grade = page.querySelector("[data-tx-grade]");
  const subject = page.querySelector("[data-tx-subject]");
  const status = page.querySelector("[data-tx-status]");
  const noMatch = page.querySelector("[data-tx-no-match]");
  const filter = () => {
    const term = search.value.trim().toLocaleLowerCase();
    let shown = 0;
    for (const card of cards) {
      const text = `${card.dataset.title} ${card.dataset.path}`.toLocaleLowerCase();
      const matches = text.includes(term) && (!grade.value || card.dataset.grade === grade.value) &&
        (!subject.value || card.dataset.subject === subject.value) &&
        (!status.value || card.dataset.status === status.value);
      card.hidden = !matches;
      if (matches) shown++;
    }
    if (noMatch) noMatch.hidden = shown !== 0;
  };
  [search, grade, subject, status].forEach(control => control.addEventListener("input", filter));

  const dialog = document.querySelector("[data-tx-wizard]");
  if (query.get("add") === "1") dialog.showModal();
  const form = dialog.querySelector("form");
  const kinds = ["Country", "Curriculum", "Edition", "Grade", "Subject"];
  const emptyId = "00000000-0000-0000-0000-000000000000";
  const selects = kinds.map(kind => dialog.querySelector(`[data-tx-select="${kind}"]`));
  const searches = kinds.map(kind => dialog.querySelector(`[data-tx-choice-search="${kind}"]`));
  const panels = [...dialog.querySelectorAll("[data-tx-step]")];
  const back = dialog.querySelector("[data-tx-back]");
  const next = dialog.querySelector("[data-tx-next]");
  const save = dialog.querySelector("[data-tx-save]");
  let step = 1;

  function syncChoices(start = 0) {
    for (let index = start; index < selects.length; index++) {
      const select = selects[index];
      const parent = index === 0 ? null : selects[index - 1].value;
      const search = searches[index];
      const available = [...select.options].filter(option => option.dataset.parent !== undefined &&
        (index === 0 || option.dataset.parent === parent)).length;
      search.hidden = available <= 5;
      if (search.hidden) search.value = "";
      const term = search.value.trim().toLocaleLowerCase();
      for (const option of select.options) {
        if (!option.value || option.dataset.new) continue;
        option.hidden = (index > 0 && option.dataset.parent !== parent) ||
          (term && !option.textContent.toLocaleLowerCase().includes(term) && option.value !== select.value);
        option.disabled = option.hidden;
      }
      if (select.selectedOptions[0]?.disabled) select.value = "";
      const newFields = select.closest(".tx-choice").querySelector(".tx-new-fields");
      const isNew = select.value === emptyId;
      newFields.hidden = !isNew;
      newFields.querySelectorAll("input").forEach(input => { input.required = isNew; });
      select.disabled = index > 0 && !parent;
    }
  }
  selects.forEach((select, index) => select.addEventListener("change", () => {
    for (let later = index + 1; later < selects.length; later++) {
      selects[later].value = "";
      searches[later].value = "";
    }
    syncChoices(index);
  }));
  searches.forEach((search, index) => search.addEventListener("input", () => syncChoices(index)));
  syncChoices();

  function showStep(value) {
    step = value;
    panels.forEach(panel => { panel.hidden = Number(panel.dataset.txStep) !== step; });
    dialog.querySelectorAll("[data-tx-indicator]").forEach(item => {
      const number = Number(item.dataset.txIndicator);
      item.toggleAttribute("aria-current", number === step);
      if (number === step) item.setAttribute("aria-current", "step");
      item.dataset.complete = number < step ? "true" : "false";
    });
    back.hidden = step === 1;
    next.hidden = step === 3;
    save.hidden = step !== 3;
    panels[step - 1].querySelector("h3").setAttribute("tabindex", "-1");
    panels[step - 1].querySelector("h3").focus();
  }
  function validPanel(panel) {
    for (const control of panel.querySelectorAll("input, select")) {
      if (control.disabled || control.checkValidity()) continue;
      control.reportValidity();
      return false;
    }
    return true;
  }
  function labelOf(select) {
    if (select.value === emptyId) {
      const fields = select.closest(".tx-choice").querySelectorAll(".tx-new-fields input");
      return document.documentElement.dir === "rtl" ? fields[0].value.trim() : fields[1].value.trim();
    }
    return select.selectedOptions[0]?.textContent.trim() || "";
  }
  function review() {
    const details = dialog.querySelector("[data-tx-review]");
    details.replaceChildren();
    for (const select of selects) {
      const term = document.createElement("dt");
      term.textContent = select.closest(".tx-choice").querySelector("label").textContent.trim();
      const value = document.createElement("dd");
      value.textContent = labelOf(select);
      details.append(term, value);
    }
    for (const name of ["semester", "bookType", "language", "title", "publisher"]) {
      const control = form.elements.namedItem(name);
      if (!control?.value) continue;
      const term = document.createElement("dt");
      term.textContent = control.closest("label")?.firstChild?.textContent?.trim() || name;
      const value = document.createElement("dd");
      value.textContent = control.selectedOptions?.[0]?.textContent.trim() || control.value;
      details.append(term, value);
    }
    const list = dialog.querySelector("[data-tx-node-plan]");
    list.replaceChildren();
    for (const select of selects) {
      const item = document.createElement("li");
      item.textContent = `${labelOf(select)} — ${select.value === emptyId ? dialog.dataset.txCreate : dialog.dataset.txReuse}`;
      list.append(item);
    }
  }
  next.addEventListener("click", () => {
    if (!validPanel(panels[step - 1])) return;
    if (step === 1 && !form.elements.namedItem("title").value.trim()) {
      form.elements.namedItem("title").value = `${labelOf(selects[4])} — ${labelOf(selects[3])}`;
    }
    if (step === 2) review();
    showStep(Math.min(3, step + 1));
  });
  back.addEventListener("click", () => showStep(Math.max(1, step - 1)));
  dialog.addEventListener("close", () => showStep(1));

  const drop = dialog.querySelector("[data-tx-drop]");
  const file = dialog.querySelector("#tx-file");
  const output = dialog.querySelector("[data-tx-file]");
  file.addEventListener("change", () => { output.textContent = file.files[0]?.name || ""; });
  ["dragenter", "dragover"].forEach(type => drop.addEventListener(type, event => {
    event.preventDefault();
    drop.classList.add("dragging");
  }));
  ["dragleave", "drop"].forEach(type => drop.addEventListener(type, event => {
    event.preventDefault();
    drop.classList.remove("dragging");
  }));
  drop.addEventListener("drop", event => {
    if (!event.dataTransfer?.files.length) return;
    file.files = event.dataTransfer.files;
    file.dispatchEvent(new Event("change"));
  });
})();
