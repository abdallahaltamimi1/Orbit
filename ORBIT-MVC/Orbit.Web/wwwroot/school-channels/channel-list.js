/* School channels list: checks the "Create school channel" form before it is sent.
   The server still validates everything (name, sections of one subject, duplicates); this only explains mistakes early,
   next to the field, without losing what the teacher typed. Opening the dialog and the async submit are the shared
   orbit-ui.js behaviours (data-o-open, data-o-async). */
(() => {
  "use strict";
  const form = document.querySelector("form[data-sc-create]");
  if (!form) return;

  const nameInput = form.querySelector("#sc-name");
  const nameError = form.querySelector("#sc-name-error");
  const targets = form.querySelector(".sc-targets");
  const targetsError = form.querySelector("#sc-sections-error");

  function showError(field, errorElement, message) {
    errorElement.textContent = message;
    errorElement.hidden = !message;
    if (message) field.setAttribute("aria-invalid", "true");
    else field.removeAttribute("aria-invalid");
  }

  // Returns the first problem with the chosen sections, or "" when the choice is valid.
  function sectionsProblem() {
    const checked = [...form.querySelectorAll('input[name="assignmentIds"]:checked')];
    if (checked.length === 0) return form.dataset.msgSections;
    const groups = new Set(checked.map((box) => box.dataset.scGroup));
    if (groups.size > 1) return form.dataset.msgOneSubject;   // one subject, one school, one year per channel
    return "";
  }

  // Runs before the shared async submit (which skips a submit whose default was prevented).
  form.addEventListener("submit", (event) => {
    const nameMessage = nameInput.value.trim() ? "" : form.dataset.msgName;
    const sectionsMessage = sectionsProblem();
    showError(nameInput, nameError, nameMessage);
    showError(targets, targetsError, sectionsMessage);
    if (nameMessage || sectionsMessage) {
      event.preventDefault();
      (nameMessage ? nameInput : targets.querySelector("input")).focus();
    }
  });

  // Clear a message as soon as the field is corrected.
  nameInput.addEventListener("input", () => { if (nameInput.value.trim()) showError(nameInput, nameError, ""); });
  targets.addEventListener("change", () => { if (!targetsError.hidden) showError(targets, targetsError, sectionsProblem()); });
})();
