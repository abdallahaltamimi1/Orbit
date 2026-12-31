/* The dialog of a new educational meeting: the channel decides which students can be chosen. The server checks every choice again. */
(() => {
  "use strict";
  const form = document.querySelector("[data-meeting]");
  if (!form) return;
  const scope = form.querySelector("[data-meeting-scope]"), box = form.querySelector("[data-meeting-students]");
  const list = form.querySelector("[data-meeting-list]"), search = document.getElementById("mt-search"), count = form.querySelector("[data-meeting-count]");
  let shown = null, request = 0;
  const audience = () => form.querySelector('input[name="Audience"]:checked')?.value;

  function tally() {
    const boxes = [...list.querySelectorAll("input")], chosen = boxes.filter(x => x.checked).length;
    count.textContent = boxes.length ? form.dataset.count.replace("{0}", chosen).replace("{1}", boxes.length) : "";
    // The browser's own message stops an empty choice before it is sent.
    search.setCustomValidity(audience() === "students" && !chosen ? form.dataset.none : "");
  }
  function filter() {
    const key = search.value.trim().toLowerCase();
    list.querySelectorAll("label").forEach(label => { label.hidden = !!key && !label.textContent.toLowerCase().includes(key); });
  }
  async function students(channel) {
    const own = ++request;
    shown = channel;
    list.replaceChildren(form.dataset.loading);
    tally();
    try {
      const response = await fetch(`/meetings/learning/students?channelId=${encodeURIComponent(channel)}`, { credentials: "same-origin", cache: "no-store" });
      if (!response.ok) throw new Error();
      const people = await response.json();
      if (own !== request) return;   // another channel was chosen meanwhile
      list.replaceChildren(...people.map(person => {
        const label = document.createElement("label"), input = document.createElement("input"), name = document.createElement("bdi");
        input.type = "checkbox"; input.name = "PersonIds"; input.value = person.id; name.textContent = person.name;
        label.append(input, name);
        return label;
      }));
      if (!people.length) list.replaceChildren(form.dataset.none);
    } catch {
      if (own !== request) return;
      shown = null;   // the next change tries again
      list.replaceChildren(form.dataset.failed);
    }
    filter();
    tally();
  }
  function sync() {
    const [kind, school, channel] = scope.value.split("|");
    form.elements.Kind.value = kind || ""; form.elements.SchoolId.value = school || ""; form.elements.ChannelId.value = channel || "";
    if (!box) return;
    const choose = audience() === "students";
    box.hidden = !choose;
    if (channel !== shown) { shown = null; request++; list.replaceChildren(); }
    if (choose && channel && channel !== shown) students(channel);
    list.querySelectorAll("input").forEach(input => { input.disabled = !choose; });
    tally();
  }
  scope.addEventListener("change", sync);
  form.querySelectorAll('input[name="Audience"]').forEach(input => input.addEventListener("change", sync));
  search?.addEventListener("input", filter);
  list?.addEventListener("change", tally);
  sync();
})();
