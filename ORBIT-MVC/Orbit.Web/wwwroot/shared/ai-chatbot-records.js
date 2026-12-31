/* The figures and tables of an answer in the ORBIT assistant.
   - Everything the server found is here: every column with its heading, every figure, and what the figures cover. Nothing is cut without saying so.
   - A long table shows its first rows and opens in place; the next page comes from the server, which checks the person again.
   - Only textContent is used, so a name or a title can never become markup. */
(() => {
  "use strict";
  const FIRST_ROWS = 6, WIDE_FROM = 4, SHORT_VALUE = 16, MOST_TILES = 6;
  const PERCENT = /^(\d{1,3}(?:\.\d+)?)\s*%$/;

  const make = (tag, className, text) => {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined && text !== null) element.textContent = text;
    return element;
  };
  const button = (className, text, action) => {
    const element = make("button", className, text);
    element.type = "button";
    element.addEventListener("click", action);
    return element;
  };

  function facts(list) {
    // Short figures are read at a glance; a longer value needs its own line.
    const tiles = list.length <= MOST_TILES && list.every((fact) => fact.value.length <= SHORT_VALUE);
    const box = make("dl", tiles ? "oc-facts oc-tiled" : "oc-facts");
    for (const fact of list) {
      const pair = make("div");
      const value = make("dd");
      value.append(make("bdi", "", fact.value));   // the figure keeps its own direction and stands under its label
      pair.append(make("dt", "", fact.label), value);
      box.append(pair);
    }
    return box;
  }

  /** A share gets a small bar behind the number, so that rows can be compared without reading each one. */
  function cell(text, kind) {
    const value = make("td", kind === "Number" ? "oc-num" : "");
    const content = make("bdi", "", text || "–");
    const share = PERCENT.exec(text ?? "");
    if (share) {
      value.classList.add("oc-share");
      value.style.setProperty("--oc-share", Math.min(100, Number(share[1])) + "%");
    }
    value.append(content);
    return value;
  }

  function table(view, ui, widen) {
    const box = make("div", "oc-table");
    const scroller = make("div", "oc-scroll");
    scroller.tabIndex = 0;
    scroller.setAttribute("role", "region");
    scroller.setAttribute("aria-label", view.title || ui.Messages);
    const grid = make("table");
    const head = make("tr");
    view.columns.forEach((name, at) => {
      const heading = make("th", view.kinds?.[at] === "Number" ? "oc-num" : "", name);
      heading.scope = "col";
      head.append(heading);
    });
    const top = make("thead");
    top.append(head);
    const body = make("tbody");
    view.rows.forEach((values, at) => {
      const row = make("tr");
      row.style.setProperty("--oc-row", Math.min(at, FIRST_ROWS));
      row.append(...values.map((value, column) => cell(value, view.kinds?.[column])));
      row.hidden = at >= FIRST_ROWS;
      body.append(row);
    });
    grid.append(top, body);
    scroller.append(grid);
    box.append(scroller);

    const tools = make("div", "oc-table-tools");
    if (view.rows.length > FIRST_ROWS) {
      const all = button("oc-quiet", `${ui.AllRows} (${view.rows.length})`, () => {
        const open = all.getAttribute("aria-expanded") !== "true";
        all.setAttribute("aria-expanded", String(open));
        all.textContent = open ? ui.FewerRows : `${ui.AllRows} (${view.rows.length})`;
        [...body.rows].forEach((row, at) => { row.hidden = !open && at >= FIRST_ROWS; });
      });
      all.setAttribute("aria-expanded", "false");
      tools.append(all);
    }
    if (view.columns.length >= WIDE_FROM && widen) {
      const wide = button("oc-quiet oc-widen", "", () => { widen(); });
      wide.append(make("span", "oc-when-narrow", ui.Widen), make("span", "oc-when-wide", ui.Narrow));
      tools.append(wide);
    }
    if (tools.childElementCount) box.append(tools);
    return box;
  }

  function part(view, ui, options, level) {
    const box = make("div", level ? "oc-part" : "oc-records");
    if (view.facts?.length) box.append(facts(view.facts));
    if (view.rows?.length && view.columns?.length) box.append(table(view, ui, options.widen));
    // What the figures cover stands under them, so that a filter is never silent.
    if (view.scope) box.append(make("p", "oc-records-note", view.scope));
    if (view.notice) box.append(make("p", "oc-records-note", view.notice));
    if (view.notes?.length) {
      const more = make("details", "oc-evidence");
      const list = make("ul");
      list.append(...view.notes.map((note) => make("li", "", note)));
      more.append(make("summary", "", `${ui.Evidence} (${view.notes.length})`), list);
      box.append(more);
    }
    return box;
  }

  /** The text of the server repeats the figures for places without this view. Here they stand in it once. */
  function textWithout(text, view) {
    return (view?.facts ?? []).reduce((left, fact) => left.replace(` ${fact.label}: ${fact.value}.`, ""), text ?? "").trim();
  }

  /**
   * @param options.choose  sends one of the offered choices as the next message
   * @param options.more    asks the server for the next page; only for the answer that has just arrived
   * @param options.widen   makes the panel wider or narrower
   */
  function render(view, ui, options) {
    if (!view) return null;
    const box = part(view, ui, options, 0);
    for (const next of view.parts ?? []) {
      const more = make("details", "oc-evidence oc-more-part");
      more.open = view.parts.length <= 2;
      more.append(make("summary", "", next.title), part(next, ui, options, 1));
      box.append(more);
    }
    if (view.hasMore && options.more) box.append(button("oc-link oc-next", ui.ShowMore, options.more));
    if (view.options?.length) {
      const row = make("div", "oc-linkrow");
      row.setAttribute("role", "group");
      row.setAttribute("aria-label", ui.Choose);
      row.append(...view.options.map((option) => button("oc-link oc-choice", option, () => options.choose(option))));
      box.append(row);
    }
    return box.childElementCount ? box : null;
  }

  window.OrbitChatRecords = { render, textWithout };
})();
