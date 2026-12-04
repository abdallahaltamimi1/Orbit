document.querySelectorAll('[data-planner-print]').forEach(button => {
    button.addEventListener('click', () => window.print());
});
document.querySelectorAll('[data-planner-manual]').forEach(section => {
    const form = section.closest('form');
    const sessions = section.querySelector('[data-planner-sessions]');
    const duration = form.querySelector('[name="Input.DurationMinutes"]');
    const status = section.querySelector('[data-planner-timing-status]');
    const rows = [...section.querySelectorAll('[data-planner-session]')];
    function refresh() {
        const count = Number(sessions.value), length = Number(duration.value);
        const totals = [];
        rows.forEach(row => {
            const active = Number(row.dataset.plannerSession) <= count;
            row.hidden = !active;
            row.querySelectorAll('input,textarea').forEach(field => field.disabled = !active);
        });
        for (let session = 1; session <= count; session++) {
            const total = rows.filter(row => Number(row.dataset.plannerSession) === session)
                .reduce((sum, row) => sum + Number(row.querySelector('[data-planner-minutes]').value || 0), 0);
            totals.push(`${section.dataset.sessionLabel} ${session}: ${total} / ${length} ${section.dataset.minutesLabel}`);
        }
        const valid = Number.isInteger(count) && count >= 1 && count <= 4 &&
            Number.isInteger(length) && length >= 10 && length <= 240 &&
            totals.length === count && rows.filter(row => !row.hidden)
                .every(row => row.querySelector('[data-planner-minutes]').value !== '') &&
            totals.every((_, index) => rows.filter(row => Number(row.dataset.plannerSession) === index + 1)
                .reduce((sum, row) => sum + Number(row.querySelector('[data-planner-minutes]').value), 0) === length);
        status.textContent = totals.join(' · ');
        status.classList.toggle('error', !valid);
        return valid;
    }
    section.addEventListener('input', refresh);
    duration.addEventListener('input', refresh);
    form.addEventListener('submit', event => {
        if (!refresh()) {
            event.preventDefault();
            status.focus();
        }
    });
    status.tabIndex = -1;
    refresh();
});
