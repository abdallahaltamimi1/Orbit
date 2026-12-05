// Student home: the search box grows as the student types (up to a limit); Enter submits, Shift+Enter adds a line.
(() => {
  "use strict";
  const box = document.getElementById("student-search");
  const form = document.getElementById("student-search-form");
  if (!box || !form) return;
  const status = document.getElementById("student-search-status");
  const cancel = document.getElementById("student-search-cancel");
  const submit = form.querySelector('[type="submit"]');
  let pending = null;
  const grow = () => {
    box.style.height = "auto";
    box.style.height = Math.min(box.scrollHeight, 260) + "px";
    box.style.overflowY = box.scrollHeight > 260 ? "auto" : "hidden";
  };
  box.addEventListener("input", grow);
  box.addEventListener("keydown", (event) => {
    if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      if (box.value.trim()) form.requestSubmit();
    }
  });
  form.addEventListener("submit", async (event) => {
    if (!box.value.trim()) { event.preventDefault(); box.focus(); }
    else if (form.dataset.aiEntry === "true") {
      event.preventDefault();
      if (pending) return;
      pending = new AbortController();
      submit.disabled = true;
      status.hidden = false;
      status.textContent = form.dataset.aiLoading;
      cancel.hidden = false;
      const url = new URL(form.action);
      url.searchParams.set("topic", box.value.trim());
      try {
        const response = await fetch(url, { credentials: "same-origin", cache: "no-store", signal: pending.signal });
        if (!response.ok || new URL(response.url).pathname !== "/student/ai-learning") throw new Error("AI_ENTRY_UNAVAILABLE");
        location.assign(url);
      } catch (error) {
        status.textContent = error.name === "AbortError" ? form.dataset.aiCancelled : form.dataset.aiError;
      } finally {
        pending = null;
        submit.disabled = false;
        cancel.hidden = true;
      }
    }
  });
  cancel?.addEventListener("click", () => pending?.abort());
  grow();
})();
