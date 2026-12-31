/* The notification bell: All / Unread tabs, arrow keys, closing, and "mark all as read" without leaving the page.
   The server renders every row and the count. Without this script the bell still opens and every form still works. */
(() => {
  "use strict";

  function start(menu) {
    const bell = menu.querySelector("summary");
    const tabs = [...menu.querySelectorAll('[role="tab"]')];
    const panels = tabs.map((tab) => document.getElementById(tab.getAttribute("aria-controls")));
    const form = menu.querySelector("[data-ntf-all]");
    const error = menu.querySelector(".ntf-error");

    const choose = (index, focus) => {
      tabs.forEach((tab, i) => {
        tab.setAttribute("aria-selected", String(i === index));
        tab.tabIndex = i === index ? 0 : -1;
        panels[i].hidden = i !== index;
      });
      if (focus) tabs[index].focus();
    };
    tabs.forEach((tab, i) => tab.addEventListener("click", () => choose(i)));

    const close = (focus) => { menu.open = false; if (focus) bell.focus(); };
    const rows = () => [...menu.querySelectorAll(".ntf-scroll:not([hidden]) .ntf-open")];

    menu.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && menu.open) { event.stopPropagation(); close(true); return; }
      const tab = tabs.indexOf(event.target);
      if (tab >= 0 && (event.key === "ArrowLeft" || event.key === "ArrowRight")) { event.preventDefault(); choose(1 - tab, true); return; }
      if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
      event.preventDefault();
      menu.open = true;
      const list = rows();
      const at = list.indexOf(event.target);
      const next = event.key === "ArrowDown" ? at + 1 : at - 1;
      if (next < 0) tabs.find((t) => t.tabIndex === 0).focus();
      else (list[next] || list[list.length - 1])?.focus();
    });
    document.addEventListener("click", (event) => { if (menu.open && !menu.contains(event.target)) close(); });
    menu.addEventListener("focusout", (event) => { if (event.relatedTarget && !menu.contains(event.relatedTarget)) close(); });

    form?.addEventListener("submit", async (event) => {
      event.preventDefault();
      const button = form.querySelector("button");
      button.disabled = true;
      error.hidden = true;
      try {
        const response = await fetch(form.action, { method: "POST", body: new FormData(form), credentials: "same-origin", redirect: "error", headers: { "X-Requested-With": "XMLHttpRequest" } });
        if (!response.ok) throw new Error("read-all " + response.status);
        const { unread } = await response.json();
        // The notifications page shows the same rows, so it is loaded again instead of being changed in two places.
        if (document.querySelector(".ntf-page")) { location.reload(); return; }
        done(unread);
      } catch {
        error.hidden = false;
        button.disabled = false;
      }
    });

    function done(unread) {
      menu.querySelectorAll(".ntf-row.unread").forEach((row) => { row.classList.remove("unread"); row.querySelector(".ntf-dot")?.remove(); });
      panels[1].replaceChildren(menu.querySelector("[data-ntf-done]").content.cloneNode(true));
      menu.querySelector(".ntf-count")?.remove();
      menu.querySelector("[data-ntf-number]")?.remove();
      bell.setAttribute("aria-label", menu.dataset.label);
      form.remove();
      tabs.find((tab) => tab.tabIndex === 0).focus();
      // Something new arrived in the meantime: show it with the next page instead of a wrong count.
      if (unread > 0) location.reload();
    }
  }

  document.addEventListener("DOMContentLoaded", () => document.querySelectorAll("[data-ntf]").forEach(start));
})();
