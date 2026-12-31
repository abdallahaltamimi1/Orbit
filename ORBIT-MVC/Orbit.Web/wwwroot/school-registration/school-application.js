// School application form: shows the fields of the chosen school type, checks files before upload, and drives the registration steps.
(() => {
  "use strict";
  const form = document.getElementById("school-register-form") || document.getElementById("school-application-form");
  if (!form) return;
  const type = form.elements.SchoolType;
  const files = [...form.querySelectorAll('input[type="file"]')];
  const validFile = input => !input.files[0] ||
    (input.accept.split(",").includes(input.files[0].type) && input.files[0].size > 0 && input.files[0].size <= 5 * 1024 * 1024);

  function showType() {
    const kind = type.value === "Public" ? "government" : "licensed";
    for (const part of form.querySelectorAll('[data-for-type]:not([data-for-type="all"])')) {
      part.hidden = part.dataset.forType !== kind;
      for (const control of part.querySelectorAll("input")) control.disabled = part.hidden;
    }
  }
  type.addEventListener("change", showType);
  for (const input of files) input.addEventListener("change", () => {
    input.setCustomValidity(validFile(input) ? "" : form.dataset.fileInvalid);
    input.reportValidity();
  });
  showType();

  const steps = [...form.querySelectorAll(".wizard-step")];
  if (steps.length === 0) return;
  const indicators = [...document.querySelectorAll("[data-step-indicator]")];
  const back = document.getElementById("wizard-back");
  const next = document.getElementById("wizard-next");
  const submit = document.getElementById("wizard-submit");
  const error = document.getElementById("wizard-error");
  let current = 1;

  function message(text) {
    error.textContent = text;
    error.hidden = !text;
  }
  function go(step, focus = false) {
    current = step;
    steps.forEach(fieldset => fieldset.hidden = Number(fieldset.dataset.step) !== step);
    indicators.forEach(item => {
      if (Number(item.dataset.stepIndicator) === step) item.setAttribute("aria-current", "step");
      else item.removeAttribute("aria-current");
    });
    back.hidden = step === 1;
    next.hidden = step === 4;
    submit.hidden = step !== 4;
    message("");
    if (step === 4) review();
    if (focus) {
      const legend = steps[step - 1].querySelector("legend");
      legend.tabIndex = -1;
      legend.focus();
    }
  }
  form.addEventListener("orbit:reveal-error", event => {
    const pane = event.target.closest(".wizard-step");
    if (pane) go(Number(pane.dataset.step));
  });
  function validate(step) {
    if (window.OrbitValidation) return window.OrbitValidation.validate(form, steps[step - 1]);
    if (step === 3 && form.elements.password.value !== form.elements.confirmPassword.value) {
      go(3);
      message(form.dataset.passwordMismatch);
      form.elements.confirmPassword.focus();
      return false;
    }
    const invalid = [...steps[step - 1].querySelectorAll("input, select")].find(control => !control.checkValidity());
    if (!invalid) return true;
    go(step);
    message(invalid.validity.customError ? invalid.validationMessage : form.dataset.required);
    invalid.reportValidity();
    return false;
  }
  function review() {
    for (const item of form.querySelectorAll("[data-review]")) {
      const control = form.elements[item.dataset.review];
      item.textContent = control.type === "file" ? control.files[0]?.name || form.dataset.noFile :
        control.tagName === "SELECT" ? control.selectedOptions[0]?.textContent || "—" : control.value || "—";
    }
  }
  next.addEventListener("click", () => { if (validate(current)) go(current + 1, true); });
  back.addEventListener("click", () => go(current - 1, true));
  form.addEventListener("input", () => message(""));
  form.addEventListener("submit", event => {
    for (let step = 1; step <= 3; step++) {
      if (!validate(step)) { event.preventDefault(); return; }
    }
    if (current !== 4) { event.preventDefault(); go(4, true); }
  });
  go(Number(form.dataset.initialStep) || 1);
})();
