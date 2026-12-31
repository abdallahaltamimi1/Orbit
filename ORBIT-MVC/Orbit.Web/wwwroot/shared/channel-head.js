/* The settings dialog of a channel. The dialog itself, its focus and its saving come from shared/orbit-ui.js.
   1. Before saving, the form takes the address of the page as it is now, so the reader comes back to the same tab and the same type of posts.
   2. An address with ?settings=1 (old links to the settings page) opens the dialog directly. */
(function () {
  "use strict";
  const dialog = document.getElementById("ch-settings");
  const address = new URL(location.href);
  const asked = address.searchParams.has("settings");
  if (asked) {
    address.searchParams.delete("settings");
    history.replaceState(history.state, "", address.pathname + address.search + address.hash);
  }
  if (!dialog) return;
  const form = dialog.querySelector("form");
  form.addEventListener("submit", () => { form.action = form.getAttribute("action").split("?")[0] + location.search; }, true);
  if (asked) window.OrbitUI?.open(dialog);
})();

/* The search of a channel: asks the server while the reader types, and shows only the answer to the last question. */
(function () {
  "use strict";
  const form = document.querySelector("[data-ch-search]");
  if (!form) return;
  const field = form.querySelector("input"), results = document.querySelector("[data-ch-results]"), start = results.innerHTML;
  let timer = 0, last = 0;
  async function ask() {
    const turn = ++last, text = field.value.trim();
    if (text.length < 2) { results.innerHTML = start; return; }
    results.setAttribute("aria-busy", "true");
    try {
      const response = await fetch(form.dataset.chSearch + "?q=" + encodeURIComponent(text), { credentials: "same-origin" });
      if (!response.ok) throw new Error(String(response.status));
      const html = await response.text();
      if (turn === last) results.innerHTML = html;
    } catch {
      if (turn === last) { results.textContent = ""; const line = document.createElement("p"); line.className = "o-error"; line.textContent = form.dataset.failed; results.append(line); }
    } finally { if (turn === last) results.removeAttribute("aria-busy"); }
  }
  field.addEventListener("input", () => { clearTimeout(timer); timer = setTimeout(ask, 250); });
  form.addEventListener("submit", (event) => { event.preventDefault(); clearTimeout(timer); ask(); });
  // A result on this same page only moves to the post, so the dialog must close by itself.
  results.addEventListener("click", (event) => { if (event.target.closest("a")) document.getElementById("ch-search").close(); });
})();

/* Units and topics: the chosen one leaves only its own items. An item names its topic and its unit in data-topics. */
(function () {
  "use strict";
  const tree = document.querySelector("[data-cr-tree]");
  const nodes = tree ? [...tree.querySelectorAll("[data-cr-topic]")] : [];
  function choose(id) {
    nodes.forEach((node) => node.setAttribute("aria-pressed", String(node.dataset.crTopic === id)));
    document.querySelectorAll("[data-topics]").forEach((item) => item.classList.toggle("is-off-topic", id !== "" && !item.dataset.topics.split(" ").includes(id)));
    document.querySelectorAll("[data-topic-list]").forEach((list) => {
      const empty = list.parentElement.querySelector("[data-topic-empty]");
      if (empty) empty.hidden = [...list.querySelectorAll("[data-topics]")].some((item) => !item.classList.contains("is-off-topic"));
    });
    const address = new URL(location.href);
    if (id) address.searchParams.set("unit", id); else address.searchParams.delete("unit");
    if (address.href !== location.href) history.replaceState(history.state, "", address);
    document.dispatchEvent(new CustomEvent("orbit:topic"));
  }
  nodes.forEach((node) => node.addEventListener("click", () => choose(node.dataset.crTopic)));
  document.addEventListener("orbit:topic-clear", () => choose(""));
  const asked = new URLSearchParams(location.search).get("unit");
  if (asked && nodes.some((node) => node.dataset.crTopic === asked)) choose(asked);
  // A card that was replaced after a like or a comment gets the choice again.
  new MutationObserver((changes) => {
    if (changes.some((change) => [...change.addedNodes].some((node) => node.dataset?.topics !== undefined))) {
      const current = nodes.find((node) => node.getAttribute("aria-pressed") === "true");
      if (current?.dataset.crTopic) choose(current.dataset.crTopic);
    }
  }).observe(document.querySelector("[data-cf-posts]") || document.createElement("div"), { childList: true });
})();

/* Small parts of the classroom forms. */
(function () {
  "use strict";
  // Publish now or later: the time field is empty and hidden for "now".
  function when(box, later) {
    const field = box.querySelector("input");
    field.hidden = !later;
    if (later && !field.value) field.value = field.dataset.suggest; else if (!later) field.value = "";
    box.querySelector("[data-cr-now]").setAttribute("aria-pressed", String(!later));
    box.querySelector("[data-cr-later]").setAttribute("aria-pressed", String(later));
  }
  document.addEventListener("click", (event) => {
    const button = event.target.closest("[data-cr-now], [data-cr-later]");
    if (button) when(button.closest("[data-cr-when]"), button.matches("[data-cr-later]"));
  });
  // A form that is opened again was reset, so the two buttons follow the field.
  document.addEventListener("orbit:open", (event) => event.target.querySelectorAll?.("[data-cr-when]").forEach((box) => when(box, box.querySelector("input").value !== "")));

  // The dialog of the units comes back after each change, so several units can be written one after the other.
  const key = "orbit.cr.units", dialog = document.querySelector("[data-cr-stay]");
  try {
    if (dialog && sessionStorage.getItem(key) === location.pathname) { sessionStorage.removeItem(key); window.OrbitUI?.open(dialog); }
    dialog?.addEventListener("orbit:done", () => sessionStorage.setItem(key, location.pathname));
  } catch { /* remembering is optional */ }

  // Members: find a student by name.
  document.querySelector("[data-cr-find]")?.addEventListener("input", (event) => {
    const text = event.target.value.trim().toLocaleLowerCase();
    document.querySelectorAll("[data-cr-group]").forEach((group) => {
      let any = false;
      group.querySelectorAll("[data-cr-person]").forEach((person) => { person.hidden = !person.textContent.toLocaleLowerCase().includes(text); any ||= !person.hidden; });
      group.hidden = !any;
    });
  });
})();
