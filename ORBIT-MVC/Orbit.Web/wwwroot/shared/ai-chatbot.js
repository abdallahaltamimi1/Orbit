/* ORBIT floating assistant (Phase 5.2.5): behaviour of the widget drawn by Views/Shared/Components/AiChatbot.
   Rules this file follows:
   - SAFE RENDERING: everything that comes from the server (answers, titles, excerpts, link names) is put into the page with
     textContent / createTextNode only. Nothing is ever assigned to innerHTML, so model output can never become markup.
   - The browser keeps only the OPEN/MINIMIZED state and an opaque conversation id in sessionStorage - never the messages.
     The messages live on the server and belong to the signed-in person; after a page change the widget asks for them again.
   - Links come from the server (existing pages of the person's own sidebar) and are still checked here: same-site paths only.
   - One request at a time: while an answer is pending, sending is blocked; "Stop" aborts the request, which cancels the model call. */
(() => {
  "use strict";

  const root = document.getElementById("orbit-chat");
  const configElement = document.getElementById("oc-config");
  if (!root || !configElement) return;

  const config = JSON.parse(configElement.textContent);
  const ui = config.ui;
  const panel = root.querySelector("#oc-panel");
  const launcher = root.querySelector("#oc-launcher");
  const list = root.querySelector("#oc-messages");
  const suggestions = root.querySelector("#oc-suggestions");
  const form = root.querySelector("#oc-form");
  const input = root.querySelector("#oc-input");
  const sendButton = root.querySelector("#oc-send");
  const stopButton = root.querySelector("#oc-stop");
  const minimizeButton = root.querySelector('[data-oc="minimize"]');
  const newButton = root.querySelector('[data-oc="new"]');
  const historyButton = root.querySelector('[data-oc="history"]');
  const historyView = root.querySelector("#oc-history");
  const historyRows = historyView.querySelector("ul");
  const historyStatus = historyView.querySelector('[role="status"]');
  const backButton = historyView.querySelector("button");
  const body = root.querySelector(".oc-body");
  let loading = false;
  let initialized = false;
  const token = root.querySelector('input[name="__RequestVerificationToken"]')?.value ?? "";

  const KEY_STATE = "orbit.chat.state";
  const KEY_CONVERSATION = "orbit.chat.conversation";
  const store = {
    get: (key) => { try { return sessionStorage.getItem(key); } catch { return null; } },
    set: (key, value) => { try { value === null ? sessionStorage.removeItem(key) : sessionStorage.setItem(key, value); } catch { /* storage may be blocked */ } }
  };

  let conversationId = store.get(KEY_CONVERSATION);
  let pending = null;          // the AbortController of the request being answered, or null
  let lastQuestion = "";
  let userMessages = 0;

  /* ---------- small DOM helpers (text only) ---------- */
  const make = (tag, className, text) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
  };
  const isSafePath = (href) => typeof href === "string" && href.startsWith("/") && !href.startsWith("//") && !href.includes("\\");
  const scrollToEnd = () => { list.scrollTop = list.scrollHeight; };

  /* ---------- panel state: closed, open, minimized ---------- */
  function setState(state, { focus = true } = {}) {
    if (state !== "closed" && !initialized) {
      initialized = true;
      restoreConversation();
    }
    root.dataset.state = state;
    panel.hidden = state === "closed";
    launcher.setAttribute("aria-expanded", String(state !== "closed"));
    // While minimized the minimize button becomes "restore size".
    const label = state === "minimized" ? ui.Restore : ui.Minimize;
    minimizeButton.setAttribute("aria-label", label);
    minimizeButton.title = label;
    store.set(KEY_STATE, state);
    if (!focus) return;
    if (state === "open") { (historyView.hidden ? input : backButton).focus(); scrollToEnd(); }
    else if (state === "closed") launcher.focus();
    else minimizeButton.focus();
  }

  launcher.addEventListener("click", () => setState("open"));
  root.querySelector('[data-oc="close"]').addEventListener("click", () => setState("closed"));
  minimizeButton.addEventListener("click", () => setState(root.dataset.state === "minimized" ? "open" : "minimized"));
  panel.addEventListener("keydown", (event) => { if (event.key === "Escape") { event.stopPropagation(); setState("closed"); } });
  root.querySelector(".oc-head").addEventListener("click", (event) => {
    if (root.dataset.state === "minimized" && !event.target.closest("button")) setState("open");
  });

  /* ---------- rendering ---------- */
  /** Splits text into paragraphs and turns [S1] markers into small buttons that point at the listed source. */
  function fillBubble(bubble, text, citations) {
    const known = new Set((citations ?? []).map((citation) => citation.marker));
    for (const line of String(text).split(/\n+/)) {
      if (!line.trim()) continue;
      const paragraph = make("p");
      paragraph.dir = "auto";
      for (const part of line.split(/(\[S\d+\])/)) {
        const marker = /^\[(S\d+)\]$/.exec(part)?.[1];
        if (marker && known.has(marker)) {
          const button = make("button", "oc-marker oc-cite-btn", marker.slice(1));
          button.type = "button";
          button.dataset.marker = marker;
          paragraph.append(button);
        } else if (!marker) paragraph.append(document.createTextNode(part));
      }
      bubble.append(paragraph);
    }
  }

  function renderCitations(message, citations) {
    if (!citations?.length) return;
    const details = make("details", "oc-cites");
    details.append(make("summary", "", `${ui.Sources} (${citations.length})`));
    for (const citation of citations) {
      const item = make("div", "oc-cite");
      item.dataset.marker = citation.marker;
      item.append(make("div", "oc-cite-title", `[${citation.marker.slice(1)}] ${citation.title}`));
      const pages = citation.pageStart === citation.pageEnd ? `${citation.pageStart}` : `${citation.pageStart}-${citation.pageEnd}`;
      item.append(make("div", "oc-cite-meta", `${ui.Version} ${citation.version} · ${ui.Page} ${pages}`));
      if (citation.excerpt) item.append(make("p", "oc-cite-excerpt", citation.excerpt));
      details.append(item);
    }
    message.append(details);
  }

  function renderLinks(message, links) {
    const safe = (links ?? []).filter((link) => isSafePath(link.href));
    if (!safe.length) return;
    const box = make("div", "oc-links");
    box.append(make("span", "oc-links-title", ui.Related));
    const row = make("div", "oc-linkrow");
    for (const link of safe) {
      const anchor = make("a", "oc-link", link.label);
      anchor.href = link.href;   // a same-site path from the server; the browser navigates normally
      row.append(anchor);
    }
    box.append(row);
    message.append(box);
  }

  /**
   * A records answer: the figures the server computed, the rows as a table, and the paging notice. Everything is plain text built with
   * textContent (never HTML). Choice buttons (an ambiguous class or student name) send the choice as the next message.
   */
  function renderRecords(message, records) {
    if (!records) return;
    const box = make("div", "oc-records");
    if (records.facts?.length) {
      const facts = make("dl", "oc-facts");
      for (const fact of records.facts) { facts.append(make("dt", "", fact.label)); facts.append(make("dd", "", fact.value)); }
      box.append(facts);
    }
    if (records.columns?.length && records.rows?.length) {
      const wrap = make("div", "oc-table-wrap");
      wrap.tabIndex = 0;
      const table = make("table", "oc-table");
      if (records.title) table.append(make("caption", "", records.title));
      const head = make("tr");
      for (const column of records.columns) { const th = make("th", "", column); th.scope = "col"; head.append(th); }
      const thead = make("thead");
      thead.append(head);
      table.append(thead);
      const body = make("tbody");
      for (const row of records.rows) { const tr = make("tr"); for (const cell of row) tr.append(make("td", "", cell)); body.append(tr); }
      table.append(body);
      wrap.append(table);
      box.append(wrap);
    }
    if (records.scope) box.append(make("p", "oc-records-note", records.scope));
    if (records.notice) box.append(make("p", "oc-records-note", records.notice));
    if (records.options?.length) {
      const row = make("div", "oc-linkrow");
      row.setAttribute("aria-label", ui.Choose);
      for (const option of records.options) {
        const button = make("button", "oc-link oc-choice", option);
        button.type = "button";
        button.addEventListener("click", () => send(option));
        row.append(button);
      }
      box.append(row);
    }
    if (records.hasMore) {
      const more = make("button", "oc-retry oc-more", ui.ShowMore);
      more.type = "button";
      more.addEventListener("click", () => { for (const b of list.querySelectorAll(".oc-more")) b.remove(); showMore(); });
      box.append(more);
    }
    message.append(box);
  }

  function addUser(text) {
    const message = make("div", "oc-msg user");
    const bubble = make("div", "oc-bubble", text);
    bubble.dir = "auto";
    message.append(bubble);
    list.append(message);
    scrollToEnd();
  }

  /** An assistant message. kind: "ok" (an answer) or "error" (a problem, drawn in the error colour). */
  function addAssistant({ text, citations, links, kind = "ok", retry = false, answerKind = null, records = null }) {
    const message = make("div", `oc-msg ai${kind === "error" ? " error" : ""}`);
    // Which kind of answer this is: the person's own ORBIT records, or the approved learning sources.
    if (kind !== "error" && answerKind === "records") message.append(make("span", "oc-origin records", ui.FromRecords));
    else if (kind !== "error" && citations?.length) message.append(make("span", "oc-origin", ui.FromSources));
    const bubble = make("div", "oc-bubble");
    fillBubble(bubble, text, citations);
    message.append(bubble);
    renderRecords(message, records);
    renderCitations(message, citations);
    renderLinks(message, links);
    if (retry) {
      const button = make("button", "oc-retry", ui.Retry);
      button.type = "button";
      button.addEventListener("click", () => { message.remove(); send(lastQuestion, { repeat: true }); });
      message.append(button);
    }
    list.append(message);
    scrollToEnd();
    return message;
  }

  function addNote(text) {
    list.append(make("div", "oc-note", text));
    scrollToEnd();
  }

  function showGreeting() {
    list.replaceChildren();
    addAssistant({ text: config.greeting });
    suggestions.replaceChildren();
    for (const question of config.suggestions) {
      const chip = make("button", "oc-chip", question);
      chip.type = "button";
      chip.dir = "auto";
      chip.addEventListener("click", () => send(question));
      suggestions.append(chip);
    }
    suggestions.hidden = false;
    userMessages = 0;
  }

  function showTyping() {
    const message = make("div", "oc-msg ai");
    message.dataset.typing = "true";
    const bubble = make("div", "oc-bubble oc-typing");
    bubble.setAttribute("role", "status");
    bubble.setAttribute("aria-label", ui.Thinking);
    bubble.append(make("i"), make("i"), make("i"));
    message.append(bubble);
    list.append(message);
    scrollToEnd();
    return message;
  }

  /* ---------- pending state and the composer ---------- */
  function setPending(controller) {
    pending = controller;
    sendButton.hidden = controller !== null;
    stopButton.hidden = controller === null;
    root.setAttribute("aria-busy", String(controller !== null));
    refreshSendButton();
  }
  function refreshSendButton() {
    newButton.disabled = historyButton.disabled = pending !== null || loading;
    backButton.disabled = loading;
    input.readOnly = loading;
    sendButton.disabled = pending !== null || loading || input.value.trim().length === 0;
  }
  function autosize() { input.style.blockSize = "auto"; input.style.blockSize = Math.min(input.scrollHeight, 120) + "px"; }

  input.addEventListener("input", () => { autosize(); refreshSendButton(); });
  input.addEventListener("keydown", (event) => {
    // Enter sends, Shift+Enter writes a new line; never while an IME is still composing a character.
    if (event.key === "Enter" && !event.shiftKey && !event.isComposing) { event.preventDefault(); form.requestSubmit(); }
  });
  form.addEventListener("submit", (event) => { event.preventDefault(); send(input.value); });
  stopButton.addEventListener("click", () => pending?.abort());

  /* ---------- talking to the server ---------- */
  async function send(rawText, { repeat = false } = {}) {
    const text = String(rawText).trim();
    if (pending || loading || !text || text.length > config.maxChars) return;   // duplicate submissions and empty messages stop here
    lastQuestion = text;
    if (!repeat) {
      addUser(text);
      userMessages += 1;
      suggestions.hidden = true;
    }
    input.value = "";
    autosize();
    const typing = showTyping();
    const controller = new AbortController();
    setPending(controller);
    try {
      const response = await fetch("/ai/chat/messages", {
        method: "POST", credentials: "same-origin", signal: controller.signal,
        headers: { "Content-Type": "application/json", "RequestVerificationToken": token, "X-Requested-With": "XMLHttpRequest" },
        body: JSON.stringify({ conversationId, message: text })
      });
      typing.remove();
      await handleResponse(response);
    } catch (error) {
      typing.remove();
      if (error?.name === "AbortError") addNote(ui.Cancelled);
      else addAssistant({ text: ui.NetworkError, kind: "error", retry: true });
    } finally {
      setPending(null);
      if (root.dataset.state === "open") input.focus();
    }
  }

  async function handleResponse(response) {
    if (response.status === 401 || response.status === 403) return addAssistant({ text: ui.SignedOut, kind: "error" });
    if (response.status === 429) return addAssistant({ text: ui.TooMany, kind: "error", retry: true });
    let data = null;
    try { data = await response.json(); } catch { /* not JSON */ }
    if (!data || (!response.ok && response.status !== 409)) return addAssistant({ text: ui.ServerError, kind: "error", retry: response.status >= 500 });

    if (conversationId && data.conversationId !== conversationId && userMessages > 1) addNote(ui.Expired);
    conversationId = data.conversationId;
    store.set(KEY_CONVERSATION, conversationId);

    const failed = ["Unavailable", "Timeout", "Error", "Busy", "QuotaClosed", "Rejected"].includes(data.status);
    const canRetry = ["Unavailable", "Timeout", "Error", "Busy"].includes(data.status);
    if (data.status === "Cancelled") return addNote(ui.Cancelled);
    addAssistant({ text: data.text, citations: data.citations, links: data.links, kind: failed ? "error" : "ok", retry: canRetry, answerKind: data.kind, records: data.records });
  }

  /** The next page of the last records answer (the server re-checks the person's permissions for every page). */
  async function showMore() {
    if (pending || loading || !conversationId) return;
    addUser(ui.ShowMore);
    const typing = showTyping();
    const controller = new AbortController();
    setPending(controller);
    try {
      const response = await fetch(`/ai/chat/conversations/${encodeURIComponent(conversationId)}/more`, {
        method: "POST", credentials: "same-origin", signal: controller.signal,
        headers: { "RequestVerificationToken": token, "X-Requested-With": "XMLHttpRequest" }
      });
      typing.remove();
      await handleResponse(response);
    } catch (error) {
      typing.remove();
      if (error?.name === "AbortError") addNote(ui.Cancelled);
      else addAssistant({ text: ui.NetworkError, kind: "error" });
    } finally {
      setPending(null);
    }
  }

  // Serialize list, transcript and delete requests with the existing composer.
  // The server checks ownership and source access again when a thread opens.
  async function historyRequest(path = "", deleting = false) {
    const response = await fetch("/ai/chat/conversations" + path, {
      method: deleting ? "POST" : "GET", cache: "no-store", redirect: "error",
      headers: { "X-Requested-With": "XMLHttpRequest", ...(deleting ? { RequestVerificationToken: token } : {}) },
      signal: AbortSignal.timeout(15000)
    });
    if (response.status === 429) throw new Error(ui.TooMany);
    if (response.status === 404 && !deleting) return null;
    if (!response.ok) throw new Error();
    return deleting ? null : response.json();
  }

  async function withHistory(action) {
    if (pending || loading) return;
    loading = true;
    refreshSendButton();
    historyStatus.textContent = ui.HistoryLoading;
    historyRows.inert = true;
    try {
      await action();
    } catch (error) {
      const message = error.message === ui.TooMany ? ui.TooMany : ui.HistoryFailed;
      if (historyView.hidden) {
        conversationId = null;
        addNote(message);
      } else historyStatus.textContent = message;
    } finally {
      historyRows.inert = false;
      loading = false;
      refreshSendButton();
      if (!historyView.hidden && root.dataset.state === "open") backButton.focus();
    }
  }

  function selectConversation(id) {
    conversationId = id;
    // An explicit new chat stays blank across navigation. A fresh tab resumes latest.
    store.set(KEY_CONVERSATION, id ?? "");
    showGreeting();
    lastQuestion = "";
    input.value = "";
    autosize();
  }

  function showChat() {
    historyView.hidden = true;
    body.hidden = form.hidden = false;
    historyButton.setAttribute("aria-expanded", "false");
    if (root.dataset.state === "open") {
      input.focus();
      scrollToEnd();
    }
  }

  async function transcript(id, initial = false) {
    const data = await historyRequest("/" + encodeURIComponent(id));
    if (!data) {
      if (id === conversationId) selectConversation(null);
      if (!initial) {
        await listHistory();
        historyStatus.textContent = ui.HistoryMissing;
      }
      return;
    }
    selectConversation(data.conversationId);
    for (const turn of data.turns) {
      if (turn.fromUser) { addUser(turn.text); userMessages += 1; }
      else addAssistant({ text: turn.text, citations: turn.citations, links: turn.links, kind: ["Answered", "NoSources"].includes(turn.status) ? "ok" : "error",
        answerKind: turn.kind, records: turn.records ? { ...turn.records, hasMore: false } : null });
    }
    suggestions.hidden = userMessages > 0;
    if (!initial) showChat();
    else scrollToEnd();
  }

  async function listHistory() {
    const { conversations } = await historyRequest();
    historyRows.replaceChildren();
    historyStatus.textContent = conversations.length ? "" : ui.HistoryEmpty;
    const dates = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { dateStyle: "medium", timeStyle: "short" });
    for (const item of conversations) {
      const row = make("li", "oc-thread");
      const open = make("button", "oc-thread-open");
      const date = make("time", "", dates.format(new Date(item.lastUsedAt)));
      date.dateTime = item.lastUsedAt;
      open.append(make("bdi", "", item.title), date);
      if (item.id === conversationId) open.setAttribute("aria-current", "true");
      open.addEventListener("click", () => withHistory(() => transcript(item.id)));
      const remove = make("button", "oc-thread-delete", ui.HistoryDelete);
      remove.setAttribute("aria-label", ui.HistoryDelete + " — " + item.title);
      remove.addEventListener("click", async () => {
        if (!window.OrbitUI) await import("/shared/orbit-ui.js");
        if (!await window.OrbitUI.confirm({ title: ui.HistoryConfirm, message: item.title, ok: ui.HistoryDelete, tone: "danger" })) return;
        withHistory(async () => {
          await historyRequest("/" + encodeURIComponent(item.id) + "/delete", true);
          if (item.id === conversationId) selectConversation(null);
          row.remove();
          historyStatus.textContent = historyRows.childElementCount ? ui.HistoryDeleted : ui.HistoryEmpty;
        });
      });
      row.append(open, remove);
      historyRows.append(row);
    }
  }

  historyButton.addEventListener("click", () => {
    if (root.dataset.state === "minimized") setState("open", { focus: false });
    if (!historyView.hidden) return showChat();
    historyButton.setAttribute("aria-expanded", "true");
    historyRows.replaceChildren();
    historyView.hidden = false;
    body.hidden = form.hidden = true;
    backButton.focus();
    withHistory(listHistory);
  });
  backButton.addEventListener("click", showChat);
  newButton.addEventListener("click", () => {
    selectConversation(null);
    if (root.dataset.state === "minimized") setState("open", { focus: false });
    showChat();
    refreshSendButton();
  });

  function restoreConversation() {
    showGreeting();
    if (conversationId !== "") withHistory(() => transcript(conversationId || "latest", true));
    else conversationId = null;
  }

  // Citation markers in an answer jump to the matching source entry.
  list.addEventListener("click", (event) => {
    const button = event.target.closest(".oc-marker");
    if (!button) return;
    const message = button.closest(".oc-msg");
    const target = message?.querySelector(`.oc-cite[data-marker="${button.dataset.marker}"]`);
    const details = message?.querySelector(".oc-cites");
    if (!target || !details) return;
    details.open = true;
    target.classList.add("flash");
    target.scrollIntoView({ block: "nearest" });
    setTimeout(() => target.classList.remove("flash"), 1400);
  });

  /* ---------- start ---------- */
  const saved = store.get(KEY_STATE);
  setState(saved === "open" || saved === "minimized" ? saved : "closed", { focus: false });
  refreshSendButton();
})();
