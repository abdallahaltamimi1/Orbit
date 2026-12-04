for (const picker of document.querySelectorAll("[data-mobile-day]")) {
    picker.addEventListener("change", () => { picker.closest(".sp-grid-wrap").dataset.visibleDay = picker.value; });
}

const draft = document.getElementById("draft-form");
const editor = document.getElementById("period-dialog");
if (draft && editor) {
    const cells = [...draft.querySelectorAll("[data-slot]")];
    const slots = Array.from({ length: 35 }, (_, index) => draft.elements.namedItem(`Slots[${index}]`));
    const assignment = document.getElementById("period-assignment");
    const swap = document.getElementById("swap-period");
    const feedback = document.getElementById("draft-feedback");
    const publication = document.getElementById("publish-form");
    const preview = document.getElementById("preview-dialog");
    const previewCells = [...preview.querySelectorAll("[data-slot]")];
    let selected;
    let dragged;

    function paint(cell) {
        const index = Number(cell.dataset.slot);
        const option = [...assignment.options].find(option => option.value === slots[index].value);
        const subject = option?.dataset.subject ?? draft.dataset.empty;
        const teacher = option?.dataset.teacher ?? "";
        cell.querySelector("strong").textContent = subject;
        cell.querySelector("small").textContent = teacher;
        cell.classList.toggle("sp-empty", !slots[index].value);
        if (cell instanceof HTMLButtonElement) {
            cell.draggable = Boolean(slots[index].value);
            const period = swap.options[index + 1].textContent;
            cell.setAttribute("aria-label", `${period}، ${subject} ${teacher}`);
        }
    }

    function openEditor(index, destination = "") {
        if (selected !== undefined) swap.options[selected + 1].disabled = false;
        selected = index;
        assignment.value = slots[index].value;
        swap.value = destination;
        swap.options[index + 1].disabled = true;
        assignment.disabled = swap.value !== "";
        editor.showModal();
    }

    swap.addEventListener("change", () => { assignment.disabled = swap.value !== ""; });
    editor.querySelector("form").addEventListener("submit", event => {
        if (event.submitter?.value !== "apply") return;
        if (swap.value !== "") {
            const destination = Number(swap.value);
            [slots[selected].value, slots[destination].value] = [slots[destination].value, slots[selected].value];
        } else {
            slots[selected].value = assignment.value;
        }
        cells.forEach(paint);
        feedback.textContent = draft.dataset.edited;
        feedback.hidden = false;
        if (publication) publication.querySelector("button").disabled = true;
    });

    for (const cell of cells) {
        const index = Number(cell.dataset.slot);
        cell.addEventListener("click", () => openEditor(index));
        cell.addEventListener("dragstart", event => {
            dragged = index;
            event.dataTransfer.effectAllowed = "move";
            event.dataTransfer.setData("text/plain", String(index));
        });
        cell.addEventListener("dragend", () => { dragged = undefined; });
        cell.addEventListener("dragover", event => {
            if (dragged !== undefined && dragged !== index) event.preventDefault();
        });
        cell.addEventListener("drop", event => {
            if (dragged === undefined || dragged === index) return;
            event.preventDefault();
            openEditor(dragged, String(index));
        });
    }

    document.getElementById("preview-draft").addEventListener("click", () => {
        previewCells.forEach(paint);
        preview.showModal();
    });
}

