/* Channel feed behaviour (shared by school, teacher and student channel pages).
   Everything here is progressive enhancement: without JavaScript the forms still post to the same endpoints.
   Sections: 1 tabs filter · 2 comments panel · 3 like / comment without a full reload · 4 edit dialog · 5 field validation.
   The modals, menus, confirmations and the attachment picker (data-o-picker) come from shared/orbit-ui.js. */
(function () {
  "use strict";
  const page = document.querySelector("[data-cf-page]");
  if (!page) return;

  const channelId = page.dataset.channelId;
  const message = (name) => page.dataset["msg" + name] || "";
  const feed = page.querySelector("[data-cf-feed]");

  /* ---------- 1. Tabs: show only the posts of the chosen type ---------- */
  const tabs = [...page.querySelectorAll("[data-cf-filter]")];
  let activeFilter = "all";

  function matchesFilter(post) {
    if (activeFilter === "all") return true;
    if (activeFilter === "files") return post.dataset.hasFiles === "true";
    return post.dataset.kind === activeFilter;
  }
  function applyFilter() {
    const posts = [...page.querySelectorAll("[data-cf-post]")];
    let visible = 0;
    posts.forEach((post) => { post.hidden = !matchesFilter(post); if (!post.hidden) visible++; });
    const empty = page.querySelector("[data-cf-filter-empty]");
    if (empty) empty.hidden = visible > 0 || posts.length === 0;
  }
  function selectTab(tab) {
    activeFilter = tab.dataset.cfFilter;
    tabs.forEach((other) => {
      const on = other === tab;
      other.setAttribute("aria-selected", on ? "true" : "false");
      other.tabIndex = on ? 0 : -1;
    });
    feed?.setAttribute("aria-labelledby", tab.id);
    applyFilter();
  }
  tabs.forEach((tab) => tab.addEventListener("click", () => selectTab(tab)));
  // Arrow keys, Home and End move between tabs (the standard tab keyboard pattern).
  page.querySelector("[role=tablist]")?.addEventListener("keydown", (event) => {
    const index = tabs.indexOf(document.activeElement);
    if (index < 0) return;
    const rtl = document.documentElement.dir === "rtl";
    let next = -1;
    if (event.key === "ArrowRight") next = rtl ? index - 1 : index + 1;
    else if (event.key === "ArrowLeft") next = rtl ? index + 1 : index - 1;
    else if (event.key === "Home") next = 0;
    else if (event.key === "End") next = tabs.length - 1;
    if (next < 0) return;
    event.preventDefault();
    const target = tabs[(next + tabs.length) % tabs.length];
    target.focus();
    selectTab(target);
  });

  /* ---------- 2. Comments: collapsed until asked for; the open ones survive a reload ---------- */
  const storeKey = "orbit.cf.comments." + channelId;
  function openIds() {
    try { return JSON.parse(sessionStorage.getItem(storeKey) || "[]"); } catch { return []; }
  }
  function rememberOpen(id, open) {
    const ids = openIds().filter((x) => x !== id);
    if (open) ids.push(id);
    try { sessionStorage.setItem(storeKey, JSON.stringify(ids)); } catch { /* remembering is optional */ }
  }
  function setComments(toggle, open) {
    const panel = document.getElementById(toggle.dataset.cfCommentsToggle);
    if (!panel) return;
    panel.hidden = !open;
    toggle.setAttribute("aria-expanded", open ? "true" : "false");
    rememberOpen(panel.id, open);
  }
  function restoreComments(root) {
    const ids = openIds();
    root.querySelectorAll("[data-cf-comments-toggle]").forEach((toggle) => {
      if (ids.includes(toggle.dataset.cfCommentsToggle)) setComments(toggle, true);
    });
  }
  document.addEventListener("click", (event) => {
    const toggle = event.target.closest("[data-cf-comments-toggle]");
    if (toggle) {
      const open = toggle.getAttribute("aria-expanded") !== "true";
      setComments(toggle, open);
      if (open) document.getElementById(toggle.dataset.cfCommentsToggle)?.querySelector(".cf-comment-input input")?.focus();
      return;
    }
    const reply = event.target.closest("[data-cf-reply]");
    if (reply) {
      const form = reply.closest(".cf-comments")?.querySelector("[data-cf-comment-form]");
      if (!form) return;
      form.querySelector("[data-cf-parent-id]").value = reply.dataset.parentId;
      form.querySelector("[data-cf-replying-name]").textContent = reply.dataset.parentName;
      form.querySelector("[data-cf-replying]").hidden = false;
      form.querySelector("input[name=body]").focus();
      return;
    }
    const cancel = event.target.closest("[data-cf-cancel-reply]");
    if (cancel) {
      const form = cancel.closest("form");
      form.querySelector("[data-cf-parent-id]").value = "";
      form.querySelector("[data-cf-replying]").hidden = true;
    }
  });
  restoreComments(document);

  /* ---------- 3. Like and comment without leaving the page ----------
     The existing endpoints answer with a redirect back to this page, so fetch() receives the refreshed page.
     We swap in only the card that changed. If anything fails we fall back to a normal form post. */
  function toast(text) {
    if (window.OrbitUI?.toast) window.OrbitUI.toast(text, { tone: "danger" });
  }
  async function submitInPlace(form) {
    const postId = form.dataset.cfPostId;
    const button = form.querySelector("button[type=submit]");
    if (button) button.disabled = true;
    try {
      const response = await fetch(form.action, {
        method: "POST", body: new FormData(form), credentials: "same-origin",
        headers: { "X-Requested-With": "XMLHttpRequest" }
      });
      if (!response.ok) throw new Error(String(response.status));
      const fresh = new DOMParser().parseFromString(await response.text(), "text/html");
      const newCard = fresh.getElementById("post-" + postId);
      const oldCard = document.getElementById("post-" + postId);
      if (!newCard || !oldCard) { location.reload(); return; }
      const wasOpen = !oldCard.querySelector(".cf-comments")?.hidden;
      oldCard.replaceWith(newCard);
      if (wasOpen) { const toggle = newCard.querySelector("[data-cf-comments-toggle]"); if (toggle) setComments(toggle, true); }
      applyFilter();
      // Keep the keyboard where the user was, because the old button no longer exists.
      newCard.querySelector(form.hasAttribute("data-cf-comment-form") ? ".cf-comment-input input" : ".cf-act[aria-pressed]")?.focus();
    } catch {
      if (button) button.disabled = false;
      toast(message("Failed"));
    }
  }
  document.addEventListener("submit", (event) => {
    const form = event.target.closest("form[data-cf-ajax]");
    if (!form || event.defaultPrevented) return;
    if (form.querySelector("input[name=body]")?.value.trim() === "") { event.preventDefault(); return; }
    event.preventDefault();
    submitInPlace(form);
  });

  /* ---------- 4. Edit dialog: pre-select the post's type and offer only the allowed ones ---------- */
  document.addEventListener("click", (event) => {
    const trigger = event.target.closest("[data-cf-edit]");
    if (!trigger) return;
    const kind = trigger.dataset.kind;
    const dialog = document.getElementById("cf-edit");
    if (!dialog) return;
    dialog.querySelectorAll("[data-kind-option]").forEach((option) => {
      // A lesson cannot become another type and no other post can become a lesson.
      const allowed = kind === "Lesson" ? option.dataset.kindOption === "Lesson" : option.dataset.kindOption !== "Lesson";
      option.hidden = !allowed;
      option.querySelector("input").checked = option.dataset.kindOption === kind;
    });
  });

  /* ---------- 5. Field validation with clear messages (before anything is sent) ---------- */
  document.addEventListener("submit", (event) => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.hasAttribute("data-cf-validate")) return;
    let firstInvalid = null;
    form.querySelectorAll("[data-cf-required]").forEach((field) => {
      const error = field.parentElement.querySelector(".cf-field-error");
      const empty = field.value.trim() === "";
      field.setAttribute("aria-invalid", empty ? "true" : "false");
      if (error) { error.textContent = empty ? message("Required") : ""; error.hidden = !empty; }
      if (empty && !firstInvalid) firstInvalid = field;
    });
    if (firstInvalid) {
      // Stop here so the shared async submit (orbit-ui.js) never sees an invalid form.
      event.preventDefault();
      event.stopImmediatePropagation();
      firstInvalid.focus();
    }
  }, true);
  document.addEventListener("input", (event) => {
    const field = event.target;
    if (!field.matches?.("[data-cf-required]")) return;
    field.setAttribute("aria-invalid", "false");
    const error = field.parentElement.querySelector(".cf-field-error");
    if (error) error.hidden = true;
  });
})();
