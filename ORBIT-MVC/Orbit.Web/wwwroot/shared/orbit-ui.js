/* ORBIT interaction components — modal-first standard (Phase 3.4 / 3.5). Markup contract: docs/ORBIT-UI.md.
   Progressive enhancement: every form and link keeps working without this script (plain post / plain navigation).
   Nothing here reads or stores an account, role or session; it only drives dialogs, popovers, confirmations,
   toasts and wizards that the server already rendered. User-visible strings come from #o-ui-i18n (localized by the server). */
(() => {
  "use strict";
  if (window.OrbitUI) return;
  const doc = document;
  const arabic = doc.documentElement.lang === "ar";
  let strings = {};
  try { strings = JSON.parse(doc.getElementById("o-ui-i18n")?.textContent || "{}"); } catch { strings = {}; }
  const t = (key, fallback) => strings[key] || fallback;
  const fmt = (template, ...args) => template.replace(/\{(\d+)\}/g, (_, i) => args[+i] ?? "");
  const FLASH = "orbit.ui.flash";

  const ICONS = {
    success: '<path d="M20 6 9 17l-5-5"/>',
    danger: '<circle cx="12" cy="12" r="9"/><path d="M12 8v5m0 3h.01"/>',
    warning: '<path d="M12 3 2 20h20L12 3Z"/><path d="M12 10v4m0 3h.01"/>',
    info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5m0-8h.01"/>'
  };
  const icon = (name) => `<svg class="o-i" viewBox="0 0 24 24" aria-hidden="true">${ICONS[name] || ICONS.info}</svg>`;

  /* ---------- Toasts ---------- */
  function toastHost() {
    let host = doc.getElementById("o-toasts");
    if (!host) {
      host = doc.createElement("div");
      host.id = "o-toasts"; host.className = "o-toasts";
      host.setAttribute("role", "status"); host.setAttribute("aria-live", "polite");
      doc.body.appendChild(host);
    }
    return host;
  }
  function toast(message, options = {}) {
    const tone = options.tone || "info";
    const node = doc.createElement("div");
    node.className = `o-toast ${tone}`;
    if (tone === "danger") node.setAttribute("role", "alert");
    node.innerHTML = icon(tone);
    const text = doc.createElement("div");
    text.className = "o-toast-text";
    text.textContent = message;
    if (options.detail) { const small = doc.createElement("small"); small.dir = "auto"; small.textContent = options.detail; text.appendChild(small); }
    node.appendChild(text);
    const close = doc.createElement("button");
    close.type = "button"; close.className = "o-iconbtn";
    close.setAttribute("aria-label", t("close", arabic ? "إغلاق" : "Close"));
    close.innerHTML = '<svg class="o-i sm" viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6 6 18M6 6l12 12"/></svg>';
    close.addEventListener("click", () => node.remove());
    node.appendChild(close);
    toastHost().appendChild(node);
    const ms = options.timeout ?? (tone === "danger" ? 9000 : 5000);
    if (ms > 0) setTimeout(() => node.remove(), ms);
    return node;
  }
  function flash(message, tone = "success") {
    try { sessionStorage.setItem(FLASH, JSON.stringify({ message, tone })); } catch { /* the toast is optional */ }
  }
  function showFlash() {
    try {
      const raw = sessionStorage.getItem(FLASH);
      // No early return: the server-rendered [data-o-toast] messages below must show even when there is no stored flash.
      if (raw) {
        sessionStorage.removeItem(FLASH);
        const { message, tone } = JSON.parse(raw);
        if (message) toast(message, { tone });
      }
    } catch { /* ignore */ }
    doc.querySelectorAll("[data-o-toast]").forEach((el) => {
      toast(el.textContent.trim(), { tone: el.dataset.tone || "info" });
      el.remove();
    });
  }

  /* ---------- Modal ---------- */
  const lastTrigger = new WeakMap();

  function applyBindings(dialog, trigger) {
    if (!trigger) return;
    for (const attr of trigger.attributes) {
      if (!attr.name.startsWith("data-o-set-")) continue;
      const name = attr.name.slice("data-o-set-".length);
      dialog.querySelectorAll(`[data-o-bind="${name}"]`).forEach((el) => { el.textContent = attr.value; });
      dialog.querySelectorAll(`[data-o-field="${name}"]`).forEach((el) => {
        if (el.type === "checkbox") el.checked = attr.value === "true" || attr.value === "1";
        else el.value = attr.value;
      });
    }
    dialog.querySelectorAll("form[data-o-action]").forEach((form) => {
      form.action = form.dataset.oAction.replace(/\{([\w-]+)\}/g, (_, name) => encodeURIComponent(trigger.getAttribute(`data-o-set-${name}`) ?? ""));
    });
  }

  function open(dialog, trigger) {
    if (!dialog || dialog.open) return;
    const form = dialog.querySelector("form");
    if (trigger && form && dialog.dataset.oKeep === undefined && trigger.dataset.oKeep === undefined) form.reset();
    dialog.querySelectorAll(".o-modal-error").forEach((el) => el.classList.remove("on"));
    if (dialog.hasAttribute("data-o-wizard")) wizardGo(dialog, 1);
    applyBindings(dialog, trigger);
    if (trigger) lastTrigger.set(dialog, trigger);
    dialog.dataset.oOrder = String(++openCounter);
    dialog.showModal();
    dialog.dispatchEvent(new CustomEvent("orbit:open", { bubbles: true }));
  }
  function close(dialog) {
    if (!dialog?.open) return;
    dialog.close();   // the "close" event below returns the focus
  }
  // Closing a dialog (button, backdrop or the Esc key) puts the focus back where the user was. When the opener sat inside a
  // closed row menu it is hidden, so the menu's own button gets the focus instead.
  doc.addEventListener("close", (event) => {
    const trigger = lastTrigger.get(event.target);
    if (!trigger?.isConnected) return;
    const menuButton = trigger.closest(".o-menu")?.parentElement?.querySelector("[data-o-pop-toggle]");
    (menuButton || trigger).focus();
  }, true);

  doc.addEventListener("click", (event) => {
    const opener = event.target.closest("[data-o-open]");
    if (opener) {
      const dialog = doc.querySelector(opener.dataset.oOpen);
      if (dialog) { event.preventDefault(); closeAllPopovers(); open(dialog, opener); }
      return;
    }
    const closer = event.target.closest("[data-o-close]");
    if (closer) { event.preventDefault(); close(closer.closest("dialog")); }
  });
  // Focus trap: Tab and Shift+Tab cycle inside the open modal instead of leaving it for the browser chrome.
  let openCounter = 0;
  const openOrder = (dialog) => dialog.dataset.oOrder ? Number(dialog.dataset.oOrder) : Number.MAX_SAFE_INTEGER;   // the confirmation box is always on top
  const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
  doc.addEventListener("keydown", (event) => {
    if (event.key !== "Tab") return;
    const dialog = [...doc.querySelectorAll("dialog[open]")].sort((a, b) => openOrder(a) - openOrder(b)).pop();   // the top-most modal
    if (!dialog) return;
    const items = [...dialog.querySelectorAll(FOCUSABLE)].filter((el) => el.getClientRects().length > 0);
    if (items.length === 0) { event.preventDefault(); return; }
    const first = items[0], last = items[items.length - 1];
    if (event.shiftKey && (doc.activeElement === first || !dialog.contains(doc.activeElement))) { event.preventDefault(); last.focus(); }
    else if (!event.shiftKey && (doc.activeElement === last || !dialog.contains(doc.activeElement))) { event.preventDefault(); first.focus(); }
  });
  // A press that starts and ends on the backdrop closes the dialog; text selection that drifts outside does not.
  let pressedBackdrop = null;
  doc.addEventListener("mousedown", (event) => { pressedBackdrop = event.target instanceof HTMLDialogElement ? event.target : null; });
  doc.addEventListener("click", (event) => {
    if (event.target instanceof HTMLDialogElement && event.target === pressedBackdrop && !event.target.hasAttribute("data-o-modal-static")) close(event.target);
    pressedBackdrop = null;
  });

  /* ---------- Confirmation dialog ---------- */
  let confirmDialog = null;
  function confirmBox() {
    if (confirmDialog) return confirmDialog;
    confirmDialog = doc.createElement("dialog");
    confirmDialog.className = "o-modal sm";
    confirmDialog.setAttribute("aria-labelledby", "o-confirm-title");
    confirmDialog.innerHTML = `<div class="o-modal-h"><span class="o-ico" id="o-confirm-ico"></span><h2 id="o-confirm-title"></h2></div>
      <div class="o-modal-b"><p class="o-modal-msg" id="o-confirm-msg"></p></div>
      <div class="o-modal-f"><button type="button" class="o-btn secondary" data-act="cancel"></button><button type="button" class="o-btn" data-act="ok"></button></div>`;
    doc.body.appendChild(confirmDialog);
    return confirmDialog;
  }
  function confirmAction({ title, message, ok, tone } = {}) {
    closeAllPopovers();   // the row menu that started the action must not stay open behind the confirmation
    return new Promise((resolve) => {
      const dialog = confirmBox();
      dialog.querySelector("#o-confirm-title").textContent = title || t("confirmTitle", arabic ? "هل أنت متأكد؟" : "Are you sure?");
      dialog.querySelector("#o-confirm-msg").textContent = message || "";
      const danger = tone === "danger";
      const ico = dialog.querySelector("#o-confirm-ico");
      ico.className = `o-ico${danger ? "" : " neutral"}`;
      ico.classList.toggle("danger", danger);
      ico.innerHTML = icon(danger ? "warning" : "info");
      const okButton = dialog.querySelector('[data-act="ok"]');
      const cancelButton = dialog.querySelector('[data-act="cancel"]');
      okButton.textContent = ok || t("confirm", arabic ? "تأكيد" : "Confirm");
      okButton.className = `o-btn${danger ? " danger" : ""}`;
      cancelButton.textContent = t("cancel", arabic ? "إلغاء" : "Cancel");
      let answered = false;
      const done = (value) => {
        if (answered) return;
        answered = true;
        okButton.removeEventListener("click", onOk);
        cancelButton.removeEventListener("click", onCancel);
        dialog.removeEventListener("close", onCancel);
        if (dialog.open) dialog.close();
        resolve(value);
      };
      const onOk = () => done(true);
      const onCancel = () => done(false);
      okButton.addEventListener("click", onOk);
      cancelButton.addEventListener("click", onCancel);
      dialog.addEventListener("close", onCancel);
      dialog.showModal();
      (danger ? cancelButton : okButton).focus();
    });
  }
  const confirmOptions = (el) => ({
    title: el.dataset.oConfirmTitle, message: el.dataset.oConfirm, ok: el.dataset.oConfirmOk, tone: el.dataset.oConfirmTone
  });

  doc.addEventListener("click", async (event) => {
    const link = event.target.closest("a[data-o-confirm]");
    if (!link) return;
    event.preventDefault();
    if (await confirmAction(confirmOptions(link))) location.assign(link.href);
  });

  /* ---------- Forms: confirm, then optional async submit ---------- */
  const confirmed = new WeakSet();
  doc.addEventListener("submit", async (event) => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement)) return;
    const submitter = event.submitter;
    const source = submitter?.dataset.oConfirm ? submitter : form.dataset.oConfirm ? form : null;
    if (source && !confirmed.has(form)) {
      event.preventDefault();
      if (await confirmAction(confirmOptions(source))) { confirmed.add(form); form.requestSubmit(submitter ?? undefined); }
      return;
    }
    confirmed.delete(form);
    if (form.hasAttribute("data-o-async") && !event.defaultPrevented) {
      event.preventDefault();
      await submitAsync(form, submitter);
    }
  });

  function statusMessage(status) {
    if (status === 400 || status === 422) return t("err400", "Some of the entered values are not valid. Check them and try again.");
    if (status === 401) return t("err401", "Your session has ended. Sign in again.");
    if (status === 403) return t("err403", "You do not have permission to do this.");
    if (status === 404) return t("err404", "This item no longer exists.");
    if (status === 409) return t("err409", "This conflicts with existing data or the data has changed. Reload the page and try again.");
    if (status === 429) return t("err429", "Too many attempts. Wait a moment and try again.");
    return t("err500", "Something went wrong. Nothing was changed. Try again.");
  }
  async function readDetail(response) {
    try {
      const type = response.headers.get("content-type") || "";
      if (type.includes("json")) {
        const data = await response.json();
        if (data?.errors) return Object.values(data.errors).flat().join("\n");
        return data?.title || data?.detail || "";
      }
      if (type.includes("text/plain")) return (await response.text()).slice(0, 600);
      if (type.includes("text/html") && [400, 409, 422].includes(response.status)) {
        const page = new DOMParser().parseFromString(await response.text(), "text/html");
        return page.querySelector(".o-alert.danger[role=alert], .validation-summary-errors")?.textContent.trim() || "";
      }
    } catch { /* no detail */ }
    return "";
  }
  function showFormError(form, message, detail) {
    // The line for errors is in the dialog, or in the form itself when the form is on the page. Without one a toast says it.
    const target = (form.closest("dialog") || form).querySelector(".o-modal-error");
    if (target) {
      const text = target.querySelector(".o-modal-error-text");
      if (text) { text.textContent = message; if (detail) { const small = doc.createElement("small"); small.dir = "auto"; small.style.display = "block"; small.textContent = detail; text.appendChild(small); } }
      target.classList.add("on");
    } else toast(message, { tone: "danger", detail });
  }
  // Sends a form. With a [data-o-progress] bar in it (large uploads) the bar follows the upload, which fetch cannot report.
  function send(form, method, body) {
    const headers = { "X-Requested-With": "XMLHttpRequest", "X-Orbit-Validation": "fields" };
    const bar = form.querySelector("[data-o-progress]");
    if (!bar) return fetch(form.action, { method, body: method === "GET" ? undefined : body, credentials: "same-origin", redirect: "follow", headers });
    return new Promise((resolve, reject) => {
      const request = new XMLHttpRequest();
      request.open(method, form.action);
      Object.entries(headers).forEach(([name, value]) => request.setRequestHeader(name, value));
      const show = (percent) => { bar.hidden = percent === null; bar.setAttribute("aria-valuenow", String(percent ?? 0)); (bar.querySelector("i") || bar).style.inlineSize = (percent ?? 0) + "%"; };
      show(0);
      request.upload.onprogress = (event) => { if (event.lengthComputable) show(Math.round(event.loaded / event.total * 100)); };
      request.onerror = request.onabort = () => { show(null); reject(new Error("network")); };
      request.onload = () => {
        const ok = request.status >= 200 && request.status < 300;
        if (!ok) show(null);
        resolve({ ok, status: request.status, url: request.responseURL, redirected: request.responseURL !== form.action,
          headers: { get: (name) => request.getResponseHeader(name) }, text: async () => request.responseText, json: async () => JSON.parse(request.responseText) });
      };
      request.send(body);
    });
  }
  async function submitAsync(form, submitter) {
    const buttons = [...form.querySelectorAll('button[type="submit"], button:not([type]), input[type="submit"]')];
    window.OrbitValidation?.clear(form);
    const initial = buttons.map(button => ({ disabled: button.disabled, nodes: [...button.childNodes] }));
    buttons.forEach((b) => { b.disabled = true; });
    if (submitter && submitter.tagName === "BUTTON") submitter.textContent = t("working", "Working…");
    (form.closest("dialog") || form).querySelectorAll(".o-modal-error").forEach((el) => el.classList.remove("on"));
    const body = new FormData(form);
    if (submitter?.name) body.append(submitter.name, submitter.value);
    const restore = () => buttons.forEach((button, i) => {
      button.disabled = initial[i].disabled;
      if (button === submitter && button.tagName === "BUTTON") button.replaceChildren(...initial[i].nodes);
    });
    try {
      const method = (form.getAttribute("method") || "post").toUpperCase();
      const response = await send(form, method, body);
      if (response.ok) {
        const type = response.headers.get("content-type") || "";
        const html = !response.redirected && type.includes("text/html") ? await response.text() : null;
        // A Razor validation view is a failed submit even if MVC returned HTTP 200.
        if (html && window.OrbitValidation) {
          const page = new DOMParser().parseFromString(html, "text/html");
          const state = page.getElementById("orbit-field-errors");
          const errors = state ? JSON.parse(state.textContent) : {};
          if (!state) {
            for (const node of page.querySelectorAll(".field-validation-error[data-valmsg-for]"))
              errors[node.dataset.valmsgFor] = node.textContent;
            const summary = page.querySelector(".validation-summary-errors");
            if (summary) errors[""] = summary.textContent;
          }
          if (Object.keys(errors).length) {
            restore();
            form.dispatchEvent(new CustomEvent("orbit:restore", { bubbles: true }));
            if (window.OrbitValidation.show(form, errors)) return;
          }
        }
        const message = form.dataset.oSuccess || t("saved", "Saved.");
        form.dispatchEvent(new CustomEvent("orbit:done", { bubbles: true }));
        if (response.redirected) { flash(message); location.assign(response.url); return; }
        if (html !== null) {
          doc.open(); doc.write(html); doc.close();
          return;
        }
        flash(message); location.reload();
        return;
      }
      restore();
      form.dispatchEvent(new CustomEvent("orbit:restore", { bubbles: true }));
      if (await window.OrbitValidation?.response(form, response)) return;
      const detail = await readDetail(response);
      if (window.OrbitValidation && [400, 409, 422].includes(response.status)) {
        window.OrbitValidation.show(form, { "": [detail || statusMessage(response.status)] });
      } else showFormError(form, statusMessage(response.status), detail);
    } catch {
      restore();
      form.dispatchEvent(new CustomEvent("orbit:restore", { bubbles: true }));
      showFormError(form, t("errNet", "The connection failed. Check your network and try again."));
    }
  }

  /* ---------- Wizard ---------- */
  function wizardGo(dialog, step) {
    const panes = [...dialog.querySelectorAll(".o-step")];
    if (panes.length === 0) return;
    const current = Math.max(1, Math.min(panes.length, step));
    dialog.dataset.oStep = String(current);
    panes.forEach((pane, index) => pane.classList.toggle("on", index + 1 === current));
    let bar = dialog.querySelector(".o-steps");
    if (!bar) {
      bar = doc.createElement("div"); bar.className = "o-steps"; bar.setAttribute("aria-hidden", "true");
      panes.forEach(() => bar.appendChild(doc.createElement("i")));
      dialog.querySelector(".o-modal-h")?.after(bar);
    }
    [...bar.children].forEach((mark, index) => mark.classList.toggle("on", index < current));
    const label = dialog.querySelector("[data-o-step-label]");
    if (label) label.textContent = fmt(t("stepOf", "Step {0} of {1}"), current, panes.length);
    const last = current === panes.length;
    const back = dialog.querySelector("[data-o-back]");
    const next = dialog.querySelector("[data-o-next]");
    const submit = dialog.querySelector("[data-o-submit]");
    if (back) back.style.visibility = current === 1 ? "hidden" : "visible";
    if (next) next.hidden = last;
    if (submit) submit.hidden = !last;
    if (last) wizardReview(dialog);
    panes[current - 1].querySelector("input:not([type=hidden]), select, textarea")?.focus({ preventScroll: true });
  }
  function wizardReview(dialog) {
    const form = dialog.querySelector("form");
    dialog.querySelectorAll("[data-o-review]").forEach((el) => {
      const field = form.elements[el.dataset.oReview];
      if (!field) return;
      let value = "";
      if (field instanceof RadioNodeList) value = field.value;
      else if (field.type === "checkbox") value = field.checked ? t("yes", "Yes") : t("no", "No");
      else if (field.tagName === "SELECT") value = field.selectedOptions[0]?.textContent.trim() ?? "";
      else value = field.value;
      el.textContent = value || "—";
    });
  }
  doc.addEventListener("orbit:reveal-error", event => {
    const pane = event.target.closest(".o-step");
    const dialog = pane?.closest("dialog[data-o-wizard]");
    if (dialog && !pane.classList.contains("on")) wizardGo(dialog, [...dialog.querySelectorAll(".o-step")].indexOf(pane) + 1);
  });
  function wizardStepValid(dialog) {
    const pane = dialog.querySelector(".o-step.on");
    if (!pane) return true;
    if (window.OrbitValidation && pane.closest("form")) return window.OrbitValidation.validate(pane.closest("form"), pane);
    for (const field of pane.querySelectorAll("input, select, textarea")) if (!field.checkValidity()) { field.reportValidity(); return false; }
    return true;
  }
  doc.addEventListener("click", (event) => {
    const next = event.target.closest("[data-o-next]");
    const back = event.target.closest("[data-o-back]");
    if (!next && !back) return;
    const dialog = (next || back).closest("dialog[data-o-wizard]");
    if (!dialog) return;
    event.preventDefault();
    const step = Number(dialog.dataset.oStep || 1);
    if (next) { if (wizardStepValid(dialog)) wizardGo(dialog, step + 1); } else wizardGo(dialog, step - 1);
  });
  doc.addEventListener("keydown", (event) => {
    if (event.key !== "Enter" || event.target.tagName === "TEXTAREA" || event.target.tagName === "BUTTON") return;
    const dialog = event.target.closest?.("dialog[data-o-wizard]");
    if (!dialog) return;
    const panes = dialog.querySelectorAll(".o-step").length;
    if (Number(dialog.dataset.oStep || 1) < panes) { event.preventDefault(); dialog.querySelector("[data-o-next]")?.click(); }
  });

  /* ---------- Popover ---------- */
  function closeAllPopovers(except) {
    doc.querySelectorAll(".o-pop.open").forEach((pop) => {
      if (pop === except) return;
      pop.classList.remove("open");
      pop.querySelector("[data-o-pop-toggle]")?.setAttribute("aria-expanded", "false");
    });
  }
  doc.addEventListener("click", (event) => {
    const toggle = event.target.closest("[data-o-pop-toggle]");
    const pop = toggle?.closest(".o-pop");
    if (!pop) { if (!event.target.closest(".o-pop")) closeAllPopovers(); return; }
    const willOpen = !pop.classList.contains("open");
    closeAllPopovers(pop);
    pop.classList.toggle("open", willOpen);
    toggle.setAttribute("aria-expanded", String(willOpen));
    if (willOpen) pop.querySelector(".o-menu a, .o-menu button")?.focus();
  });
  doc.addEventListener("keydown", (event) => {
    const pop = event.target.closest?.(".o-pop.open");
    if (event.key === "Escape" && pop) { const toggle = pop.querySelector("[data-o-pop-toggle]"); closeAllPopovers(); toggle?.focus(); return; }
    if (!pop || (event.key !== "ArrowDown" && event.key !== "ArrowUp")) return;
    const items = [...pop.querySelectorAll(".o-menu a, .o-menu button")];
    const at = items.indexOf(doc.activeElement);
    event.preventDefault();
    items[(at + (event.key === "ArrowDown" ? 1 : -1) + items.length) % items.length]?.focus();
  });

  /* ---------- Remote dialogs: read-only details loaded when the dialog opens ---------- */
  // <dialog data-o-remote data-o-loading="…" data-o-failed="…"> starts empty. A button with data-o-open="#id" and
  // data-o-url="/path" opens it; the server answers with the dialog's inner markup (.o-modal-h / .o-modal-b / .o-modal-f).
  const closeIcon = '<svg class="o-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6 6 18M6 6l12 12"/></svg>';
  let remoteToken = 0;
  async function loadRemote(dialog, url) {
    const token = ++remoteToken;
    dialog.dataset.oToken = String(token);
    dialog.setAttribute("aria-busy", "true");
    // A minimal shell (title + close button) keeps the dialog labelled and closable while it loads or fails.
    const shell = (title, body) => {
      dialog.innerHTML = `<div class="o-modal-h"><h2 id="${dialog.id}-t"></h2><button class="o-iconbtn" type="button" data-o-close aria-label="${t("close", "Close")}">${closeIcon}</button></div>${body}`;
      dialog.querySelector("h2").textContent = title;
    };
    shell(dialog.dataset.oLoading || "", '<div class="o-modal-b o-remote-wait" role="status"></div>');
    dialog.querySelector(".o-remote-wait").textContent = dialog.dataset.oLoading || "";
    try {
      const response = await fetch(url, { credentials: "same-origin", headers: { "X-Requested-With": "XMLHttpRequest" } });
      // A redirect means the session ended or access was denied: never paste a login page into a dialog.
      if (!response.ok || response.redirected) throw new Error(String(response.status));
      const html = await response.text();
      if (dialog.dataset.oToken !== String(token) || !dialog.open) return;   // closed or replaced while loading
      dialog.innerHTML = html;
      const heading = dialog.querySelector("h2");
      if (heading) heading.id = `${dialog.id}-t`;
      dialog.querySelector("[data-o-close]")?.focus();
      dialog.querySelectorAll("[data-o-picker]").forEach(setupPicker);
      // Page scripts prepare their own parts of the new content.
      dialog.dispatchEvent(new CustomEvent("orbit:loaded", { bubbles: true }));
    } catch {
      if (dialog.dataset.oToken !== String(token)) return;
      shell(dialog.dataset.oFailed || t("err500", "Something went wrong."), "");
    } finally {
      if (dialog.dataset.oToken === String(token)) dialog.removeAttribute("aria-busy");
    }
  }
  doc.addEventListener("orbit:open", (event) => {
    const dialog = event.target;
    if (dialog instanceof HTMLDialogElement && dialog.hasAttribute("data-o-remote")) {
      const url = lastTrigger.get(dialog)?.dataset.oUrl;
      if (url) loadRemote(dialog, url);
    }
  });

  /* ---------- Choice tiles: several checkboxes at once, select all, a live counter, ready/custom modes ---------- */
  // <form data-o-tiles>: .o-tile checkboxes inside [data-o-mode-panel="ready"], an optional one-name panel [data-o-mode-panel="custom"],
  // buttons [data-o-mode], [data-o-select="all|none"], and a submit button whose data-o-count-label holds "Add ({0})".
  // A checkbox with data-o-taken is "already there": it stays ticked and disabled. A select[data-o-taken-from] lists the taken
  // values of each option in data-taken, so the tiles follow the chosen option.
  const tileBoxes = (form) => [...form.querySelectorAll('[data-o-mode-panel="ready"] .o-tile input[type="checkbox"]')];

  function updateTileCount(form) {
    const custom = form.dataset.oCurrentMode === "custom";
    const count = tileBoxes(form).filter((box) => box.checked && !box.disabled).length;
    const submit = form.querySelector("[data-o-count-label]");
    if (!submit) return;
    const label = custom ? submit.dataset.oCustomLabel : fmt(submit.dataset.oCountLabel, count);
    const icon = submit.oIcon ??= submit.querySelector("svg");   // remembered: the async submit flattens the button text
    submit.replaceChildren(...(icon ? [icon] : []), doc.createTextNode(label));
    submit.disabled = !custom && count === 0;
  }
  function setTileMode(form, mode) {
    form.dataset.oCurrentMode = mode;
    form.querySelectorAll("[data-o-mode]").forEach((button) => button.setAttribute("aria-pressed", String(button.dataset.oMode === mode)));
    form.querySelectorAll("[data-o-mode-panel]").forEach((panel) => {
      const active = panel.dataset.oModePanel === mode;
      panel.hidden = !active;
      // A hidden panel must not submit anything or block the form, and "taken" tiles stay disabled in the visible one.
      panel.querySelectorAll("input, select, textarea").forEach((control) => {
        control.disabled = !active || control.hasAttribute("data-o-taken");
        if (control.hasAttribute("data-o-required")) control.required = active;
      });
    });
    updateTileCount(form);
  }
  function syncTakenFromGrade(form) {
    const select = form.querySelector("select[data-o-taken-from]");
    if (!select) return;
    const taken = new Set((select.selectedOptions[0]?.dataset.taken || "").split(",").filter(Boolean));
    for (const box of tileBoxes(form)) {
      const isTaken = taken.has(box.value);
      if (isTaken) { box.checked = true; box.setAttribute("data-o-taken", ""); }
      else if (box.hasAttribute("data-o-taken")) { box.checked = false; box.removeAttribute("data-o-taken"); }
      box.closest(".o-tile")?.classList.toggle("is-taken", isTaken);
    }
    const list = form.querySelector("[data-o-taken-list]");
    if (list) {
      const names = select.selectedOptions[0]?.dataset.takenNames;
      const labels = names ? JSON.parse(names) : [...taken].sort();
      list.replaceChildren(...labels.map((name) => { const chip = doc.createElement("span"); chip.className = "o-badge"; chip.textContent = name; return chip; }));
      const empty = form.querySelector("[data-o-taken-empty]");
      if (empty) empty.hidden = labels.length > 0;
    }
    setTileMode(form, form.dataset.oCurrentMode || "ready");
  }
  function resetTiles(form) { form.dataset.oCurrentMode = "ready"; syncTakenFromGrade(form); setTileMode(form, "ready"); }

  doc.addEventListener("click", (event) => {
    const modeButton = event.target.closest("[data-o-mode]");
    const selector = event.target.closest("[data-o-select]");
    const form = (modeButton || selector)?.closest("form[data-o-tiles]");
    if (!form) return;
    if (modeButton) {
      setTileMode(form, modeButton.dataset.oMode);
      if (modeButton.closest("[hidden]")) form.querySelector('[data-o-mode-panel]:not([hidden]) input:enabled')?.focus();
    }
    else {
      const all = selector.dataset.oSelect === "all";
      tileBoxes(form).filter((box) => !box.disabled).forEach((box) => { box.checked = all; });
      updateTileCount(form);
    }
  });
  doc.addEventListener("change", (event) => {
    const form = event.target.closest?.("form[data-o-tiles]");
    if (!form) return;
    if (event.target.matches("select[data-o-taken-from]")) syncTakenFromGrade(form);
    else if (event.target.matches('.o-tile input[type="checkbox"]')) updateTileCount(form);
  });
  doc.addEventListener("orbit:open", (event) => { const form = event.target.querySelector?.("form[data-o-tiles]"); if (form) resetTiles(form); });
  doc.addEventListener("orbit:restore", (event) => { if (event.target.matches?.("form[data-o-tiles]")) updateTileCount(event.target); });

  /* ---------- Instant filter: type to narrow a list, no Apply button ---------- */
  // <input data-o-filter="#list">. Items carry data-o-filter-item and data-o-filter-text; optional children carry
  // data-o-filter-child and their own text. An item shows when it or one of its children matches (only matching children stay).
  const fold = (text) => (text || "").normalize("NFKD").replace(/[\u064B-\u065F\u0670\u0640\u0300-\u036f]/g, "")
    .replace(/[أإآٱ]/g, "ا").replace(/ى/g, "ي").replace(/ة/g, "ه").toLowerCase().trim();
  function applyFilter(input) {
    const list = doc.querySelector(input.dataset.oFilter);
    if (!list) return;
    const query = fold(input.value);
    let visible = 0;
    list.querySelectorAll("[data-o-filter-item]").forEach((item) => {
      const children = [...item.querySelectorAll("[data-o-filter-child]")];
      const selfMatch = !query || fold(item.dataset.oFilterText).includes(query);
      // When the grade itself matches, keep all its sections; otherwise show just the matching sections.
      children.forEach((child) => { child.hidden = !!query && !selfMatch && !fold(child.dataset.oFilterText).includes(query); });
      const show = selfMatch || children.some((child) => !child.hidden);
      item.hidden = !show;
      if (show) visible++;
      if (show && query) setCollapsed(item.querySelector("[data-o-collapse]"), false);
    });
    const empty = list.querySelector("[data-o-filter-empty]");
    if (empty) empty.hidden = !query || visible > 0;
  }
  doc.addEventListener("input", (event) => { if (event.target.matches?.("[data-o-filter]")) applyFilter(event.target); });
  doc.addEventListener("search", (event) => { if (event.target.matches?.("[data-o-filter]")) applyFilter(event.target); });

  /* ---------- Collapsible cards: a button with aria-expanded controls the element in aria-controls ---------- */
  function setCollapsed(button, collapsed) {
    if (!button) return;
    button.setAttribute("aria-expanded", String(!collapsed));
    const body = doc.getElementById(button.getAttribute("aria-controls"));
    if (body) body.hidden = collapsed;
  }
  // A card marked data-o-collapse-keep stays as the person left it when the page reloads (for example after adding a section).
  const keptState = (button) => "o-collapse:" + button.getAttribute("aria-controls");
  doc.querySelectorAll("[data-o-collapse-keep]").forEach((button) => {
    try { const kept = sessionStorage.getItem(keptState(button)); if (kept) setCollapsed(button, kept === "closed"); } catch { /* storage is optional */ }
  });
  doc.addEventListener("click", (event) => {
    const button = event.target.closest("[data-o-collapse]");
    if (!button) return;
    const collapse = button.getAttribute("aria-expanded") === "true";
    setCollapsed(button, collapse);
    if (button.hasAttribute("data-o-collapse-keep"))
      try { sessionStorage.setItem(keptState(button), collapse ? "closed" : "open"); } catch { /* storage is optional */ }
  });

  /* ---------- Small helpers ---------- */
  doc.addEventListener("change", (event) => {
    const el = event.target;
    if (el instanceof HTMLElement && el.hasAttribute("data-o-autosubmit")) el.closest("form")?.requestSubmit();
  });

  // Optional images (for example a school logo) disappear when they fail to load, leaving the text fallback behind them.
  doc.addEventListener("error", (event) => { if (event.target instanceof HTMLImageElement && event.target.hasAttribute("data-o-hide-on-error")) event.target.remove(); }, true);

  /* Dependent selects: <form data-o-placement> with select[name=GradeId] and select[name=SectionId] whose options carry data-grade. */
  function filterPlacement(form) {
    const grade = form.elements.GradeId, section = form.elements.SectionId;
    if (!grade || !section) return;
    for (const option of section.options) if (option.value) option.hidden = option.disabled = option.dataset.grade !== grade.value;
    if (section.selectedOptions[0]?.disabled) section.value = "";
  }
  doc.addEventListener("change", (event) => { const form = event.target.closest?.("form[data-o-placement]"); if (form && event.target.name === "GradeId") filterPlacement(form); });
  doc.addEventListener("orbit:open", (event) => event.target.querySelectorAll?.("form[data-o-placement]").forEach(filterPlacement));

  /* ---------- Attachment picker: <div data-o-picker> (Views/Shared/Ui/_AttachmentPicker.cshtml) ----------
     Keeps its own list of chosen files and rebuilds the real <input type="file"> from it, so the form posts exactly what the user sees.
     Limits and messages come from the data-* attributes the partial renders (localized by the server). */
  const PICKER_TYPES = "pdf,jpg,jpeg,png,webp";   // used unless the picker sets data-types
  const fileSize = (bytes) => bytes < 1048576 ? Math.max(1, Math.round(bytes / 1024)) + " KB" : (bytes / 1048576).toFixed(1).replace(/\.0$/, "") + " MB";
  function setupPicker(picker) {
    if (picker.dataset.oReady) return;
    picker.dataset.oReady = "1";
    const input = picker.querySelector('input[type="file"]');
    const list = picker.querySelector("[data-o-picker-list]");
    const errorBox = picker.querySelector("[data-o-picker-error]");
    const form = picker.closest("form");
    const needsFile = form?.hasAttribute("data-o-needs-file");
    const maxFiles = Number(picker.dataset.maxFiles) || 4;
    const maxBytes = Number(picker.dataset.maxBytes) || 5 * 1048576;
    const types = (picker.dataset.types || PICKER_TYPES).split(",");
    let chosen = [];   // The files that will really be uploaded.
    let previews = []; // Temporary addresses of the image thumbnails, released on every redraw.

    const showError = (text) => { errorBox.textContent = text; errorBox.hidden = text === ""; };
    function syncInput() {
      const transfer = new DataTransfer();
      chosen.forEach((file) => transfer.items.add(file));
      input.files = transfer.files;
    }
    function render() {
      previews.forEach((url) => URL.revokeObjectURL(url));
      previews = [];
      list.replaceChildren(...chosen.map((file, index) => {
        const item = doc.createElement("li");
        item.className = "o-picker-item";
        const text = doc.createElement("span");
        const name = doc.createElement("bdi");
        name.textContent = file.name;
        const size = doc.createElement("span");
        size.className = "o-hint"; size.dir = "ltr"; size.textContent = fileSize(file.size);
        text.append(name, size);
        const remove = doc.createElement("button");
        remove.type = "button"; remove.className = "o-iconbtn"; remove.textContent = "×";
        remove.setAttribute("aria-label", fmt(picker.dataset.msgRemove || "Remove {0}", file.name));
        remove.addEventListener("click", () => { chosen.splice(index, 1); syncInput(); render(); showError(""); });
        if (file.type.startsWith("image/")) {
          const thumbnail = doc.createElement("img");
          thumbnail.alt = "";   // decorative: the file name is read out next to it
          thumbnail.src = URL.createObjectURL(file);
          previews.push(thumbnail.src);
          item.append(thumbnail);
        }
        item.append(text, remove);
        return item;
      }));
      // A form that needs a file has nothing to send until one is chosen.
      if (needsFile) form.querySelectorAll('button[type="submit"]').forEach((button) => { button.disabled = chosen.length === 0; });
    }
    function addFiles(files) {
      let problem = "";
      for (const file of files) {
        const extension = file.name.split(".").pop().toLowerCase();
        if (!types.includes(extension)) { problem = fmt(picker.dataset.msgType || "{0}: type not allowed.", file.name); continue; }
        if (file.size > maxBytes) { problem = fmt(picker.dataset.msgSize || "{0}: file too large ({1} MB max).", file.name, Math.floor(maxBytes / 1048576)); continue; }
        if (chosen.some((x) => x.name === file.name && x.size === file.size && x.lastModified === file.lastModified)) continue;
        if (maxFiles === 1) chosen = [];   // a single-file picker replaces the earlier choice
        if (chosen.length >= maxFiles) { problem = fmt(picker.dataset.msgCount || "Up to {0} files.", maxFiles); break; }
        chosen.push(file);
      }
      syncInput(); render(); showError(problem);
    }
    picker.querySelector("[data-o-pick]").addEventListener("click", () => input.click());
    input.addEventListener("change", () => addFiles([...input.files]));
    // Drag and drop goes through the same checks as the button.
    const carriesFiles = (event) => [...(event.dataTransfer?.types || [])].includes("Files");
    picker.addEventListener("dragover", (event) => { if (carriesFiles(event)) { event.preventDefault(); picker.classList.add("is-dragging"); } });
    picker.addEventListener("dragleave", (event) => { if (!picker.contains(event.relatedTarget)) picker.classList.remove("is-dragging"); });
    picker.addEventListener("drop", (event) => {
      if (!carriesFiles(event)) return;
      event.preventDefault();
      picker.classList.remove("is-dragging");
      addFiles([...event.dataTransfer.files]);
    });
    // Dialogs reset their form each time they open: start again with an empty list.
    form?.addEventListener("reset", () => { chosen = []; setTimeout(() => { render(); showError(""); }, 0); });
    render();
  }

  function init() {
    doc.querySelectorAll("[data-o-picker]").forEach(setupPicker);
    doc.querySelectorAll("form[data-o-placement]").forEach(filterPlacement);
    doc.querySelectorAll("img[data-o-hide-on-error]").forEach((img) => { if (img.complete && img.naturalWidth === 0) img.remove(); });
    showFlash();
    doc.querySelectorAll("dialog[data-o-open-on-load]").forEach((dialog) => { if (!dialog.open) dialog.showModal(); });
    const wanted = new URLSearchParams(location.search).get("dialog");
    if (wanted) {
      const dialog = doc.getElementById(wanted);
      if (dialog instanceof HTMLDialogElement && !dialog.open) open(dialog, null);
    }
  }
  if (doc.readyState === "loading") doc.addEventListener("DOMContentLoaded", init); else init();

  window.OrbitUI = { toast, flash, open, close, confirm: confirmAction, wizardGo, setupPicker };
})();
