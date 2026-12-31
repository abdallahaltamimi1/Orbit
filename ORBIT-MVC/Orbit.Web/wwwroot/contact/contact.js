(() => {
  "use strict";
  const form = document.getElementById("contact-form");
  if (!form) return;

  const { name, email, message } = form.elements;
  const fields = [name, email, message];
  const count = document.getElementById("contact-count");
  const status = document.getElementById("contact-status");
  const submit = form.querySelector('[type="submit"]');
  const submitLabel = submit.querySelector(".contact-submit__label");
  const sendText = submitLabel.textContent;
  const receipt = document.querySelector(".letter-receipt");

  function updateCount() {
    count.textContent = `${message.value.length} / ${message.maxLength}`;
  }

  function validate(field) {
    const value = field.value.trim();
    let error = "";
    if (!value) error = field.dataset.empty;
    else if (value.length > field.maxLength) error = field.dataset.long || field.dataset.invalid;
    else if (value.length < field.minLength || !field.validity.valid) error = field.dataset.invalid;

    field.setAttribute("aria-invalid", String(Boolean(error)));
    document.getElementById(`${field.id}-error`).textContent = error;
    return !error;
  }

  for (const field of fields) {
    field.addEventListener("blur", () => validate(field));
    field.addEventListener("input", () => {
      if (field.hasAttribute("aria-invalid")) validate(field);
      status.textContent = "";
    });
  }
  message.addEventListener("input", updateCount);
  window.addEventListener("pageshow", updateCount);

  function unavailableMessage() {
    status.textContent = form.dataset.unavailable + " ";
    const email = document.createElement("a");
    email.href = "mailto:abdullahaltamimi300@gmail.com";
    email.textContent = "abdullahaltamimi300@gmail.com";
    status.append(email);
  }

  // Keep the submitted draft intact until the server accepts it.
  function setPending(pending) {
    form.setAttribute("aria-busy", String(pending));
    for (const field of fields) field.readOnly = pending;
    submit.disabled = pending;
    submitLabel.textContent = pending ? submit.dataset.sending : sendText;
  }

  receipt.querySelector("button").addEventListener("click", () => {
    receipt.hidden = true;
    form.hidden = false;
    name.focus();
  });

  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (submit.disabled) return;
    const invalid = fields.filter(field => !validate(field));
    if (invalid.length) {
      invalid[0].focus();
      return;
    }

    const endpoint = window.OrbitConfig?.contactEndpoint;
    if (!endpoint) {
      unavailableMessage();
      return;
    }

    setPending(true);
    status.textContent = "";
    try {
      const target = new URL(endpoint, location.href);
      if (target.origin !== location.origin && target.protocol !== "https:")
        throw new Error("INSECURE_CONTACT_ENDPOINT");
      const response = await fetch(target, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          Accept: "application/json",
          RequestVerificationToken: document.querySelector('meta[name="orbit-contact-token"]')?.content || "",
        },
        credentials: "same-origin",
        body: JSON.stringify({
          name: name.value.trim(),
          email: email.value.trim(),
          message: message.value.trim(),
        }),
      });
      if (!response.ok && await window.OrbitValidation?.response(form, response)) return;
      if (!response.ok) throw new Error("CONTACT_REQUEST_FAILED");

      form.reset();
      updateCount();
      for (const field of fields) field.removeAttribute("aria-invalid");
      form.hidden = true;
      receipt.hidden = false;
      receipt.querySelector("h2").focus();
    } catch {
      status.textContent = form.dataset.failed;
    } finally {
      setPending(false);
    }
  });
})();
