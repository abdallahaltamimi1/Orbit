/* Weekly timetables. The published timetables of teachers and students use only part 1.
   The school's page: 2 tabs · 3 the draft on the page · 4 one period · 5 several periods · 6 drag and drop.
   Every change stays on the page until "Save draft". The server checks the assignments and the conflicts again. */

/* ---------- 1. One day at a time on a phone ---------- */
for (const picker of document.querySelectorAll("[data-mobile-day]")) {
    picker.addEventListener("change", () => { picker.closest(".sp-grid-wrap").dataset.visibleDay = picker.value; });
}

// Presentation only: the same subject name keeps its accent across published views.
// Never decorate the editable draft or change its assignments.
for (const grid of document.querySelectorAll('.sp-published')) {
    const today = new Date().getDay();
    const picker = grid.querySelector('[data-mobile-day]');
    if (today < 5 && picker) {
        picker.value = String(today);
        grid.dataset.visibleDay = String(today);
    }
    for (const header of grid.querySelectorAll('thead [data-grid-day]')) {
        if (Number(header.dataset.gridDay) === today) header.setAttribute('aria-current', 'date');
    }
    for (const cell of grid.querySelectorAll('.sp-cell:not(.sp-empty)')) {
        const subject = cell.querySelector('strong')?.textContent.trim().normalize() || '';
        let tone = 0;
        for (const letter of subject) tone = (tone + letter.codePointAt(0)) % 4;
        cell.dataset.subjectTone = String(tone);
    }
}

/* ---------- 2. Draft and published: one grid at a time. Changing the tab keeps what is not saved yet ---------- */
const workspace = document.querySelector("[data-tt]");
let unsaved = false;
if (workspace) {
    const tabs = [...workspace.querySelectorAll("[data-tt-tab]")];
    const section = workspace.querySelector("#section-id");
    const opened = section.value;
    for (const tab of tabs) {
        tab.addEventListener("click", event => {
            if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            for (const other of tabs) {
                if (other === tab) other.setAttribute("aria-current", "page"); else other.removeAttribute("aria-current");
            }
            for (const panel of workspace.querySelectorAll("[data-tt-panel]")) panel.hidden = panel.dataset.ttPanel !== tab.dataset.ttTab;
            workspace.querySelector("[data-tt-view]").value = tab.dataset.ttTab;
            history.replaceState(history.state, "", tab.href);
        });
    }
    section.addEventListener("change", async () => {
        if (unsaved && !await window.OrbitUI.confirm({ message: workspace.dataset.unsaved, tone: "danger" })) { section.value = opened; return; }
        unsaved = false;
        section.form.submit();
    });
    // An accepted form reloads the page with what the server holds now, so nothing is left to lose.
    document.addEventListener("orbit:done", () => { unsaved = false; });
    window.addEventListener("beforeunload", event => { if (unsaved) event.preventDefault(); });
}

const draft = document.getElementById("draft-form");
const editor = document.getElementById("period-dialog");
const source = document.getElementById("tt-data");
if (draft && editor) {
    /* ---------- 3. The draft on the page ---------- */
    const { assignments, busy } = source ? JSON.parse(source.textContent) : { assignments: [], busy: [] };
    const byId = new Map(assignments.map(item => [item.id, item]));
    const taken = new Map(busy.map(item => [item.teacher + item.slot, item.class]));
    const cells = [...draft.querySelectorAll("[data-slot]")];
    const slots = Array.from({ length: 35 }, (_, index) => draft.elements.namedItem(`Slots[${index}]`));
    const words = draft.dataset;
    const assignment = document.getElementById("period-assignment");
    const swap = document.getElementById("swap-period");
    const warning = document.getElementById("period-warning");
    const feedback = document.getElementById("draft-feedback");
    const publish = document.getElementById("publish-button");
    const preview = document.getElementById("preview-dialog");
    const fill = (template, value) => template.replace("{0}", value);
    const periodName = index => swap.options[index + 1].textContent;
    // The class that the teacher of this assignment already teaches in this period, if any.
    const clash = (id, index) => id ? taken.get(byId.get(id)?.schoolTeacherId + index) : undefined;

    function paint(cell) {
        const index = Number(cell.dataset.slot), id = slots[index].value, item = byId.get(id);
        const subject = item?.subjectName ?? words.empty, teacher = item?.teacherName ?? "", other = clash(id, index);
        cell.querySelector("strong").textContent = subject;
        cell.querySelector("small").textContent = other ? fill(words.busy, other) : teacher;
        cell.classList.toggle("sp-empty", !id);
        cell.classList.toggle("sp-conflict", Boolean(other));
        if (!(cell instanceof HTMLButtonElement)) return;
        cell.draggable = Boolean(id);
        cell.setAttribute("aria-label", `${periodName(index)}, ${subject} ${teacher}${other ? ", " + fill(words.busy, other) : ""}`);
    }

    function counts() {
        for (const lesson of draft.querySelectorAll("[data-tt-lesson]")) {
            const total = slots.filter(slot => slot.value === lesson.dataset.ttLesson).length;
            lesson.querySelector("[data-tt-count]").textContent = fill(words.count, total);
        }
    }

    // Every change goes through here: write the periods, draw them, and say what is still to do.
    function change(values) {
        for (const [index, id] of values) {
            if (slots[index].value === id) continue;
            slots[index].value = id;
            const updated = cells[order.get(index)];
            updated.classList.add("sp-edited");
            updated.dispatchEvent(new CustomEvent("orbit:cell", { bubbles: true }));
            unsaved = true;
        }
        cells.forEach(paint);
        counts();
        const conflicts = slots.filter((slot, index) => clash(slot.value, index)).length;
        feedback.textContent = [unsaved ? words.edited : "", conflicts ? fill(words.conflicts, conflicts) : ""].filter(Boolean).join(" ");
        feedback.classList.toggle("tt-warn", conflicts > 0);
        feedback.hidden = !feedback.textContent;
        if (publish) publish.disabled = unsaved;
    }
    const order = new Map(cells.map((cell, position) => [Number(cell.dataset.slot), position]));

    /* ---------- 4. One period: add, change, remove, or swap with another ---------- */
    let selected;
    function warn() {
        const other = swap.value === "" ? clash(assignment.value, selected) : undefined;
        warning.textContent = other ? fill(words.busy, other) : "";
        warning.hidden = !other;
    }
    function openEditor(index) {
        if (selected !== undefined) swap.options[selected + 1].disabled = false;
        selected = index;
        assignment.value = slots[index].value;
        swap.value = "";
        swap.options[index + 1].disabled = true;
        assignment.disabled = false;
        warn();
        editor.showModal();
    }
    const exchange = (from, to) => change([[from, slots[to].value], [to, slots[from].value]]);
    assignment.addEventListener("change", warn);
    swap.addEventListener("change", () => { assignment.disabled = swap.value !== ""; warn(); });
    editor.querySelector("form").addEventListener("submit", event => {
        if (event.submitter?.value !== "apply") return;
        if (swap.value !== "") exchange(selected, Number(swap.value)); else change([[selected, assignment.value]]);
    });

    /* ---------- 5. Several periods at once: a subject, its teacher, the periods, one button ---------- */
    const bulk = document.getElementById("tt-bulk"), start = document.getElementById("tt-start");
    const subject = document.getElementById("tt-subject"), teacher = document.getElementById("tt-teacher");
    const allocate = document.getElementById("tt-allocate"), clear = document.getElementById("tt-clear"), picked = document.getElementById("tt-picked");
    const pickText = picked?.textContent;
    const chosen = new Set();
    const picking = () => Boolean(bulk) && !bulk.hidden;

    function showBulk() {
        for (const cell of cells) {
            const index = Number(cell.dataset.slot);
            cell.classList.toggle("sp-picked", chosen.has(index));
            if (picking()) cell.setAttribute("aria-pressed", String(chosen.has(index))); else cell.removeAttribute("aria-pressed");
        }
        for (const lesson of draft.querySelectorAll("[data-tt-lesson]")) lesson.setAttribute("aria-pressed", String(picking() && lesson.dataset.ttLesson === teacher.value));
        const conflicts = [...chosen].filter(index => clash(teacher.value, index)).map(index => `${periodName(index)}: ${fill(words.busy, clash(teacher.value, index))}`);
        picked.textContent = conflicts.length ? conflicts.join(" ") : chosen.size ? fill(words.picked, chosen.size) : pickText;
        picked.classList.toggle("tt-warn", conflicts.length > 0);
        allocate.disabled = !teacher.value || !chosen.size || conflicts.length > 0;
        clear.disabled = ![...chosen].some(index => slots[index].value);
    }
    // The teachers come from the assignments of this section. A subject with one teacher needs no choice.
    function teachersOf(subjectId, id = "") {
        const rows = assignments.filter(item => item.subjectId === subjectId);
        teacher.replaceChildren(...rows.length > 1 ? [new Option(words.choose, "")] : [], ...rows.map(item => new Option(item.teacherName, item.id)));
        teacher.disabled = rows.length < 2;
        teacher.value = id || (rows.length === 1 ? rows[0].id : "");
    }
    function pick(on, id) {
        bulk.hidden = !on;
        start.setAttribute("aria-expanded", String(on));
        if (!on) chosen.clear();
        if (id) { subject.value = byId.get(id).subjectId; teachersOf(subject.value, id); }
        showBulk();
    }
    if (bulk) {
        start.addEventListener("click", () => { pick(bulk.hidden); if (picking()) subject.focus(); });
        document.getElementById("tt-stop").addEventListener("click", () => { pick(false); start.focus(); });
        subject.addEventListener("change", () => { teachersOf(subject.value); showBulk(); });
        teacher.addEventListener("change", showBulk);
        const apply = id => { change([...chosen].map(index => [index, id])); chosen.clear(); showBulk(); };
        allocate.addEventListener("click", () => apply(teacher.value));
        clear.addEventListener("click", () => apply(""));
        for (const lesson of draft.querySelectorAll("[data-tt-lesson]")) lesson.addEventListener("click", () => pick(true, lesson.dataset.ttLesson));
    }

    /* ---------- 6. Drag and drop: a period onto another swaps them, a subject onto a period places it ---------- */
    let dragged;   // { slot } or { lesson }
    const startDrag = what => event => {
        dragged = what;
        event.dataTransfer.effectAllowed = what.lesson ? "copy" : "move";
        event.dataTransfer.setData("text/plain", "orbit");
    };
    const endDrag = () => { dragged = undefined; cells.forEach(cell => cell.classList.remove("sp-over")); };
    for (const lesson of draft.querySelectorAll("[data-tt-lesson]")) {
        lesson.addEventListener("dragstart", startDrag({ lesson: lesson.dataset.ttLesson }));
        lesson.addEventListener("dragend", endDrag);
    }
    for (const cell of cells) {
        const index = Number(cell.dataset.slot);
        cell.addEventListener("click", () => {
            if (!picking()) return openEditor(index);
            if (!chosen.delete(index)) chosen.add(index);
            showBulk();
        });
        cell.addEventListener("dragstart", startDrag({ slot: index }));
        cell.addEventListener("dragend", endDrag);
        cell.addEventListener("dragover", event => {
            if (!dragged || dragged.slot === index) return;
            event.preventDefault();
            cell.classList.add("sp-over");
        });
        cell.addEventListener("dragleave", () => cell.classList.remove("sp-over"));
        cell.addEventListener("drop", event => {
            if (!dragged || dragged.slot === index) return;
            event.preventDefault();
            if (dragged.lesson) change([[index, dragged.lesson]]); else exchange(dragged.slot, index);
            endDrag();
        });
    }

    document.getElementById("preview-draft").addEventListener("click", () => {
        preview.querySelectorAll("[data-slot]").forEach(paint);
        preview.showModal();
    });
    change([]);
}
