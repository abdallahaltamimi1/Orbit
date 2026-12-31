/* Audit log page: opens the details of a record and keeps the "read" markers.
   The markers are cosmetic and live in this browser only (same storage key as before, so older markers still count).
   Markup: [data-audit-log][data-audit-reader] > tr[data-audit-row] with [data-audit-toggle] and [data-audit-read]. */
(() => {
  "use strict";
  const log = document.querySelector("[data-audit-log]");
  if (!log) return;

  const storageKey = `orbit.admin.read-events.${log.dataset.auditReader}`;
  let read = new Set();
  try { read = new Set(JSON.parse(localStorage.getItem(storageKey) || "[]")); } catch { /* cosmetic state only */ }

  const rows = [...log.querySelectorAll("[data-audit-row]")];
  const unreadCount = log.querySelector("[data-audit-unread]");
  const markPage = log.querySelector("[data-audit-read-page]");

  /** Shows the stored markers on every row and in the bar above the table. */
  function showMarkers() {
    let unread = 0;
    for (const row of rows) {
      const isRead = read.has(row.dataset.auditRow);
      if (!isRead) unread++;
      row.classList.toggle("is-unread", !isRead);
      const button = row.querySelector("[data-audit-read]");
      const label = isRead ? button.dataset.labelUnread : button.dataset.labelRead;
      button.setAttribute("aria-label", label);
      button.title = label;
    }
    unreadCount.textContent = unread;
    markPage.disabled = unread === 0;
  }

  function mark(ids, isRead) {
    for (const id of ids) isRead ? read.add(id) : read.delete(id);
    // Only the newest 1000 markers are kept, so the storage never grows without limit.
    try { localStorage.setItem(storageKey, JSON.stringify([...read].slice(-1000))); } catch { /* the audit remains readable */ }
    showMarkers();
  }

  /** Opens or closes one record. Opening it also marks it as read. */
  function toggle(row) {
    const open = row.classList.toggle("is-open");
    row.nextElementSibling.classList.toggle("is-open", open);
    row.querySelector("[data-audit-toggle]").setAttribute("aria-expanded", String(open));
    if (open && !read.has(row.dataset.auditRow)) mark([row.dataset.auditRow], true);
  }

  log.addEventListener("click", (event) => {
    if (event.target.closest("[data-audit-read-page]")) return mark(rows.map((row) => row.dataset.auditRow), true);
    const row = event.target.closest("[data-audit-row]");
    if (!row) return;
    const id = row.dataset.auditRow;
    if (event.target.closest("[data-audit-read]")) return mark([id], !read.has(id));
    // A link keeps its own job, and selecting text to copy it must not open the row.
    if (event.target.closest("a") || (!event.target.closest("[data-audit-toggle]") && String(getSelection()))) return;
    toggle(row);
  });

  log.querySelector("[data-audit-readbar]").hidden = false;
  showMarkers();
})();
