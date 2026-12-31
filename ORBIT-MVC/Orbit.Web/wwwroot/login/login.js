// Login page: clear messages in the language of the page and one request per click. The rules are those of the inputs
// themselves; the server checks everything again, and without this script the browser shows its own messages.
(() => {
  "use strict";
  const form = document.getElementById("loginForm");
  const button = document.getElementById("loginButton");
  const fields = [
    { input: document.getElementById("email"), message: document.getElementById("emailMessage"), missing: form.dataset.emailRequired, wrong: form.dataset.emailInvalid },
    { input: document.getElementById("password"), message: document.getElementById("passwordMessage"), missing: form.dataset.passwordRequired },
  ];
  form.noValidate = true;

  function check({ input, message, missing, wrong }) {
    const text = input.validity.valid ? "" : input.validity.valueMissing ? missing : wrong ?? missing;
    message.textContent = text;
    if (text) input.setAttribute("aria-invalid", "true");
    else input.removeAttribute("aria-invalid");
    return !text;
  }

  // Correct a marked field while typing, but never complain before the first attempt.
  for (const field of fields) field.input.addEventListener("input", () => { if (field.input.hasAttribute("aria-invalid")) check(field); });

  form.addEventListener("submit", (event) => {
    const wrong = fields.filter((field) => !check(field));
    if (wrong.length || button.getAttribute("aria-busy") === "true") {
      event.preventDefault();
      wrong[0]?.input.focus();
      return;
    }
    button.setAttribute("aria-busy", "true");
  });
  // Coming back with the browser's back button must not leave the button waiting.
  window.addEventListener("pageshow", () => button.removeAttribute("aria-busy"));

  const refused = document.getElementById("loginMessage");
  if (refused.classList.contains("validation-summary-errors")) refused.focus();
})();
