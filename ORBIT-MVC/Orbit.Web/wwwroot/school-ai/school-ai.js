/* School AI workspace behaviour (Phase 5.2.4). Small jobs, all purely cosmetic - the server re-checks everything:
   1. the "add source" form: show the right explanation for the chosen classification, and the curriculum field only for
      learning material (policies and instructions are not linked to the curriculum);
   2. the processing table: while a file is still queued or running, ask the server for a fresh table every few seconds, and
      reload the page once everything has finished so the new versions and counters appear. */
(() => {
  "use strict";

  const needsCurriculum = (kind) => kind === "CurriculumResource" || kind === "EducationalMaterial";

  document.querySelectorAll("[data-school-ai-kind]").forEach((select) => {
    const form = select.closest("form");
    if (!form) return;
    const field = form.querySelector("[data-school-ai-curriculum-field]");
    const node = form.querySelector("[data-school-ai-node]");
    const hints = form.querySelectorAll("[data-school-ai-kind-hint]");

    const update = () => {
      hints.forEach((hint) => { hint.hidden = hint.dataset.schoolAiKindHint !== select.value; });
      if (!field || !node) return;
      const show = needsCurriculum(select.value);
      field.hidden = !show;
      node.disabled = !show;      // a disabled field is not sent, so a policy never carries a curriculum item
      node.required = show;
    };

    select.addEventListener("change", update);
    // The dialog helper resets the form each time it opens, so refresh the visible parts afterwards.
    form.closest("dialog")?.addEventListener("orbit:open", update);
    update();
  });

  // 3. "Who can access this knowledge?": the classification only SUGGESTS a starting choice (until the manager changes a box),
  //    and a form with no group chosen is not sent. The server refuses an empty or unknown audience anyway.
  const defaultAudience = (kind) => needsCurriculum(kind) ? ["Management", "Teachers", "Students"] : ["Management", "Teachers"];

  document.querySelectorAll("[data-school-ai-audience]").forEach((group) => {
    const form = group.closest("form");
    const boxes = [...group.querySelectorAll("[data-school-ai-audience-box]")];
    const error = group.querySelector("[data-school-ai-audience-error]");
    const suggest = group.querySelector("[data-school-ai-audience-suggest]");
    const kind = form?.querySelector("[data-school-ai-kind]");
    let touched = false;

    const applyDefault = () => {
      if (!kind || touched) return;
      const wanted = defaultAudience(kind.value);
      boxes.forEach((box) => { box.checked = wanted.includes(box.dataset.schoolAiAudienceBox); });
      if (suggest && kind.value) {
        const names = boxes.filter((box) => box.checked).map((box) => box.nextElementSibling.textContent.trim());
        suggest.textContent = suggest.dataset.template.replace("{0}", names.join(", "));
        suggest.hidden = false;
      } else if (suggest) suggest.hidden = true;
    };

    boxes.forEach((box) => box.addEventListener("change", () => { touched = true; if (error) error.hidden = boxes.some((b) => b.checked); }));
    kind?.addEventListener("change", applyDefault);
    // The dialog helper resets the form each time it opens: start again from the suggestion.
    form?.closest("dialog")?.addEventListener("orbit:open", () => { touched = false; if (error) error.hidden = true; applyDefault(); });
    // Capture phase: runs before the shared "send in the background" handler, which must not send an empty audience.
    form?.addEventListener("submit", (event) => {
      if (boxes.some((box) => box.checked)) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      if (error) error.hidden = false;
      boxes[0]?.focus();
    }, true);
    applyDefault();
  });

  // 4. Learning materials: only the classes of the chosen year and grade can be ticked. A hidden class is switched off, so it is never sent.
  document.querySelectorAll("[data-material-place]").forEach((place) => {
    const form = place.closest("form");
    const classes = form?.querySelector("[data-material-sections]");
    if (!classes) return;
    const year = place.querySelector("[data-material-year]");
    const grade = place.querySelector("[data-material-grade]");
    const update = () => {
      let any = false;
      classes.querySelectorAll("[data-grade]").forEach((label) => {
        const fits = label.dataset.year === year.value && label.dataset.grade === grade.value;
        label.hidden = !fits;
        label.querySelector("input").disabled = !fits;
        any ||= fits;
      });
      classes.hidden = !any;
    };
    [year, grade].forEach((select) => select.addEventListener("change", update));
    form.closest("dialog")?.addEventListener("orbit:open", update);
    update();
  });

  document.querySelectorAll("[data-school-ai-jobs]").forEach((box) => {
    const isBusy = () => box.querySelector("[data-jobs-active='true']") !== null;
    if (!isBusy()) return;

    const timer = setInterval(async () => {
      try {
        const response = await fetch(box.dataset.schoolAiJobs, { credentials: "same-origin", headers: { "X-Requested-With": "XMLHttpRequest" } });
        if (!response.ok) { clearInterval(timer); return; }
        box.innerHTML = await response.text();   // HTML rendered by our own server (all values encoded there)
        if (!isBusy()) {
          clearInterval(timer);
          if (!document.querySelector("dialog[open]")) location.reload();
        }
      } catch { /* the connection may blip; the next tick tries again */ }
    }, 4000);
  });
})();
