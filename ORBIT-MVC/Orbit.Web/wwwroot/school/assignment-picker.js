(() => {
  const dialog = document.getElementById("assign-add");
  if (!dialog) return;
  const form = dialog.querySelector("form");
  const subjects = [...form.querySelectorAll("[data-subject]")];
  const grades = [...form.querySelectorAll("[data-grade]")].map(box => {
    const panel = document.getElementById(box.getAttribute("aria-controls"));
    return { box, panel, sections: [...panel.querySelectorAll("[data-section]")] };
  });
  const reduce = matchMedia("(prefers-reduced-motion: reduce)");
  const occupied = new Map(JSON.parse(form.dataset.occupied).map(row =>
    [row.SubjectId + ":" + row.SectionId, row.Own ? form.dataset.own : form.dataset.taken]));
  const selected = new Map();
  const preview = form.querySelector(".ap-preview");
  const count = form.querySelector("[data-count]");
  const submit = form.querySelector('[type="submit"]');
  let subject;

  function key(box) {
    return subject.dataset.subject + ":" + box.dataset.section;
  }

  function pulse(node) {
    if (!reduce.matches) node.animate([{ transform: "scale(.95)" }, { transform: "scale(1)" }], { duration: 170 });
  }

  // Keep selections for other subjects in the same batch when changing the visible subject.
  function choose(box, checked) {
    const id = key(box);
    if (occupied.has(id)) return;
    if (checked) selected.set(id, subject.textContent.trim() + " · " + box.dataset.label);
    else selected.delete(id);
  }

  function summary() {
    const previous = Number(count.textContent);
    const total = String(selected.size);
    count.textContent = total;
    form.elements.TargetCount.value = total;
    form.querySelector("[data-total]").textContent = total;
    if (previous !== selected.size) pulse(count);
    submit.disabled = !selected.size;
    form.querySelector("[data-empty]").hidden = selected.size > 0;
    form.querySelector("[data-ap-clear]").disabled = !selected.size && !grades.some(g => g.box.checked);
    const chips = document.createDocumentFragment();
    for (const [id, label] of selected) {
      const field = document.createElement("input");
      field.type = "hidden";
      field.name = "Targets";
      field.value = id;
      const remove = document.createElement("button");
      remove.type = "button";
      remove.className = "o-chip ap-remove";
      remove.textContent = label + " ×";
      remove.setAttribute("aria-label", form.dataset.remove + " " + label);
      remove.onclick = () => {
        const next = [...preview.querySelectorAll("button")].indexOf(remove);
        selected.delete(id);
        refresh();
        const remaining = preview.querySelectorAll("button");
        (remaining[next] || remaining[next - 1] || subject).focus();
      };
      chips.append(field, remove);
    }
    preview.replaceChildren(chips);
    if (selected.size > previous) preview.scrollTop = preview.scrollHeight;
  }

  function refresh() {
    for (const button of subjects) button.setAttribute("aria-pressed", String(button === subject));
    let available = false;
    for (const { box, panel, sections } of grades) {
      panel.hidden = !box.checked;
      let free = 0, picked = 0;
      for (const section of sections) {
        const note = occupied.get(key(section));
        const tile = section.closest("label");
        section.checked = selected.has(key(section));
        section.disabled = Boolean(note);
        tile.classList.toggle("is-taken", section.disabled);
        tile.querySelector(".o-tile-note").textContent = note || "";
        if (!note) free++;
        if (section.checked) picked++;
      }
      available ||= picked < free;
      box.closest("label").querySelector(".o-tile-badge").textContent = picked + " / " + free;
      const toggle = panel.querySelector("[data-ap-group]");
      toggle.disabled = free === 0;
      toggle.textContent = form.querySelector(picked && picked === free ? "[data-ap-clear]" : "[data-ap-all]").textContent.trim();
    }
    form.querySelector("[data-ap-all]").disabled = !available;
    summary();
  }

  for (const button of subjects) button.onclick = () => {
    subject = button;
    for (const grade of grades) {
      if (grade.sections.some(section => selected.has(key(section)))) grade.box.checked = true;
    }
    refresh();
    pulse(button);
  };
  for (const { box, panel, sections } of grades) {
    box.onchange = () => {
      if (!box.checked) sections.forEach(section => choose(section, false));
      pulse(box.closest("label"));
      refresh();
    };
    for (const section of sections) section.onchange = () => {
      choose(section, section.checked);
      pulse(section.closest("label"));
      refresh();
    };
    panel.querySelector("[data-ap-group]").onclick = () => {
      const add = sections.some(s => !s.disabled && !s.checked);
      sections.forEach(s => choose(s, add));
      refresh();
    };
  }
  form.querySelector("[data-ap-all]").onclick = () => {
    for (const { box, sections } of grades) {
      box.checked = true;
      sections.forEach(s => choose(s, true));
    }
    refresh();
  };
  form.querySelector("[data-ap-clear]").onclick = () => {
    selected.clear();
    grades.forEach(g => g.box.checked = false);
    refresh();
  };
  dialog.addEventListener("orbit:open", () => {
    selected.clear();
    subject = subjects[0];
    grades[0].box.checked = true;
    refresh();
    form.querySelector(".o-modal-b").scrollTop = 0;
  });

  // Shared async forms own the request, error display and success toast.
  form.addEventListener("submit", event => {
    if (form.inert || !selected.size) { event.preventDefault(); return; }
    form.inert = true;
    form.setAttribute("aria-busy", "true");
  });
  dialog.addEventListener("cancel", event => { if (form.inert) event.preventDefault(); });
  form.addEventListener("orbit:restore", () => {
    form.inert = false;
    form.removeAttribute("aria-busy");
    form.querySelector(".o-modal-b").scrollTop = 0;
  });
})();
