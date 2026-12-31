/* ORBIT searchable select ("combobox"). Progressive enhancement of <select class="o-select" data-o-combo>.
   The native <select> stays in the form (hidden) and is the source of truth: its options are listed, the chosen value is written back to it
   and a normal "change" event is fired, so pages and forms keep reading the select. To change its options from script, replace them and
   call OrbitCombo.refresh(select). Matching ignores case, Arabic diacritics and alef/yeh/teh-marbuta variants.
   Keyboard: Down/Up move, Enter chooses, Escape closes, Home/End jump. Markup and options: docs/ORBIT-UI.md ("Searchable select"). */
(function () {
  "use strict";
  var counter = 0;

  function normalize(text) {
    return String(text || "").toLowerCase()
      .replace(/[ً-ٰٟـ]/g, "")
      .replace(/[آأإ]/g, "ا").replace(/ى/g, "ي").replace(/ة/g, "ه").trim();
  }

  function enhance(select) {
    if (select.dataset.oComboReady) return;
    select.dataset.oComboReady = "1";
    var n = ++counter;
    var wrap = document.createElement("div");
    wrap.className = "o-combo";
    var input = document.createElement("input");
    var list = document.createElement("ul");
    var originalId = select.id;
    input.type = "text";
    input.className = "o-input o-combo-input";
    input.setAttribute("role", "combobox");
    input.setAttribute("aria-autocomplete", "list");
    input.setAttribute("aria-expanded", "false");
    input.setAttribute("aria-haspopup", "listbox");
    input.autocomplete = "off";
    input.spellcheck = false;
    list.className = "o-combo-list";
    list.id = "o-combo-list-" + n;
    list.setAttribute("role", "listbox");
    list.hidden = true;
    input.setAttribute("aria-controls", list.id);
    // The label points to the visible input, so move the select's id to it.
    if (originalId) { input.id = originalId; select.id = originalId + "-native"; }
    if (select.getAttribute("aria-describedby")) input.setAttribute("aria-describedby", select.getAttribute("aria-describedby"));
    select.hidden = true;
    select.setAttribute("aria-hidden", "true");
    select.tabIndex = -1;
    var chevron = document.createElement("span");
    chevron.className = "o-combo-chevron";
    chevron.setAttribute("aria-hidden", "true");
    chevron.innerHTML = '<svg class="o-i sm" viewBox="0 0 24 24"><path d="m6 9 6 6 6-6"/></svg>';
    select.parentNode.insertBefore(wrap, select);
    wrap.append(select, input, chevron, list);

    var items = [];      // { value, label, element }
    var active = -1;
    var isOpen = false;

    function selectedLabel() {
      var option = select.options[select.selectedIndex];
      return option && option.value ? option.textContent : "";
    }

    function build() {
      list.textContent = "";
      items = [];
      Array.prototype.forEach.call(select.options, function (option) {
        // A filter can explicitly offer "All" as a selectable option.
        if (!option.value && !select.hasAttribute("data-o-combo-all")) return;
        var li = document.createElement("li");
        li.className = "o-combo-option";
        li.setAttribute("role", "option");
        li.id = list.id + "-" + items.length;
        li.dataset.value = option.value;
        li.textContent = option.textContent;
        li.setAttribute("aria-selected", option.value === select.value ? "true" : "false");
        list.appendChild(li);
        items.push({ value: option.value, label: option.textContent, key: normalize(option.textContent), element: li });
      });
      var empty = document.createElement("li");
      empty.className = "o-combo-empty";
      empty.setAttribute("role", "option");
      empty.setAttribute("aria-disabled", "true");
      empty.textContent = select.dataset.oComboEmpty || "No results";
      empty.hidden = true;
      list.appendChild(empty);
      list._empty = empty;
    }

    function syncState() {
      var placeholder = select.options[0] && !select.options[0].value ? select.options[0].textContent : (select.dataset.oComboPlaceholder || "");
      input.placeholder = placeholder;
      input.disabled = select.disabled;
      wrap.classList.toggle("is-disabled", select.disabled);
      input.value = selectedLabel();
      input.classList.toggle("is-invalid", select.classList.contains("is-invalid"));
      input.setAttribute("aria-invalid", select.getAttribute("aria-invalid") || "false");
    }

    function filter(text) {
      var key = normalize(text);
      var shown = 0;
      items.forEach(function (item) {
        var match = !key || item.key.indexOf(key) !== -1;
        item.element.hidden = !match;
        if (match) shown++;
      });
      list._empty.hidden = shown !== 0;
      return shown;
    }

    function visible() { return items.filter(function (item) { return !item.element.hidden; }); }

    function setActive(index) {
      var shown = visible();
      shown.forEach(function (item) { item.element.classList.remove("is-active"); });
      active = shown.length ? Math.max(0, Math.min(index, shown.length - 1)) : -1;
      if (active < 0) { input.removeAttribute("aria-activedescendant"); return; }
      var current = shown[active].element;
      current.classList.add("is-active");
      input.setAttribute("aria-activedescendant", current.id);
      current.scrollIntoView({ block: "nearest" });
    }

    function open(showAll) {
      if (select.disabled || isOpen) return;
      isOpen = true;
      list.hidden = false;
      input.setAttribute("aria-expanded", "true");
      filter(showAll ? "" : input.value);
      var chosen = visible().findIndex(function (item) { return item.value === select.value; });
      setActive(chosen);
    }

    function close() {
      if (!isOpen) return;
      isOpen = false;
      list.hidden = true;
      input.setAttribute("aria-expanded", "false");
      input.removeAttribute("aria-activedescendant");
      input.value = selectedLabel();
    }

    function choose(value) {
      var changed = select.value !== value;
      select.value = value;
      items.forEach(function (item) { item.element.setAttribute("aria-selected", item.value === value ? "true" : "false"); });
      input.value = selectedLabel();
      close();
      if (changed) select.dispatchEvent(new Event("change", { bubbles: true }));
    }

    input.addEventListener("focus", function () { input.select(); });
    input.addEventListener("click", function () { if (isOpen) { close(); } else { open(true); } });
    input.addEventListener("input", function () {
      if (!isOpen) { open(false); }
      filter(input.value);
      setActive(0);
    });
    input.addEventListener("keydown", function (event) {
      var shown = visible();
      if (event.key === "ArrowDown") { event.preventDefault(); if (!isOpen) open(true); else setActive(active + 1); }
      else if (event.key === "ArrowUp") { event.preventDefault(); if (!isOpen) open(true); else setActive(active - 1); }
      else if (event.key === "Home" && isOpen) { event.preventDefault(); setActive(0); }
      else if (event.key === "End" && isOpen) { event.preventDefault(); setActive(shown.length - 1); }
      else if (event.key === "Enter" && isOpen) { event.preventDefault(); if (active >= 0) choose(shown[active].value); }
      else if (event.key === "Escape" && isOpen) { event.preventDefault(); event.stopPropagation(); close(); }
    });
    input.addEventListener("blur", function () { setTimeout(close, 0); });
    // mousedown (not click) so the input does not lose focus before the choice is made.
    list.addEventListener("mousedown", function (event) {
      var option = event.target.closest(".o-combo-option");
      event.preventDefault();
      if (option) choose(option.dataset.value);
    });
    chevron.addEventListener("mousedown", function (event) {
      event.preventDefault();
      if (select.disabled) return;
      input.focus();
      if (isOpen) { close(); } else { open(true); }
    });
    select.addEventListener("o-combo:refresh", function () { close(); build(); syncState(); });
    // A script (or a form reset) may change the value directly.
    select.addEventListener("change", function () { items.forEach(function (item) { item.element.setAttribute("aria-selected", item.value === select.value ? "true" : "false"); }); input.value = selectedLabel(); });

    build();
    syncState();
  }

  function refresh(select) { select.dispatchEvent(new Event("o-combo:refresh")); }

  function init(root) {
    (root || document).querySelectorAll("select[data-o-combo]").forEach(enhance);
  }

  window.OrbitCombo = { enhance: enhance, refresh: refresh, init: init };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", function () { init(); });
  else init();
})();
