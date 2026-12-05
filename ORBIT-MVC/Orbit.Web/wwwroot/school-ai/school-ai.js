/* School AI workspace behaviour (Phase 5.2.4). Two small jobs, both purely cosmetic - the server re-checks everything:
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
