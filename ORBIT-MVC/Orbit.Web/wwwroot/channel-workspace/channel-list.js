/* "My channels" page behaviour. Three small jobs, each in its own section below:
   1. Filter (the kinds of channels, one card may have two), search and paging of the cards that the server already rendered.
   2. Create channel and change invitation code: post the existing forms with fetch, then show the result in the shared dialogs.
   3. Copy buttons (channel ID, invitation code).
   The shared dialogs, menus and confirmations come from /shared/orbit-ui.js (window.OrbitUI); nothing here replaces them. */
(function () {
  "use strict";

  const page = document.querySelector("[data-tc-page]");
  if (!page) return;
  const text = (name) => page.dataset[name] || "";
  const fill = (template, ...values) => template.replace(/\{(\d+)\}/g, (_, index) => values[Number(index)] ?? "");

  /* ---------- 1. Filter, search and paging ---------- */
  const PAGE_SIZE = 9;
  const cards = [...page.querySelectorAll("[data-tc-card]")];
  const filterButtons = [...page.querySelectorAll("[data-tc-filter]")];
  const searchInput = page.querySelector("[data-tc-search]");
  const emptyMessage = page.querySelector("[data-tc-empty]");
  const pager = page.querySelector("[data-tc-pager]");
  const pagesBox = page.querySelector("[data-tc-pages]");
  const rangeText = page.querySelector("[data-tc-range]");
  let activeFilter = filterButtons.find((button) => button.getAttribute("aria-pressed") === "true")?.dataset.tcFilter || "all";
  let currentPage = 1;

  // Compare text without case, Arabic diacritics or alef/yeh/teh-marbuta variants, so "فيزياء" finds "الفيزياء".
  function fold(value) {
    return (value || "").toLowerCase().normalize("NFKD")
      .replace(/[ً-ٰٟـ]/g, "")
      .replace(/[أإآ]/g, "ا").replace(/ى/g, "ي").replace(/ة/g, "ه").trim();
  }

  function matchingCards() {
    const query = fold(searchInput ? searchInput.value : "");
    return cards.filter((card) => {
      const kindMatches = activeFilter === "all" || card.dataset.tcKind.split(" ").includes(activeFilter);
      return kindMatches && (!query || fold(card.dataset.tcText).includes(query));
    });
  }

  function pageButton(label, content, onClick, extraClass, disabled, current) {
    const link = document.createElement("a");
    link.setAttribute("role", "button");
    link.tabIndex = disabled ? -1 : 0;
    link.setAttribute("aria-label", label);
    if (extraClass) link.className = extraClass;
    if (disabled) link.setAttribute("aria-disabled", "true");
    if (current) link.setAttribute("aria-current", "page");
    if (typeof content === "string") link.textContent = content; else link.append(content.cloneNode(true));
    if (!disabled) {
      link.addEventListener("click", () => onClick());
      link.addEventListener("keydown", (event) => { if (event.key === "Enter" || event.key === " ") { event.preventDefault(); onClick(); } });
    }
    return link;
  }

  function drawPager(total, pageCount) {
    pager.hidden = pageCount <= 1;
    if (pageCount <= 1) return;
    const first = (currentPage - 1) * PAGE_SIZE + 1;
    const last = Math.min(total, currentPage * PAGE_SIZE);
    rangeText.textContent = fill(text("msgShowing"), first, last, total);
    pagesBox.replaceChildren();
    // The arrow icon is copied from a hidden shared icon on the page, so the pager uses the same icon set as everything else.
    const arrow = page.querySelector("[data-tc-arrow] svg");
    pagesBox.append(pageButton(text("msgPrev"), arrow, () => goToPage(currentPage - 1), "tc-prev", currentPage === 1));
    for (let number = 1; number <= pageCount; number += 1) {
      pagesBox.append(pageButton(fill(text("msgPage"), number), String(number), () => goToPage(number), "", false, number === currentPage));
    }
    pagesBox.append(pageButton(text("msgNext"), arrow, () => goToPage(currentPage + 1), "tc-next", currentPage === pageCount));
  }

  function goToPage(number) {
    currentPage = number;
    render();
    page.querySelector("[data-tc-grid]")?.scrollIntoView({ block: "nearest" });
  }

  // Shows only the cards on the current page that match the filter and the search.
  function render() {
    const matches = matchingCards();
    const pageCount = Math.max(1, Math.ceil(matches.length / PAGE_SIZE));
    if (currentPage > pageCount) currentPage = pageCount;
    const visible = new Set(matches.slice((currentPage - 1) * PAGE_SIZE, currentPage * PAGE_SIZE));
    cards.forEach((card) => { card.hidden = !visible.has(card); });
    emptyMessage.hidden = matches.length > 0;
    drawPager(matches.length, pageCount);
  }

  if (cards.length > 0) {
    filterButtons.forEach((button) => button.addEventListener("click", () => {
      activeFilter = button.dataset.tcFilter;
      filterButtons.forEach((other) => other.setAttribute("aria-pressed", String(other === button)));
      currentPage = 1;
      render();
    }));
    searchInput.addEventListener("input", () => { currentPage = 1; render(); });
    render();
  }

  /* ---------- 2. Create channel / change invitation code ---------- */
  // These two forms post to existing endpoints. A public channel answers with a redirect to the new channel; a private one (or a
  // changed code) answers with a small page that contains the invitation code once. Either way we stay on this page.
  const codeDialog = document.getElementById("tc-code");

  function showFormError(form, message) {
    const box = form.closest("dialog")?.querySelector(".o-modal-error");
    if (!box) return;
    box.querySelector(".o-modal-error-text").textContent = message;
    box.classList.add("on");
  }
  function clearFormError(form) {
    form.closest("dialog")?.querySelectorAll(".o-modal-error").forEach((box) => box.classList.remove("on"));
  }
  function setFieldError(field, message) {
    const note = document.getElementById(field.getAttribute("aria-describedby"));
    field.setAttribute("aria-invalid", message ? "true" : "false");
    field.classList.toggle("is-invalid", Boolean(message));
    if (note) { note.textContent = message; note.hidden = !message; }
    // The subject list is the shared searchable select: its visible box copies the error state from the hidden <select>.
    if (field.matches("[data-o-combo]") && window.OrbitCombo) window.OrbitCombo.refresh(field);
  }
  // The control the person actually sees: the search box of a searchable select, or the field itself.
  function visibleControl(field) {
    return field.closest(".o-field")?.querySelector(".o-combo-input") || field;
  }

  // The same rules the server enforces, checked first so the teacher gets an instant message next to the field.
  function createFormIsValid(form) {
    const name = form.elements.namedItem("name");
    const subject = form.elements.namedItem("subjectId");
    setFieldError(name, name.value.trim() ? "" : text("msgNameRequired"));
    setFieldError(subject, subject.value ? "" : text("msgSubjectRequired"));
    const firstBad = !name.value.trim() ? name : !subject.value ? subject : null;
    if (firstBad) visibleControl(firstBad).focus();
    return !firstBad;
  }

  async function failureMessage(response) {
    // The server explains some refusals in plain text (for example "your plan does not allow this channel").
    if ((response.headers.get("content-type") || "").includes("text/plain")) {
      const detail = (await response.text()).trim();
      if (detail) return detail.slice(0, 300);
    }
    return text("msgFailed");
  }

  function showCode(code, channelId) {
    document.querySelectorAll("dialog[open]").forEach((dialog) => window.OrbitUI.close(dialog));
    codeDialog.querySelector("[data-tc-code-text]").textContent = code;
    codeDialog.querySelector("[data-tc-code-id]").textContent = channelId;
    window.OrbitUI.open(codeDialog);
  }
  // The code is shown once; when the teacher is done, reload so the list and the channel "version" are fresh.
  if (codeDialog) codeDialog.addEventListener("close", () => window.location.reload());

  async function sendForm(form) {
    const kind = form.dataset.tcCodeForm;
    clearFormError(form);
    if (kind === "create" && !createFormIsValid(form)) return;
    const buttons = [...form.querySelectorAll('button[type="submit"]')];
    buttons.forEach((button) => { button.disabled = true; button.setAttribute("aria-busy", "true"); });
    const restore = () => buttons.forEach((button) => { button.disabled = false; button.removeAttribute("aria-busy"); });
    try {
      // redirect: "manual" because a redirect only means "created"; we do not need to download the next page.
      const response = await fetch(form.action, {
        method: "POST", body: new FormData(form), credentials: "same-origin", redirect: "manual",
        headers: { "X-Requested-With": "XMLHttpRequest", "X-Orbit-Validation": "fields" }
      });
      if (response.type === "opaqueredirect") {
        window.OrbitUI.flash(text("msgCreated"));
        window.location.reload();
        return;
      }
      if (!response.ok) {
        restore();
        if (!await window.OrbitValidation?.response(form, response)) showFormError(form, await failureMessage(response));
        return;
      }
      const answer = new DOMParser().parseFromString(await response.text(), "text/html");
      const code = answer.querySelector("[data-join-code]")?.textContent.trim();
      const channelId = answer.querySelector("[data-join-channel-id]")?.textContent.trim();
      if (!code) { restore(); showFormError(form, text("msgFailed")); return; }
      if (kind === "create") window.OrbitUI.flash(text("msgCreated"));
      restore();
      showCode(code, channelId);
    } catch {
      restore();
      showFormError(form, text("msgFailed"));
    }
  }

  // orbit-ui.js listens first and, for the "change code" form, asks for confirmation (it stops the first submit, then submits
  // again after the teacher agrees). We only act on a submit that has not been stopped.
  document.addEventListener("submit", (event) => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.matches("[data-tc-code-form]") || event.defaultPrevented) return;
    event.preventDefault();
    sendForm(form);
  });

  // Typing again clears the message under a field.
  document.querySelectorAll("#tc-name, #tc-subject").forEach((field) => {
    field.addEventListener("input", () => setFieldError(field, ""));
    field.addEventListener("change", () => setFieldError(field, ""));
  });

  /* ---------- 3. Copy buttons ---------- */
  async function copyText(value, button) {
    try { await navigator.clipboard.writeText(value); } catch {
      // Clipboard access needs a secure page; fall back to selecting a temporary field.
      const field = document.createElement("textarea");
      field.value = value; field.setAttribute("readonly", ""); field.style.position = "fixed"; field.style.opacity = "0";
      document.body.append(field); field.select(); document.execCommand("copy"); field.remove();
    }
    window.OrbitUI.toast(text("msgCopied"), { tone: "success" });
    button?.focus();
  }
  document.addEventListener("click", (event) => {
    const direct = event.target.closest("[data-tc-copy]");
    if (direct) { copyText(direct.dataset.tcCopy, direct); return; }
    const indirect = event.target.closest("[data-tc-copy-from]");
    if (indirect) copyText(document.querySelector(indirect.dataset.tcCopyFrom)?.textContent.trim() || "", indirect);
  });
})();
