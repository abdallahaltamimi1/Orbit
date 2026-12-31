/* Create Lesson: the one-line summaries of the dialogs, their errors, and the button of the recent requests.
   The fields, the lists and the checks belong to lesson-forms.js. The preview of the phases belongs to shared/stage-six/lesson-form.js. */
(function () {
  "use strict";
  const form = document.getElementById("tl-form"), tiles = document.querySelector(".tl-tiles");
  if (!form || !tiles) return;
  const words = tiles.dataset;
  const separator = document.documentElement.lang === "ar" ? "، " : ", ";
  const fill = (template, ...values) => template.replace(/\{(\d)\}/g, (_, i) => values[+i]);
  const chosen = name => [...form.querySelectorAll(`[name="${name}"]:checked`)].map(box => box.closest("label").textContent.trim());
  const value = name => (form.elements[name]?.value || "").trim();
  let phases = 0;   // how many phases the last preview has; 0 while there is none

  function strategy() {
    if (form.querySelector("[name=StrategyMode]:checked")?.value !== "manual") return words.recommend;
    const names = [...chosen("Strategies"), value("CustomStrategy")].filter(Boolean);
    if (!names.length) return words.none;
    return names.slice(0, 2).join(separator) + (names.length > 2 ? " " + fill(words.more, names.length - 2) : "");
  }
  const summaries = {
    strategy,
    components: () => { const count = chosen("Components").length; return count ? fill(words.components, count) : words.none; },
    phases: () => phases ? fill(words.phases, phases, value("DurationMinutes")) : fill(words.minutes, value("DurationMinutes") || "0")
  };

  const optional = document.querySelector('[data-tl-tile="more"] [data-tl-summary]'), nothing = optional.textContent;
  function show() {
    for (const [name, summary] of Object.entries(summaries)) {
      const tile = tiles.querySelector(`[data-tl-tile="${name}"]`), line = tile.querySelector("[data-tl-summary]"), text = summary();
      if (line.textContent !== text) line.textContent = text;
      // An error inside a closed dialog is repeated on the page, so it is never hidden from the teacher.
      const inside = [...document.querySelectorAll(`#tl-dialog-${name} .o-error`)].find(error => !error.hidden && error.textContent.trim());
      const outside = tile.querySelector("[data-tl-tile-error]");
      outside.hidden = !inside;
      outside.textContent = inside ? inside.textContent : "";
      tile.classList.toggle("is-invalid", !!inside);
    }
    const filled = [value("LearningObjectives"), value("AvailableResources"), value("Instructions")].filter(Boolean).join(" · ");
    optional.textContent = filled || nothing;
  }

  form.addEventListener("input", show);
  form.addEventListener("change", event => {
    // A choice answers the error about it.
    if (["Strategies", "StrategyMode", "CustomStrategy"].includes(event.target.name)) document.getElementById("tl-strategy-error").hidden = true;
    show();
  });
  form.addEventListener("click", event => { if (event.target.closest("[data-tl-chips]")) show(); });
  form.addEventListener("submit", () => setTimeout(show));   // after lesson-forms.js has checked the fields
  form.addEventListener("orbit:phases", event => { phases = event.detail; show(); });
  // Enter in a text field of a dialog closes the dialog. It must not start a generation.
  form.addEventListener("keydown", event => {
    const dialog = event.target.closest("dialog");
    if (event.key !== "Enter" || !dialog || event.target.tagName !== "INPUT") return;
    event.preventDefault();
    window.OrbitUI?.close(dialog);
  });
  show();
})();
