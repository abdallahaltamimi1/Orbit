// Shared by regular Razor posts, dynamically loaded dialogs and async form handlers.
(() => {
  "use strict";
  const ar = document.documentElement.lang.startsWith("ar");
  const t = (en, arabic) => ar ? arabic : en;
  const managed = new WeakSet();
  const marked = new WeakMap();
  let sequence = 0;

  function controls(form) {
    return Array.from(form.elements).filter(el => el.matches("input, select, textarea") &&
      !el.matches(":disabled, [type=hidden], [type=submit], [type=button], [type=reset]"));
  }
  function visibleControl(field) {
    return field.closest(".o-combo")?.querySelector(".o-combo-input") || field;
  }
  function relevant(field) {
    const el = visibleControl(field);
    // A collapsed details element or a previous wizard step can be reopened.
    if (el.closest("[hidden]:not(.o-step):not(.orbit-step):not(.wizard-step)")) return false;
    return el.getClientRects().length > 0 || !!el.closest("details:not([open]), .o-step, .orbit-step, .wizard-step") ||
      field.type === "file" || !!field.labels?.[0]?.getClientRects().length;
  }
  function clearField(field) {
    const mark = marked.get(field);
    if (!mark) return;
    const { el, slot } = mark;
    el.removeAttribute("data-orbit-invalid");
    el.removeAttribute("aria-invalid");
    el.classList.remove("input-validation-error");
    if (mark.originalIds) el.setAttribute("aria-describedby", mark.originalIds);
    else el.removeAttribute("aria-describedby");
    if (slot.hasAttribute("data-orbit-message")) slot.remove();
    else {
      slot.textContent = "";
      slot.classList.remove("field-validation-error");
      slot.classList.add("field-validation-valid");
    }
    marked.delete(field);
  }
  function clear(form) {
    for (const field of form.elements) clearField(field);
    form.querySelector("[data-orbit-summary]")?.remove();
    form.querySelector(".o-modal-error")?.classList.remove("on");
  }
  function mark(form, field, messages) {
    const el = visibleControl(field);
    let slot = [...form.querySelectorAll("[data-valmsg-for]")].find(node => field.name && node.dataset.valmsgFor.toLowerCase() === field.name.toLowerCase());
    slot ||= el.closest(".o-field")?.querySelector(".field-error");
    if (!slot) {
      slot = document.createElement("span");
      slot.dataset.orbitMessage = "";
      const wrapper = el.closest(".o-combo, .orbit-password-field, .lg-password, .mt-link, .aw-scorefield, .o-input-group, label");
      const group = el.matches("[type=checkbox], [type=radio]") ? el.closest(".aw-chips, .qe-answers, .sa-options, .o-checks, .o-seg") : null;
      if (wrapper?.matches("label") && !el.matches("[type=checkbox], [type=radio]")) wrapper.append(slot);
      else (group || wrapper || el).after(slot);
    }
    if (!slot.id) slot.id = "orbit-feedback-" + ++sequence;
    const originalIds = el.getAttribute("aria-describedby");
    slot.classList.remove("field-validation-valid");
    slot.hidden = false;
    slot.classList.add("field-validation-error");
    slot.textContent = [...new Set(messages)].join("\n");
    el.setAttribute("data-orbit-invalid", "");
    el.setAttribute("aria-invalid", "true");
    const ids = new Set((el.getAttribute("aria-describedby") || "").split(/\s+/).filter(Boolean));
    ids.add(slot.id);
    el.setAttribute("aria-describedby", [...ids].join(" "));
    marked.set(field, { el, slot, originalIds });
  }
  function focus(field) {
    const el = visibleControl(field);
    el.dispatchEvent(new CustomEvent("orbit:reveal-error", { bubbles: true }));
    for (let parent = el.parentElement; parent; parent = parent.parentElement) {
      if (parent.tagName === "DETAILS") parent.open = true;
    }
    const target = el.getClientRects().length ? el : el.labels?.[0] || el;
    if (target !== el) target.tabIndex = -1;
    target.focus({ preventScroll: true });
    target.scrollIntoView({ block: "center", inline: "nearest", behavior: "instant" });
  }
  function summary(form, messages) {
    const box = document.createElement("div");
    box.setAttribute("role", "alert");
    box.dataset.orbitSummary = "";
    box.tabIndex = -1;
    box.textContent = [...new Set(messages)].join("\n");
    (form.querySelector(".o-modal-b") || form).prepend(box);
    return box;
  }

  // Exact keys first, then unambiguous MVC prefixes (input.Name, Items[2].Name).
  function lookup(fields, key) {
    if (!key) return null;
    const path = key.replace(/^\$\./, "").toLowerCase();
    const named = fields.filter(el => el.name || el.dataset.validationKey);
    const name = el => (el.dataset.validationKey || el.name).toLowerCase();
    const exact = named.find(el => name(el) === path);
    if (exact) return exact;
    if (path.endsWith("stagerows")) return named.find(el => el.hasAttribute("data-planner-minutes"));
    const matching = named.filter(el => path.endsWith("." + name(el)) || name(el).endsWith("." + path));
    if (matching.length === 1) return matching[0];
    return named.find(el => name(el).startsWith(path + "[") || path.startsWith(name(el) + "["));
  }
  function show(form, errors) {
    const fields = controls(form).filter(el => relevant(el) && !el.readOnly);
    const issues = new Map(), other = [];
    for (const [key, value] of Object.entries(errors || {})) {
      const messages = [value].flat().filter(item => typeof item === "string" && item.trim());
      if (!messages.length) continue;
      const field = lookup(fields, key);
      if (field) issues.set(field, [...(issues.get(field) || []), ...messages]);
      else other.push(...messages);
    }
    if (!issues.size && !other.length) return false;
    clear(form);
    for (const [field, messages] of issues) mark(form, field, messages);
    const box = other.length ? summary(form, other) : null;
    focus(fields.find(el => issues.has(el)) || box);
    return true;
  }
  async function response(form, result) {
    if (![400, 422].includes(result.status) || !result.headers.get("content-type")?.includes("json")) return false;
    try {
      const data = await (result.clone ? result.clone() : result).json();
      return show(form, data.errors);
    } catch { return false; }
  }

  function syncOptions(form) {
    if (form.hasAttribute("data-exam-mark")) {
      const score = form.elements.score;
      score.required = form.elements.state.value === "Recorded";
      score.disabled = !score.required;
      if (score.disabled) clearField(score);
    }
    if (!form.querySelector("[data-interview-fields]")) return;
    const fields = form.elements;
    for (const [input, mode] of [[fields.Location, "InPerson"], [fields.ExternalUrl, "Online"]]) {
      const active = fields.Mode.value === mode;
      input.disabled = !active;
      input.required = active;
      input.closest(".o-field").hidden = !active;
      if (!active) clearField(input);
    }
  }
  function interviewError(el) {
    if (el.name === "Location" && !el.value.trim())
      return t("Please enter the interview location.", "يرجى إدخال موقع المقابلة.");
    if (el.name === "ExternalUrl") {
      let link;
      try { link = new URL(el.value); } catch { /* missing or malformed */ }
      if (!link || link.protocol !== "https:" || !link.hostname || link.username || link.password)
        return t("Please enter a valid HTTPS meeting link.", "أدخل رابط اجتماع صالحًا يبدأ بـ HTTPS.");
    }
    if (el.name === "Start" && el.value && el.validity.valid) {
      // Compare local calendar parts in the same time zone as the server.
      const parts = new Intl.DateTimeFormat("sv-SE", { timeZone: "Asia/Amman", dateStyle: "short", timeStyle: "short" });
      if (el.value <= parts.format(new Date()).replace(" ", "T"))
        return t("The interview date must be in the future.", "يجب أن يكون موعد المقابلة في المستقبل.");
    }
    return "";
  }
  function problem(el, interview) {
    if (!el.willValidate || !relevant(el)) return "";
    const v = el.validity;
    const rules = el.dataset;
    if (el.type === "password" && el.value && el.name.toLowerCase() === "confirmpassword") {
      const fields = el.form.elements;
      const original = fields.NewPassword || fields.Password || fields.password;
      if (original && !original.disabled && el.value !== original.value)
        return t("The passwords must match.", "يجب أن تتطابق كلمتا المرور.");
    }
    if (v.customError) return el.validationMessage;
    const specific = interview && interviewError(el);
    if (specific) return specific;
    if (v.badInput) return t("Enter a valid value.", "أدخل قيمة صحيحة.");
    if (v.valueMissing || (el.required && /^(text|textarea|search|tel)$/.test(el.type) && !el.value.trim())) {
      // A field can say what is missing in its own words.
      if (rules.requiredMessage) return rules.requiredMessage;
      if (el.type === "file") return t("Choose a file.", "اختر ملفًا.");
      if (el.type === "checkbox") return t("Check this box to continue.", "حدّد هذا الخيار للمتابعة.");
      if (el.tagName === "SELECT" || el.type === "radio") return t("Choose an option.", "اختر أحد الخيارات.");
      return t("This field is required.", "هذا الحقل مطلوب.");
    }
    if (v.typeMismatch && el.type === "email") return t("Enter a valid email address.", "أدخل عنوان بريد إلكتروني صالحًا.");
    if (v.typeMismatch && el.type === "url") return el.title || t("Enter a valid URL.", "أدخل رابطًا صالحًا.");
    if (v.patternMismatch) return el.title || t("Check the required format.", "تحقق من الصيغة المطلوبة.");
    const min = rules.valLengthMin || rules.valMinlengthMin || el.minLength;
    const max = rules.valLengthMax || rules.valMaxlengthMax || el.maxLength;
    if (v.tooShort || (el.value && min > 0 && el.value.length < min))
      return t("Use at least " + min + " characters.", "استخدم " + min + " حرفًا على الأقل.");
    if (v.tooLong || (el.value && max > 0 && el.value.length > max))
      return t("Use at most " + max + " characters.", "استخدم " + max + " حرفًا كحد أقصى.");
    if (v.rangeUnderflow) return t("Minimum allowed value is " + el.min + ".", "الحد الأدنى المسموح هو " + el.min + ".");
    if (v.rangeOverflow) return t("Maximum allowed value is " + el.max + ".", "الحد الأعلى المسموح هو " + el.max + ".");
    if (v.stepMismatch) return t("Use increments of " + (el.step || 1) + ".", "استخدم فواصل مقدارها " + (el.step || 1) + ".");
    return v.valid ? "" : t("Check this value.", "تحقق من هذه القيمة.");
  }
  function validate(form, scope = form) {
    syncOptions(form);
    clear(form);
    const interview = !!form.querySelector("[data-interview-fields]");
    const radios = new Set();
    let first;
    for (const field of controls(form)) {
      if (scope !== form && !scope.contains(field)) continue;
      if (field.type === "radio" && radios.has(field.name)) continue;
      const message = problem(field, interview);
      if (!message) continue;
      if (field.type === "radio") radios.add(field.name);
      mark(form, field, [message]);
      first ||= field;
    }
    if (first) focus(first);
    return !first;
  }

  function init(form) {
    syncOptions(form);
    // Respect purpose-built validators (registration, login, etc.) and dialog close buttons.
    if (form.noValidate || form.method === "dialog" || form.id === "loginForm") return;
    if (form.method !== "post" && !form.hasAttribute("data-o-async") &&
        !form.querySelector("[required], [min], [max], [pattern], [type=email], [type=url]")) return;
    managed.add(form);
    form.noValidate = true;
  }
  document.addEventListener("submit", event => {
    const form = event.target;
    if (event.submitter?.formNoValidate || event.submitter?.getAttribute("formmethod") === "dialog") return;
    if (!managed.has(form)) return;
    if (!validate(form)) {
      event.preventDefault();
      event.stopImmediatePropagation();
    }
  }, true);
  for (const type of ["input", "change"]) document.addEventListener(type, event => {
    const field = event.target;
    if (!field.form) return;
    clearField(field);
    if (field.type === "radio" || field.type === "checkbox") {
      for (const item of controls(field.form)) if (item.name === field.name) clearField(item);
    }
    if (field.matches(".o-combo-input")) clearField(field.closest(".o-combo")?.querySelector("select"));
    if (field.name === "Mode" || field.name === "state") syncOptions(field.form);
    if (type === "change") queueMicrotask(() => {
      // Page-specific change handlers may just have hidden a now irrelevant group.
      if (!field.form) return;
      for (const item of field.form.elements) {
        if (marked.has(item) && (item.matches(":disabled") || !relevant(item))) clearField(item);
      }
    });
  }, true);
  document.addEventListener("reset", event => {
    clear(event.target);
    queueMicrotask(() => syncOptions(event.target));
  });
  // A form inserted outside a shared dialog may reach native validation before initialization.
  const pending = new WeakSet();
  document.addEventListener("invalid", event => {
    const form = event.target.form;
    if (!form || form.noValidate || form.method === "dialog") return;
    event.preventDefault();
    if (pending.has(form)) return;
    pending.add(form);
    queueMicrotask(() => {
      pending.delete(form);
      init(form);
      validate(form);
    });
  }, true);
  for (const type of ["orbit:open", "orbit:loaded"]) document.addEventListener(type, event => event.target.querySelectorAll("form").forEach(init));
  document.addEventListener("DOMContentLoaded", () => {
    [...document.forms].forEach(init);
    const state = document.getElementById("orbit-field-errors");
    if (!state) return;
    const form = document.querySelector(".input-validation-error, .field-validation-error, .validation-summary-errors")?.closest("form") || document.getElementById("school-application-form");
    if (!form || form.id === "registration-form") return;
    const errors = JSON.parse(state.textContent);
    const oldSummary = form.querySelector(".validation-summary-errors");
    if (oldSummary && Object.keys(errors).some(key => key !== "")) oldSummary.hidden = true;
    else if (oldSummary || form.id === "school-application-form") delete errors[""];
    if (!show(form, errors) && oldSummary) focus(oldSummary);
  });
  window.OrbitValidation = { show, clear, response, validate };
})();
