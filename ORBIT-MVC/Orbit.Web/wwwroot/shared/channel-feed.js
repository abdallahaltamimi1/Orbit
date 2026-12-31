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

  /* ---------- 1. Tabs: show only the posts of the chosen type ---------- */
  // Assignments and Members are pages of their own. Razor still writes data-cf-filter="" on their links (it never leaves out a data- attribute),
  // so an empty value means "an ordinary link". Taking those links as filters marked both of them as the current tab and never opened their pages.
  const tabs = [...page.querySelectorAll('[data-cf-filter]:not([data-cf-filter=""])')];
  let activeFilter = "all";

  function matchesFilter(post) {
    if (activeFilter === "all") return post.dataset.kind !== "Lesson";
    if (activeFilter === "files") return false;   // the Files tab has a list of its own
    return post.dataset.kind === activeFilter;
  }
  function applyFilter() {
    const posts = [...page.querySelectorAll("[data-cf-post]")];
    posts.forEach((post) => {
      post.hidden = !matchesFilter(post);
      if (post.hidden) post.querySelectorAll("video").forEach((video) => video.pause());   // no sound from a tab that is not shown
    });
    const files = page.querySelector("[data-cf-file-list]");
    if (files) files.hidden = activeFilter !== "files";
    const chips = page.querySelector("[data-cf-chips]");
    if (chips) chips.hidden = activeFilter !== "all" && activeFilter !== "Announcement";
    // The announcements are a part of the posts. The button for a new post belongs to the Posts tab only.
    const tab = activeFilter === "Announcement" ? "all" : activeFilter;
    const composer = page.querySelector("[data-cf-composer]");
    if (composer) composer.hidden = tab !== "all";
    // A unit that the reader chose (channel-head.js) leaves out more: those items have the class is-off-topic.
    const items = activeFilter === "files" ? [...page.querySelectorAll("[data-cf-file-list] > li")] : posts.filter((post) => !post.hidden);
    // Each tab says in its own words that it is empty. The other message is for a tab whose items all belong to another unit.
    page.querySelectorAll("[data-cf-empty]").forEach((note) => { note.hidden = note.dataset.cfEmpty !== tab || items.length > 0; });
    const offTopic = page.querySelector("[data-cf-filter-empty]");
    if (offTopic) offTopic.hidden = items.length === 0 || items.some((item) => !item.classList.contains("is-off-topic"));
  }
  document.addEventListener("orbit:topic", applyFilter);
  function selectTab(tab) {
    activeFilter = tab.dataset.cfFilter;
    tabs.forEach((other) => {
      if (other.matches("button")) { other.setAttribute("aria-pressed", String(other === tab)); return; }
      // The announcements are a part of the posts, so their tab stays the current one.
      const on = other.dataset.cfFilter === (activeFilter === "Announcement" ? "all" : activeFilter);
      if (on) other.setAttribute("aria-current", "page"); else other.removeAttribute("aria-current");
    });
    applyFilter();
    // The choice stays in the address, so a reload, or saving the settings of the channel, comes back to it.
    const address = new URL(location.href);
    if (activeFilter === "all") address.searchParams.delete("show"); else address.searchParams.set("show", activeFilter);
    if (address.href !== location.href) history.replaceState(history.state, "", address);
  }
  tabs.forEach((tab) => tab.addEventListener("click", (event) => {
    if (event.ctrlKey || event.metaKey || event.shiftKey) return;   // a new tab or window opens the link as usual
    event.preventDefault();
    // Pressing the chip of the announcements a second time shows all posts again.
    selectTab(tab.matches("button[aria-pressed=true]") ? tabFor("all") : tab);
  }));
  const tabFor = (filter) => tabs.find((tab) => tab.dataset.cfFilter === filter);
  selectTab(tabFor(new URLSearchParams(location.search).get("show")) || tabFor("all"));

  /* A link to one post (a notification, a search result, the name under a file) opens the tab the post is on. */
  function showPost(id) {
    const post = document.getElementById("post-" + id);
    if (!post) return;
    if (post.hidden) selectTab(tabFor(post.dataset.kind === "Lesson" ? "Lesson" : "all"));
    if (post.classList.contains("is-off-topic")) document.dispatchEvent(new CustomEvent("orbit:topic-clear"));
    post.scrollIntoView({ block: "start" });
  }
  function showLinked() { if (location.hash.startsWith("#post-")) showPost(location.hash.slice(6)); }
  addEventListener("hashchange", showLinked);
  showLinked();
  page.addEventListener("click", (event) => {
    const link = event.target.closest("[data-cf-goto]");
    if (link) { event.preventDefault(); showPost(link.dataset.cfGoto); }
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
     We swap in only the card that changed. The dialogs that edit and delete a comment use the same way: their address holds the post.
     A failure is said in the dialog, or in a short message when the form is on the card, and what was typed stays. */
  function toast(text, tone) {
    if (window.OrbitUI?.toast) window.OrbitUI.toast(text, { tone });
  }
  /* Puts the new card in the place of the old one. A video in it stays the same element, because a video that is moved or made again stops playing:
     then only what stands before and after it is exchanged. */
  function refreshCard(oldCard, newCard) {
    const video = oldCard.querySelector(":scope > [data-cf-video]"), next = newCard.querySelector(":scope > [data-cf-video]");
    if (!video || !next) { oldCard.replaceWith(newCard); return newCard; }
    while (video.previousSibling) video.previousSibling.remove();
    while (video.nextSibling) video.nextSibling.remove();
    const nodes = [...newCard.childNodes], at = nodes.indexOf(next);
    video.before(...nodes.slice(0, at));
    video.after(...nodes.slice(at + 1));
    return oldCard;
  }
  async function submitInPlace(form) {
    const postId = form.dataset.cfPostId || /\/posts\/([0-9a-f-]+)\//i.exec(form.action)?.[1];
    const dialog = form.closest("dialog");
    const problem = dialog?.querySelector(".o-modal-error");
    problem?.classList.remove("on");
    const button = form.querySelector("button[type=submit]");
    if (button) button.disabled = true;
    try {
      const response = await fetch(form.action, {
        method: "POST", body: new FormData(form), credentials: "same-origin",
        headers: { "X-Requested-With": "XMLHttpRequest", "X-Orbit-Validation": "fields" }
      });
      if (!response.ok && await window.OrbitValidation?.response(form, response)) {
        if (button) button.disabled = false;
        return;
      }
      if (!response.ok) throw new Error(String(response.status));
      const fresh = new DOMParser().parseFromString(await response.text(), "text/html");
      const newCard = fresh.getElementById("post-" + postId);
      const oldCard = document.getElementById("post-" + postId);
      if (!newCard || !oldCard) { location.reload(); return; }
      if (dialog) { dialog.close(); if (button) button.disabled = false; toast(form.dataset.cfSuccess, "success"); }
      const wasOpen = !oldCard.querySelector(".cf-comments")?.hidden;
      const card = refreshCard(oldCard, newCard);
      if (wasOpen) { const toggle = card.querySelector("[data-cf-comments-toggle]"); if (toggle) setComments(toggle, true); }
      applyFilter();
      // Keep the keyboard where the user was, because the old button no longer exists.
      if (dialog) card.querySelector("[data-cf-comments-toggle]")?.focus();
      else card.querySelector(form.hasAttribute("data-cf-comment-form") ? ".cf-comment-input input" : ".cf-act[aria-pressed]")?.focus();
    } catch {
      if (button) button.disabled = false;
      if (problem) { problem.querySelector(".o-modal-error-text").textContent = message("Failed"); problem.classList.add("on"); }
      else toast(message("Failed"), "danger");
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
    const time = dialog.querySelector("[data-cf-edit-time]");   // only a post that still waits has a time to change
    if (time) time.hidden = trigger.dataset.waiting !== "true";
  });

  /* ---------- 5. Field validation with clear messages (before anything is sent) ---------- */
  document.addEventListener("submit", (event) => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.hasAttribute("data-cf-validate")) return;
    let firstInvalid = null;
    form.querySelectorAll("[data-cf-required]").forEach((field) => {
      const error = field.parentElement.querySelector(".cf-field-error");
      // Video metadata is required only after a video has been chosen and its fields enabled.
      const empty = !field.disabled && field.value.trim() === "";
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
