// Showcase helpers: (1) shows the live value of every colour swatch (so the page can never disagree with orbit-tokens.css),
// (2) toast and loading demo buttons. The components themselves are driven by the shared orbit-ui.js.
(() => {
  "use strict";
  const toHex = (rgb) => {
    const parts = rgb.match(/\d+(\.\d+)?/g)?.slice(0, 3).map(Number);
    return parts ? "#" + parts.map((p) => Math.round(p).toString(16).padStart(2, "0")).join("").toUpperCase() : rgb;
  };
  document.querySelectorAll("[data-ds-swatch]").forEach((swatch) => {
    const probe = swatch.querySelector(".ds-chip");
    const label = swatch.querySelector("[data-ds-value]");
    if (probe && label) label.textContent = toHex(getComputedStyle(probe).backgroundColor);
  });
  document.querySelectorAll("[data-ds-toast]").forEach((button) => button.addEventListener("click", () =>
    window.OrbitUI?.toast(button.dataset.dsMessage, { tone: button.dataset.dsToast, detail: button.dataset.dsDetail })));
  document.querySelectorAll("[data-ds-busy]").forEach((button) => button.addEventListener("click", () => {
    button.setAttribute("aria-busy", "true");
    setTimeout(() => button.removeAttribute("aria-busy"), 1800);
  }));
})();
