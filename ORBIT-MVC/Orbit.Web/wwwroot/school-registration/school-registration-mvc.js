(() => {
  "use strict";
  const form = document.getElementById("school-register-form");
  if (!form) return;
  const steps = [...form.querySelectorAll(".wizard-step")];
  const indicators = [...document.querySelectorAll("[data-step-indicator]")];
  const back = document.getElementById("wizard-back");
  const next = document.getElementById("wizard-next");
  const submit = document.getElementById("wizard-submit");
  const error = document.getElementById("wizard-error");
  const logo = form.elements.Logo;
  const preview = document.getElementById("school-logo-preview");
  const logoName = document.getElementById("school-logo-name");
  let current = 1;
  let previewUrl;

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
  function validLogo() {
    const file = logo.files[0];
    return !file || (["image/png", "image/jpeg", "image/webp"].includes(file.type) && file.size > 0 && file.size <= 5 * 1024 * 1024);
  }
  function validate(step) {
    if (step === 2 && !validLogo()) {
      go(2);
      message(form.dataset.logoInvalid);
      logo.focus();
      return false;
    }
    if (step === 3 && form.elements.password.value !== form.elements.confirmPassword.value) {
      go(3);
      message(form.dataset.passwordMismatch);
      form.elements.confirmPassword.focus();
      return false;
    }
    const invalid = [...steps[step - 1].querySelectorAll("input, select, textarea")].find(control => !control.checkValidity());
    if (invalid) {
      go(step);
      message(form.dataset.required);
      invalid.reportValidity();
      return false;
    }
    return true;
  }
  function review() {
    for (const item of form.querySelectorAll("[data-review]")) {
      const name = item.dataset.review;
      item.textContent = name === "Logo" ? (logo.files[0]?.name || form.dataset.noLogo) :
        name === "SchoolType" ? (form.elements.SchoolType.selectedOptions[0]?.textContent || "—") :
        (form.elements[name]?.value || "—");
    }
  }
  next.addEventListener("click", () => { if (validate(current)) go(current + 1, true); });
  back.addEventListener("click", () => go(current - 1, true));
  logo.addEventListener("change", () => {
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    const file = logo.files[0];
    logoName.textContent = file?.name || form.dataset.noLogo;
    preview.hidden = !file || !validLogo();
    if (!preview.hidden) {
      previewUrl = URL.createObjectURL(file);
      preview.src = previewUrl;
    }
    message(validLogo() ? "" : form.dataset.logoInvalid);
  });
  form.addEventListener("submit", event => {
    for (let step = 1; step <= 3; step++) {
      if (!validate(step)) { event.preventDefault(); return; }
    }
    if (current !== 4) { event.preventDefault(); go(4, true); }
  });
  window.addEventListener("pagehide", () => { if (previewUrl) URL.revokeObjectURL(previewUrl); });
  go(Number(form.dataset.initialStep) || 1);
})();
