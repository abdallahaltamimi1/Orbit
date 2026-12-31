/* Admin workspace behaviour: (1) tables that scroll sideways on narrow screens become keyboard-focusable regions;
   (2) the read markers of the audit page as it was before 2026-12-28. The page now uses audit-log.js; remove part 2 once the server has been rebuilt. */
/* Audit history: per-browser "read" markers (cosmetic only; the audit records stay on the server).
   Markup contract (unchanged from the legacy console): [data-admin-event-list][data-admin-reader] > button[data-admin-event-id][data-read-label]. */
(() => {
  "use strict";
  document.querySelectorAll("[data-admin-event-list]").forEach((list) => {
    const reader = list.dataset.adminReader;
    if (!reader) return;
    const key = `orbit.admin.read-events.${reader}`;
    let read = new Set();
    try { read = new Set(JSON.parse(localStorage.getItem(key) || "[]")); } catch { /* cosmetic state only */ }
    list.querySelectorAll("[data-admin-event-id]").forEach((button) => {
      const id = button.dataset.adminEventId;
      const refresh = () => {
        if (!read.has(id)) return;
        button.textContent = button.dataset.readLabel;
        button.disabled = true;
        button.classList.add("a-read");
      };
      button.addEventListener("click", () => {
        read.add(id);
        try { localStorage.setItem(key, JSON.stringify([...read].slice(-1000))); } catch { /* the audit remains readable */ }
        refresh();
      });
      refresh();
    });
  });

  // A table wrapper that actually scrolls must be reachable and named for keyboard and screen-reader users.
  const syncScrollRegions = () => document.querySelectorAll(".o-tablewrap").forEach((wrap) => {
    if (wrap.scrollWidth > wrap.clientWidth + 1) {
      wrap.tabIndex = 0;
      wrap.setAttribute("role", "region");
      const caption = wrap.querySelector("caption")?.textContent.trim();
      if (caption) wrap.setAttribute("aria-label", caption);
    } else if (wrap.getAttribute("role") === "region") {
      wrap.removeAttribute("tabindex");
      wrap.removeAttribute("role");
      wrap.removeAttribute("aria-label");
    }
  });
  syncScrollRegions();
  window.addEventListener("resize", syncScrollRegions);
})();
