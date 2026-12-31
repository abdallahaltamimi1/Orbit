// Enhances a year-only select while leaving its original value and form binding intact.
(() => {
  const labels = document.documentElement.lang.startsWith("ar")
    ? { choose: "اختر السنة", previous: "السنوات السابقة", next: "السنوات التالية", close: "إغلاق" }
    : { choose: "Choose year", previous: "Previous years", next: "Next years", close: "Close" };

  document.querySelectorAll("select[data-o-year-picker]").forEach(select => {
    const years = [...select.options].map(option => Number(option.value)).filter(Number.isInteger).filter(year => year > 0);
    if (!years.length) return;
    let lowest = Math.min(...years);
    let highest = Math.max(...years);
    const group = document.createElement("span");
    group.className = "o-year-control";
    const open = document.createElement("button");
    open.type = "button";
    open.className = "o-select o-year-trigger";
    open.setAttribute("aria-haspopup", "dialog");
    const label = document.querySelector('label[for="' + CSS.escape(select.id) + '"]')?.textContent?.trim() || labels.choose;
    open.setAttribute("aria-label", label);
    const popup = document.createElement("dialog");
    popup.className = "o-modal sm o-year-dialog";   // the shared ORBIT modal frame (orbit-ui.css)
    popup.setAttribute("aria-label", label);
    popup.innerHTML = "<div class=\"o-modal-h\"><h2></h2><button type=\"button\" class=\"o-iconbtn\" data-close>×</button></div>" +
      "<div class=\"o-modal-b\"><div class=\"o-year-head\"><button type=\"button\" data-previous>‹</button><strong></strong><button type=\"button\" data-next>›</button></div>" +
      "<div class=\"o-year-grid\"></div><div class=\"o-year-other\"></div></div>";
    popup.querySelector("h2").textContent = label;
    for (const [name, text] of [["close", labels.close], ["previous", labels.previous], ["next", labels.next]])
      popup.querySelector("[data-" + name + "]").setAttribute("aria-label", text);
    let first = highest - 11;
    const chosen = () => select.selectedOptions[0]?.textContent || labels.choose;
    const refresh = () => { open.textContent = chosen(); };
    const draw = () => {
      lowest = Math.min(...[...select.options].map(option => Number(option.value)).filter(year => Number.isInteger(year) && year > 0));
      highest = Math.max(...[...select.options].map(option => Number(option.value)).filter(year => Number.isInteger(year) && year > 0));
      popup.querySelector("strong").textContent = first + "–" + (first + 11);
      const grid = popup.querySelector(".o-year-grid");
      grid.replaceChildren();
      for (let year = first; year < first + 12; year++) {
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = year;
        button.disabled = year < lowest || year > highest;
        button.setAttribute("aria-pressed", String(select.value === String(year)));
        button.addEventListener("click", () => choose(String(year)));
        grid.append(button);
      }
      const other = popup.querySelector(".o-year-other");
      other.replaceChildren();
      for (const option of select.options) {
        if (option.value && !/^\d{4}$/.test(option.value)) {
          const button = document.createElement("button");
          button.type = "button";
          button.textContent = option.textContent;
          button.setAttribute("aria-pressed", String(select.value === option.value));
          button.addEventListener("click", () => choose(option.value));
          other.append(button);
        }
      }
      popup.querySelector("[data-previous]").disabled = first <= lowest;
      popup.querySelector("[data-next]").disabled = first + 11 >= highest;
    };
    const choose = value => {
      select.value = value;
      select.dispatchEvent(new Event("change", { bubbles: true }));
      refresh();
      popup.close();
      open.focus();
    };
    popup.querySelector("[data-previous]").addEventListener("click", () => { first = Math.max(lowest, first - 12); draw(); });
    popup.querySelector("[data-next]").addEventListener("click", () => { first = Math.min(highest - 11, first + 12); draw(); });
    popup.querySelector("[data-close]").addEventListener("click", () => popup.close());
    open.addEventListener("click", () => {
      const year = Number(select.value);
      lowest = Math.min(...[...select.options].map(option => Number(option.value)).filter(value => Number.isInteger(value) && value > 0));
      highest = Math.max(...[...select.options].map(option => Number(option.value)).filter(value => Number.isInteger(value) && value > 0));
      first = Number.isInteger(year) && year > 0 ? Math.max(lowest, Math.min(highest - 11, year - 5)) : highest - 11;
      draw();
      popup.showModal();
      popup.querySelector('[aria-pressed="true"]')?.focus();
    });
    select.addEventListener("change", refresh);
    select.classList.add("o-year-original");
    select.tabIndex = -1;
    popup.addEventListener("close", () => open.focus());
    select.after(group);
    group.append(open, popup);
    refresh();
  });
})();
