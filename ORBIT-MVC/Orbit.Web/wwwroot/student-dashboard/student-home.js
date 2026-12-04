// Student home: the search box grows as the student types (up to a limit); Enter submits, Shift+Enter adds a line.
(() => {
  "use strict";
  const box = document.getElementById("student-search");
  const form = document.getElementById("student-search-form");
  if (!box || !form) return;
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
  form.addEventListener("submit", (event) => {
    if (!box.value.trim()) { event.preventDefault(); box.focus(); }
  });
  grow();
})();
