/* The one ORBIT assistant of every role: behaviour of the widget drawn by Views/Shared/Components/AiChatbot.
   Rules this file follows:
   - An order opens a card (ai-chatbot-card.js). A message never carries anything out; only the confirm button of the card does.
   - The figures and tables of an answer are drawn by ai-chatbot-records.js: complete, with their headings and what they cover.
   - The open page is sent with a question (its address, assistant key, report and filters). It helps to understand the question; the server checks all of it.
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
  // The longest the widget waits for any request. The server sends it; the fallback covers a page drawn before it did.
  const timeoutMs = config.timeoutMs || 90000;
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
  const menuButton = root.querySelector("#oc-menu-button");
  const menu = root.querySelector("#oc-menu");
  const attachButton = root.querySelector("#oc-attach");
  const fileInput = root.querySelector("#oc-file");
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
  let card = null;             // the card of the open action, or null

  /* ---------- the open page ---------- */
  const ids = ["school", "year", "grade", "section", "subject", "teacher", "student"];
  const words = ["from", "to", "status", "role", "plan", "provider", "category"];
  /** What is selected on this page. A report page keeps window.orbitPage up to date (stage-six/host.js); another page sends what it was drawn with. */
  function openPage() {
    const place = window.orbitPage ?? config.page ?? {};
    const chosen = { school: config.page?.school, ...place.filters };
    const filters = {};
    for (const [name, value] of Object.entries(chosen)) {
      const text = String(value ?? "");
      if (ids.includes(name) ? /^[0-9a-f-]{36}$/i.test(text) : ["from", "to"].includes(name) ? /^\d{4}-\d{2}-\d{2}$/.test(text) : words.includes(name) && text !== "" && text.length <= 40) filters[name] = text;
    }
    return { path: location.pathname, key: config.page?.key ?? null, report: place.report ?? null, filters };
  }

  /* ---------- small DOM helpers (text only) ---------- */
  const make = (tag, className, text) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
  };
  const isSafePath = window.orbitAssistantNavigation.safe;
  const scrollToEnd = () => { list.scrollTop = list.scrollHeight; };

  /* ---------- panel state: closed, open, minimized ---------- */
  function setState(state, { focus = true } = {}) {
    if (state !== "closed" && !initialized) {
      initialized = true;
      // The robot's expressions are fetched once the chat is first opened, so a change of face never flashes empty.
      for (const mood of ["thinking", "speaking", "listening"]) new Image().src = `/shared/orbit-ai-guide/assets/stills/${mood}.webp`;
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
      appendWithMarkers(paragraph, line, known);
      bubble.append(paragraph);
    }
  }

  function markerButton(marker) {
    const button = make("button", "oc-marker oc-cite-btn", marker.slice(1));
    button.type = "button";
    button.dataset.marker = marker;
    return button;
  }

  function appendWithMarkers(element, line, known) {
    for (const part of line.split(/(\[S\d+\])/)) {
      const marker = /^\[(S\d+)\]$/.exec(part)?.[1];
      if (marker && known.has(marker)) element.append(markerButton(marker));
      else if (!marker) element.append(document.createTextNode(part));
    }
  }

  /**
   * An answer quoted from school documents: the direct answer, a warning when the documents disagree, then one short part per document
   * with its schedule and lines. Built with textContent only, like everything else from the server.
   */
  function fillSchool(bubble, school, citations) {
    const known = new Set((citations ?? []).map((citation) => citation.marker));
    bubble.classList.add("oc-school");
    bubble.dir = school.rtl ? "rtl" : "ltr";
    const line = (tag, className, text) => {
      const element = make(tag, className);
      element.dir = "auto";
      appendWithMarkers(element, text, known);
      return element;
    };
    // Each line finds its own direction. A line that names a document keeps the answer's direction, so an Arabic title in an English
    // answer does not turn the English around it.
    for (const sentence of school.answer) {
      const paragraph = make("p", "oc-school-answer");
      for (const text of sentence.split("\n")) {
        const row = line("span", "", text);
        if (text.startsWith("«")) row.dir = bubble.dir;
        paragraph.append(row);
      }
      bubble.append(paragraph);
    }
    if (school.warning) {
      const warning = line("p", "oc-alert", school.warning);
      warning.setAttribute("role", "note");
      bubble.append(warning);
    }
    for (const section of school.sections) {
      const box = make("section", "oc-school-part");
      // The whole part follows the language of the document, so its heading, schedule and list line up together.
      box.dir = /[\u0600-\u06FF]/.test([section.title, ...section.points, ...section.rows.map((row) => row.label)].join(" ")) ? "rtl" : "ltr";
      const heading = make("h4");
      const title = make("span", "", section.title);
      title.dir = "auto";
      heading.append(title);
      if (known.has(section.marker)) heading.append(" ", markerButton(section.marker));
      box.append(heading);
      if (section.source && section.source !== section.title) box.append(line("small", "oc-school-source", section.source));
      if (section.rows.length) {
        const table = make("table");
        const body = make("tbody");
        for (const row of section.rows) {
          const cells = make("tr");
          const label = make("th", "", row.label);
          label.scope = "row";
          cells.append(label, make("td", "", row.value));
          body.append(cells);
        }
        table.append(body);
        box.append(table);
      }
      if (section.points.length) {
        const points = make("ul");
        for (const point of section.points) points.append(line("li", "", point));
        box.append(points);
      }
      bubble.append(box);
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

  function linkBox(links, title) {
    const safe = (links ?? []).filter((link) => isSafePath(link.href));
    if (!safe.length) return null;
    const box = make("div", "oc-links");
    if (title) box.append(make("span", "oc-links-title", title));
    const row = make("div", "oc-linkrow");
    for (const link of safe) {
      const anchor = make("a", "oc-link", link.label);
      anchor.href = link.href;   // a same-site path from the server; the browser navigates normally
      row.append(anchor);
    }
    box.append(row);
    return box;
  }
  function renderLinks(message, links) {
    const box = linkBox(links, ui.Related);
    if (box) message.append(box);
  }

  /* ---------- actions ---------- */
  const jsonHeaders = { "Content-Type": "application/json", RequestVerificationToken: token, "X-Requested-With": "XMLHttpRequest" };
  /** One request of a card. 404 means that the card is over; the card then says so. */
  async function answerOf(response) {
    if (response.status === 404) return null;
    if (response.status === 401 || response.status === 403) throw new Error(ui.SignedOut);
    if (response.status === 429) throw new Error(ui.TooMany);
    if (response.status === 413) throw new Error(ui.FileTooLarge);
    if (!response.ok) throw new Error(ui.ServerError);
    return response.json();
  }
  /** Every request of a card or a file ends: by its answer, by the time limit, or by Stop (the signal in stop). */
  const reach = async (url, options, stop) => {
    const limit = AbortSignal.timeout(timeoutMs);
    try { return await fetch(url, { credentials: "same-origin", cache: "no-store", signal: stop ? AbortSignal.any([limit, stop]) : limit, ...options }); }
    catch { throw stop?.aborted ? new DOMException("Stopped", "AbortError") : new Error(limit.aborted ? ui.TimedOut ?? ui.NetworkError : ui.NetworkError); }
  };
  const cardRequest = async (path, body) => answerOf(await reach("/ai/chat/actions" + path, body ? { method: "POST", headers: jsonHeaders, body: JSON.stringify(body) } : { headers: { "X-Requested-With": "XMLHttpRequest" } }));

  async function upload(file, plan = null, stop = undefined) {
    if (!/\.xlsx$/i.test(file.name)) throw new Error(ui.FileType);
    if (file.size > config.maxFileBytes) throw new Error(ui.FileTooLarge);
    const data = new FormData();
    data.append("file", file);
    if (conversationId) data.append("conversationId", conversationId);
    if (plan) data.append("plan", plan);
    data.append("path", location.pathname);
    return answerOf(await reach("/ai/chat/files", { method: "POST", headers: { RequestVerificationToken: token, "X-Requested-With": "XMLHttpRequest" }, body: data }, stop));
  }

  function showCard(data) {
    if (!card || card.id !== data.action.id) {
      card?.close();
      card = window.OrbitActionCard({ ui, request: cardRequest, upload, links: (links) => linkBox(links), changed: (element) => { if (element.isConnected) element.scrollIntoView({ block: "nearest" }); } });
    }
    list.append(card.element);
    card.show(data);
    scrollToEnd();
  }

  /** Opens an action from a button: the same card as after a sentence. */
  function startAction(action) {
    closeMenu();
    lastQuestion = action.title;
    ask(action.title, () => fetch("/ai/chat/actions", { method: "POST", credentials: "same-origin", signal: pending.signal, headers: jsonHeaders, body: JSON.stringify({ conversationId, action: action.id, page: openPage() }) }));
  }

  async function attach(file) {
    if (!file || pending || loading) return;
    if (card?.open) { try { const data = await upload(file, card.id); if (data) { remember(data.conversationId); showCard(data); } } catch (error) { addAssistant({ text: error.message, kind: "error" }); } return; }
    startChat();
    addUser(ui.FileAttached);
    setPending(new AbortController());
    const typing = showTyping();
    try {
      const data = await upload(file, null, pending.signal);
      typing.remove();
      if (!data) return addAssistant({ text: ui.ServerError, kind: "error" });
      remember(data.conversationId);
      showCard(data);
    } catch (error) {
      typing.remove();
      if (error.name === "AbortError") addNote(ui.Cancelled);
      else addAssistant({ text: error.message, kind: "error" });
    } finally { setPending(null); card?.focus(); }
  }

  function actionButton(action, className) {
    const item = make("button", className);
    item.type = "button";
    item.append(make("span", "", action.title));
    item.addEventListener("click", () => startAction(action));
    return item;
  }

  function closeMenu(focus = false) {
    if (!menu || menu.hidden) return;
    menu.hidden = true;
    menuButton.setAttribute("aria-expanded", "false");
    if (focus) menuButton.focus();
  }
  if (menu) {
    menu.append(...config.actions.map((action) => actionButton(action, "oc-menu-item")));
    menuButton.addEventListener("click", () => {
      if (!menu.hidden) return closeMenu();
      menu.hidden = false;
      menuButton.setAttribute("aria-expanded", "true");
      menu.querySelector("button").focus();
    });
    menu.addEventListener("keydown", (event) => {
      const items = [...menu.querySelectorAll("button")], at = items.indexOf(document.activeElement);
      const next = { ArrowDown: items[(at + 1) % items.length], ArrowUp: items.at(at - 1), Home: items[0], End: items.at(-1) }[event.key];
      if (next) { event.preventDefault(); next.focus(); }
      if (event.key === "Escape") { event.stopPropagation(); closeMenu(true); }
    });
    document.addEventListener("pointerdown", (event) => { if (!menu.contains(event.target) && !menuButton.contains(event.target)) closeMenu(); });
  }
  if (attachButton) {
    attachButton.addEventListener("click", () => fileInput.click());
    fileInput.addEventListener("change", () => { const file = fileInput.files[0]; fileInput.value = ""; attach(file); });
    const carriesFile = (event) => event.dataTransfer?.types.includes("Files");
    panel.addEventListener("dragover", (event) => { if (carriesFile(event)) { event.preventDefault(); panel.classList.add("oc-drop"); } });
    panel.addEventListener("dragleave", (event) => { if (!panel.contains(event.relatedTarget)) panel.classList.remove("oc-drop"); });
    panel.addEventListener("drop", (event) => { if (!carriesFile(event)) return; event.preventDefault(); panel.classList.remove("oc-drop"); attach(event.dataTransfer.files[0]); });
  }

  /** The panel is wide enough for a table when the person asks for it, on screens that have the room. */
  const widen = () => { root.toggleAttribute("data-wide"); };

  function renderRecords(message, records, fresh) {
    // Only the last answer can continue: the server remembers one list.
    for (const old of list.querySelectorAll(".oc-next")) old.remove();
    const box = window.OrbitChatRecords.render(records, ui, { choose: (option) => send(option), widen, more: fresh ? nextPage : null });
    if (box) message.append(box);
  }
  function nextPage() {
    lastQuestion = ui.ShowMore;
    ask(ui.ShowMore, () => fetch("/ai/chat/conversations/" + encodeURIComponent(conversationId) + "/more", { method: "POST", credentials: "same-origin", signal: pending.signal, headers: jsonHeaders }));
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
  function addAssistant({ text, citations, links, kind = "ok", retry = false, answerKind = null, records = null, school = null, fresh = false, status = null }) {
    const message = make("div", `oc-msg ai${kind === "error" ? " error" : ""}`);
    // Only an answer that has just arrived moves; a saved conversation is simply there.
    if (fresh) message.classList.add("oc-new");
    // The robot's face says how it went: unsure when there is no answer, speaking for a moment when one arrives.
    if (kind === "error" || status === "NoSources") message.dataset.mood = "unsure";
    else if (fresh) {
      message.dataset.mood = "speaking";
      setTimeout(() => { if (message.dataset.mood === "speaking") delete message.dataset.mood; }, 1800);
    }
    // Where the answer comes from: the person's own ORBIT records, a report, a model that wrote about report figures, or the approved learning sources.
    const origin = { records: ui.FromRecords, report: ui.FromReports, "report-ai": ui.WrittenByAi }[answerKind];
    if (kind !== "error" && origin) message.append(make("span", "oc-origin records", origin));
    else if (kind !== "error" && citations?.length) message.append(make("span", "oc-origin", ui.FromSources));
    const bubble = make("div", "oc-bubble");
    if (school) fillSchool(bubble, school, citations);
    else fillBubble(bubble, window.OrbitChatRecords.textWithout(text, records), citations);
    message.append(bubble);
    renderRecords(message, records, fresh);
    renderCitations(message, citations);
    renderLinks(message, links);
    if (retry) {
      const button = make("button", "oc-retry", ui.Retry);
      window.OrbitPersonality?.show?.(message, "retry");
      button.type = "button";
      button.addEventListener("click", () => { message.remove(); send(lastQuestion, { repeat: true }); });
      message.append(button);
    }
    list.append(message);
    // A long answer (a table, or the school's documents) is read from its first line, where the direct answer is, not from its end.
    if (fresh && (school || records?.rows?.length)) list.scrollTop += message.getBoundingClientRect().top - list.getBoundingClientRect().top - 48;
    else scrollToEnd();
    return message;
  }

  function addNote(text) {
    list.append(make("div", "oc-note", text));
    scrollToEnd();
  }

  function showGreeting() {
    list.replaceChildren();
    card?.close();
    card = null;
    addAssistant({ text: config.greeting });
    suggestions.replaceChildren();
    if (config.actions.length) {
      const tiles = make("div", "oc-tiles");
      tiles.append(...config.actions.slice(0, 4).map((action) => actionButton(action, "oc-tile")));
      suggestions.append(make("h3", "oc-suggest-title", ui.Actions), tiles);
    }
    suggestions.append(make("h3", "oc-suggest-title", ui.Suggested));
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
    // A longer wait shows where the answer will stand. It appears late (see the style), so a quick answer never flashes it.
    const lines = make("div", "oc-skeleton");
    lines.setAttribute("aria-hidden", "true");
    lines.append(make("i"), make("i"), make("i"));
    message.append(lines);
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
    if (menuButton) menuButton.disabled = newButton.disabled;
    if (attachButton) attachButton.disabled = newButton.disabled;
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
    input.value = "";
    autosize();
    await ask(text, () => fetch("/ai/chat/messages", { method: "POST", credentials: "same-origin", signal: pending.signal, headers: jsonHeaders, body: JSON.stringify({ conversationId, message: text, page: openPage() }) }), repeat);
  }

  function startChat() {
    userMessages += 1;
    suggestions.hidden = true;
  }

  /** Shows what was asked, waits for the one answer and shows it. */
  async function ask(text, request, repeat = false) {
    if (pending || loading) return;
    if (!repeat) { addUser(text); startChat(); }
    const typing = showTyping();
    setPending(new AbortController());
    let answered = false;
    // The typing dots never run forever: after the limit the request is dropped and the person can try again.
    let late = false;
    const current = pending;
    const timer = setTimeout(() => { late = true; current.abort(); }, timeoutMs);
    try {
      const response = await request();
      typing.remove();
      await handleResponse(response);
      answered = card?.open === true && list.lastElementChild === card.element;
    } catch (error) {
      typing.remove();
      if (late) addAssistant({ text: ui.TimedOut ?? ui.NetworkError, kind: "error", retry: true });
      else if (error?.name === "AbortError") addNote(ui.Cancelled);
      else addAssistant({ text: ui.NetworkError, kind: "error", retry: true });
    } finally {
      clearTimeout(timer);
      setPending(null);
      if (root.dataset.state === "open") answered && !matchMedia("(pointer: coarse)").matches ? card.focus() : input.focus({ preventScroll: true });
    }
  }

  function remember(id) {
    if (conversationId && id !== conversationId && userMessages > 1) addNote(ui.Expired);
    conversationId = id;
    store.set(KEY_CONVERSATION, id);
  }

  async function handleResponse(response) {
    if (response.status === 401 || response.status === 403) return addAssistant({ text: ui.SignedOut, kind: "error" });
    if (response.status === 429) return addAssistant({ text: ui.TooMany, kind: "error", retry: true });
    let data = null;
    try { data = await response.json(); } catch { /* not JSON */ }
    if (!data || (!response.ok && response.status !== 409)) return addAssistant({ text: ui.ServerError, kind: "error", retry: response.status >= 500 });

    remember(data.conversationId);
    if (data.action) return showCard(data);

    const failed = ["Unavailable", "Timeout", "Error", "Busy", "QuotaClosed", "Rejected"].includes(data.status);
    const canRetry = ["Unavailable", "Timeout", "Error", "Busy"].includes(data.status);
    if (data.status === "Cancelled") return addNote(ui.Cancelled);
    addAssistant({ text: data.text, citations: data.citations, links: data.links, kind: failed ? "error" : "ok", retry: canRetry, answerKind: data.kind, records: data.records, school: data.school, fresh: true, status: data.status });
    // Only the live message response carries this signal. History and action cards cannot replay a move.
    if (response.ok && data.openPage === true && data.kind === "navigation" && data.status === "Answered" && data.links?.length === 1) {
      window.orbitAssistantNavigation.go(data.links[0].href);
    }
    if (data.choices?.length) {
      const tiles = make("div", "oc-tiles");
      tiles.append(...data.choices.map((action) => actionButton(action, "oc-tile")));
      list.append(tiles);
      scrollToEnd();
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
    // The card of an action that is still open says its last sentence itself.
    const open = data.action && ["asking", "ready", "running", "failed"].includes(data.action.state);
    const last = open && data.turns.at(-1)?.kind === "action" ? data.turns.pop() : null;
    for (const turn of data.turns) {
      if (turn.fromUser) { addUser(turn.text); userMessages += 1; }
      else addAssistant({ status: turn.status, text: turn.text, citations: turn.citations, links: turn.links, kind: ["Answered", "NoSources"].includes(turn.status) ? "ok" : "error",
        answerKind: turn.kind, records: turn.records, school: turn.school });
    }
    if (open) showCard({ text: last?.text ?? "", action: data.action });
    // On a new page the questions of that page stay visible under an earlier conversation.
    suggestions.hidden = userMessages > 0 && !initial;
    if (!initial) showChat();
    else scrollToEnd();
  }

  async function listHistory() {
    const { conversations } = await historyRequest();
    historyRows.replaceChildren();
    historyStatus.textContent = conversations.length ? "" : (window.OrbitPersonality?.phrase("empty") || ui.HistoryEmpty);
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
  setState(config.page?.open ? "open" : saved === "open" || saved === "minimized" ? saved : "closed", { focus: false });
  refreshSendButton();
})();
