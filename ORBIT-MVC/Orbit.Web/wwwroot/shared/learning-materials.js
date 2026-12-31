/* Learning materials: send the question without leaving the page. Without JavaScript the form still works and the server returns the whole page. */
(() => {
  "use strict";
  const form = document.querySelector("[data-lm-ask]");
  if (!form) return;
  const answer = document.querySelector("[data-lm-answer]");
  const working = document.querySelector("[data-lm-working]");
  const button = form.querySelector("button[type=submit]");

  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (button.disabled) return;
    button.disabled = true;
    button.setAttribute("aria-busy", "true");
    working.hidden = false;
    answer.replaceChildren();
    try {
      const response = await fetch(form.action, { method: "POST", body: new FormData(form), credentials: "same-origin", headers: { "X-Requested-With": "XMLHttpRequest" } });
      if (!response.ok || response.redirected) throw new Error(String(response.status));
      answer.innerHTML = await response.text();   // rendered by our own server; every value is encoded there
    } catch {
      const message = document.createElement("p");
      message.className = "o-alert warning";
      message.textContent = form.dataset.failed;
      answer.replaceChildren(message);
    } finally {
      button.disabled = false;
      button.removeAttribute("aria-busy");
      working.hidden = true;
    }
  });
})();
