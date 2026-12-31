(() => {
  const search = document.querySelector("#subject-search");
  const filter = document.querySelector("#subject-filter");
  const cards = [...document.querySelectorAll(".subject-card")];
  const noMatch = document.querySelector("#subjects-no-match");
  const applyFilter = () => {
    const term = search?.value.trim().toLocaleLowerCase() || "";
    let visible = 0;
    for (const card of cards) {
      const matches = card.dataset.subjectName.toLocaleLowerCase().includes(term) &&
        (filter.value === "all" || filter.value === card.dataset.subjectType ||
          filter.value === card.dataset.subjectStatus);
      card.hidden = !matches;
      if (matches) visible++;
    }
    if (noMatch) noMatch.hidden = visible > 0;
  };
  search?.addEventListener("input", applyFilter);
  filter?.addEventListener("change", applyFilter);

  const addDialog = document.querySelector("#subject-add");
  const tabs = [...addDialog.querySelectorAll('[role="tab"]')];
  const showTab = (tab, focus = false) => {
    for (const item of tabs) {
      const selected = item === tab;
      item.setAttribute("aria-selected", String(selected));
      item.tabIndex = selected ? 0 : -1;
      document.getElementById(item.getAttribute("aria-controls")).hidden = !selected;
    }
    if (focus) tab.focus();
  };
  tabs.forEach((tab, index) => {
    tab.addEventListener("click", () => showTab(tab));
    tab.addEventListener("keydown", (event) => {
      if (!["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
      event.preventDefault();
      const step = event.key === "ArrowRight" ? 1 : -1;
      const next = event.key === "Home" ? 0 : event.key === "End" ? tabs.length - 1 :
        (index + step + tabs.length) % tabs.length;
      showTab(tabs[next], true);
    });
  });
  const catalogSearch = document.querySelector("#catalog-search");
  const choices = [...document.querySelectorAll(".subjects-choice")];
  const selected = document.querySelector("#catalog-selected");
  const save = document.querySelector("#catalog-save");
  const updateSelected = () => {
    const count = choices.filter(choice => choice.querySelector("input").checked).length;
    selected.textContent = count + " " + selected.dataset.label;
    save.disabled = count === 0;
  };
  catalogSearch.addEventListener("input", () => {
    const term = catalogSearch.value.trim().toLocaleLowerCase();
    for (const choice of choices)
      choice.hidden = !choice.dataset.search.toLocaleLowerCase().includes(term);
  });
  document.querySelector("#catalog-select-all").addEventListener("click", () => {
    for (const choice of choices) {
      const box = choice.querySelector("input");
      if (!choice.hidden && !box.disabled) box.checked = true;
    }
    updateSelected();
  });
  document.querySelector("#catalog-clear").addEventListener("click", () => {
    for (const choice of choices) choice.querySelector("input").checked = false;
    updateSelected();
  });
  addDialog.addEventListener("change", updateSelected);
  addDialog.addEventListener("orbit:open", () => {
    showTab(tabs[0]);
    catalogSearch.value = "";
    for (const choice of choices) { choice.hidden = false; choice.querySelector("input").checked = false; }
    updateSelected();
  });

  const details = document.querySelector("#subject-details");
  const editButton = document.querySelector("#subject-edit-toggle");
  const editForm = document.querySelector("#subject-edit-form");
  document.addEventListener("click", (event) => {
    const card = event.target.closest(".subject-card-main")?.closest(".subject-card");
    if (!card) return;
    editButton.hidden = card.dataset.subjectType !== "custom" || addDialog.querySelector("#subject-custom-panel button[type=submit]").disabled;
    editForm.hidden = true;
  }, true);
  // Reuse the details opener so version, permissions, and confirmation stay on the existing forms.
  document.querySelector("#subjects-grid")?.addEventListener("click", event => {
    const item = event.target.closest("[data-subject-action]");
    if (!item) return;
    item.closest(".subject-card").querySelector(".subject-card-main").click();
    if (item.dataset.subjectAction === "edit" && !editButton.hidden) editButton.click();
    if (item.dataset.subjectAction === "status") details.querySelector("#subject-status-form button[type=submit]").focus();
  });
  editButton.addEventListener("click", () => {
    editForm.hidden = !editForm.hidden;
    if (!editForm.hidden) editForm.querySelector("input[name=Name]").focus();
  });
  details.addEventListener("close", () => { editForm.hidden = true; });
})();
