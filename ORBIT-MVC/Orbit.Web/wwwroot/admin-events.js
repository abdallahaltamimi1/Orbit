document.querySelectorAll('[data-admin-event-list]').forEach(list => {
    const reader = list.dataset.adminReader;
    if (!reader) return;
    const key = `orbit.admin.read-events.${reader}`;
    let read = new Set();
    try { read = new Set(JSON.parse(localStorage.getItem(key) || '[]')); } catch { /* Cosmetic state only. */ }
    list.querySelectorAll('[data-admin-event-id]').forEach(button => {
        const id = button.dataset.adminEventId;
        const refresh = () => {
            if (read.has(id)) { button.textContent = button.dataset.readLabel; button.disabled = true; }
        };
        button.addEventListener('click', () => {
            read.add(id);
            try { localStorage.setItem(key, JSON.stringify([...read].slice(-1000))); } catch { /* Audit remains readable. */ }
            refresh();
        });
        refresh();
    });
});
