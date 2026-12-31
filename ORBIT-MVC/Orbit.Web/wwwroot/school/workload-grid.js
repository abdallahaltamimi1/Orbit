/* Editable ranges shared by the grade matrix and the weekly-limit column. No cell is saved on its own. */
(() => {
  "use strict";
  const app = window.OrbitPlanning;
  if (!app) return;
  const { h, button, t } = app;
  const label = (key, ...args) => t("Bulk." + key, ...args);
  const digits = value => String(value ?? "").trim()
    .replace(/[٠-٩]/g, c => String(c.charCodeAt(0) - 1632))
    .replace(/[۰-۹]/g, c => String(c.charCodeAt(0) - 1776));
  const valid = (value, min) => value === "" || (/^\d{1,2}$/.test(value) && Number(value) >= min && Number(value) <= 35);
  app.workloadValue = { digits, valid };

  app.workloadGrid = (name, min, change) => {
    const cells = [];
    const rtl = document.documentElement.dir === "rtl";
    let anchor, end, selected = [], dragging = false;
    const note = h("span", { class: "wl-count", role: "status" });
    const error = h("span", { class: "wl-error", role: "alert" });
    const value = h("input", { class: "o-input wl-fill", type: "text", inputmode: "numeric", "aria-label": label("Value"), placeholder: label("Value") });
    const tools = h("div", { class: "ss-row wl-range", hidden: true }, note, value,
      button(label("Fill"), fill, "soft sm"), button(label("Clear"), () => setSelected(""), "secondary sm"), error);
    value.addEventListener("keydown", e => { if (e.key === "Enter") fill(); });
    function fill() {
      const number = digits(value.value);
      if (!number || !valid(number, min)) { error.textContent = label("Range", min); return; }
      setSelected(number);
    }
    function setSelected(text) {
      error.textContent = "";
      change(selected.map(cell => [cell.key, text]));
    }
    function choose(cell, extend) {
      if (!anchor || !extend) anchor = cell;
      end = cell;
      for (const old of selected) old.input.classList.remove("selected");
      selected = [];
      for (let r = Math.min(anchor.r, end.r); r <= Math.max(anchor.r, end.r); r++) {
        for (let c = Math.min(anchor.c, end.c); c <= Math.max(anchor.c, end.c); c++) {
          const here = cells[r][c];
          here.input.classList.add("selected");
          selected.push(here);
        }
      }
      error.textContent = "";
      tools.hidden = selected.length < 2;
      note.textContent = label("Selected", selected.length);
    }
    function focus(cell, extend) {
      if (!cell) return;
      if (extend && anchor) {
        const start = anchor;
        cell.input.focus();
        anchor = start;
      } else cell.input.focus();
      cell.input.select();
      choose(cell, extend);
    }
    function keydown(e, cell) {
      const cmd = e.ctrlKey || e.metaKey;
      const { r, c } = cell;
      const row = cells[r];
      const right = rtl ? -1 : 1;
      if (cmd && e.key.toLowerCase() === "a") {
        e.preventDefault();
        choose(cells[0][0], false);
        choose(cells.at(-1).at(-1), true);
        return;
      }
      if (e.key === "Escape") { choose(cell, false); cell.input.select(); return; }
      if ((e.key === "Delete" || e.key === "Backspace") && selected.length > 1) {
        e.preventDefault(); setSelected(""); return;
      }
      if (cmd && e.key === "Enter") { e.preventDefault(); value.value = cell.input.value; fill(); return; }
      const moves = {
        ArrowRight: row[c + right], ArrowLeft: row[c - right],
        ArrowDown: cells[r + 1]?.[c], ArrowUp: cells[r - 1]?.[c],
        Enter: cells[r + (e.shiftKey ? -1 : 1)]?.[c],
        Home: (cmd ? cells[0] : row)[0], End: (cmd ? cells.at(-1) : row).at(-1)
      };
      if (Object.hasOwn(moves, e.key)) { e.preventDefault(); focus(moves[e.key], e.shiftKey && e.key !== "Enter"); }
    }
    function paste(e, cell) {
      e.preventDefault();
      const raw = e.clipboardData?.getData("text/plain") ?? "";
      if (!raw || raw.length > 200000) return app.toast(label("NoFit"), "warning");
      const rows = raw.replace(/\r\n?/g, "\n").replace(/\n$/, "").split("\n").map(line => line.split("\t").map(digits));
      const first = selected.length > 1 ? selected[0] : cell;
      const width = rows[0].length;
      if (first.r + rows.length > cells.length || first.c + width > cells[0].length || rows.some(line => line.length !== width))
        return app.toast(label("NoFit"), "warning");
      if (rows.length === 1 && width === 1 && selected.length > 1) { setSelected(rows[0][0]); return; }
      const edits = [];
      rows.forEach((line, r) => line.forEach((v, c) => edits.push([cells[first.r + r][first.c + c].key, v])));
      choose(first, false);
      choose(cells[first.r + rows.length - 1][first.c + width - 1], true);
      change(edits);
    }
    function input(r, c, key, text, accessibleName) {
      const box = h("input", { class: "wl-cell", inputmode: "numeric", type: "text", autocomplete: "off",
        value: text, "aria-label": accessibleName, "data-keep": name + "-" + r + "-" + c, disabled: !app.canEdit() });
      const cell = { r, c, input: box, key };
      (cells[r] ??= [])[c] = cell;
      box.addEventListener("focus", () => { choose(cell, false); box.select(); });
      box.addEventListener("pointerdown", e => {
        if (!app.canEdit() || e.button !== 0 || e.pointerType === "touch") return;
        e.preventDefault();
        focus(cell, e.shiftKey);
        dragging = true;
      });
      box.addEventListener("pointerenter", e => {
        if (e.buttons !== 1) dragging = false;
        if (dragging && e.pointerType !== "touch") choose(cell, true);
      });
      box.addEventListener("keydown", e => keydown(e, cell));
      box.addEventListener("input", () => change([[key, digits(box.value)]]));
      box.addEventListener("paste", e => paste(e, cell));
      box.addEventListener("copy", e => {
        if (selected.length < 2) return;
        e.preventDefault();
        const lines = new Map();
        for (const item of selected) {
          if (!lines.has(item.r)) lines.set(item.r, []);
          lines.get(item.r).push(item.input.value);
        }
        e.clipboardData.setData("text/plain", [...lines.values()].map(line => line.join("\t")).join("\n"));
      });
      return box;
    }
    const all = button(label("Select"), () => {
      focus(cells[0][0], false);
      choose(cells.at(-1).at(-1), true);
    }, "ghost sm");
    return { input, tools, all };
  };
})();

