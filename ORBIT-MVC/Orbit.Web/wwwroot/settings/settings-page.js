/* Settings page: appearance is a browser preference; language is the server culture (GET /culture, LOCALIZATION-CONTRACT.md). */
(() => {
  "use strict";
  const form = document.getElementById("settings-form");
  if (!form) return;
  const status = document.getElementById("status");
  const key = "orbit.settings.appearance";
  // public-appearance.js already read the stored preference; the page starts from what is really in use.
  const saved = () => document.documentElement.dataset.orbitAppearance || "light";
  const mark = () => form.querySelectorAll("[data-current]").forEach((badge) => { badge.hidden = badge.dataset.current !== saved(); });
  const paint = () => {
    form.elements.appearance.value = saved();
    form.elements.lang.value = form.dataset.culture;
    mark();
  };
  paint();
  // The theme button in the top bar changes the same preference.
  new MutationObserver(paint).observe(document.documentElement, { attributes: true, attributeFilter: ["data-orbit-appearance"] });
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    const appearance = form.elements.appearance.value;
    const lang = form.elements.lang.value;
    const theme = appearance === "auto" ? (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light") : appearance;
    try {
      localStorage.setItem(key, JSON.stringify(appearance));
      localStorage.setItem("orbitTheme", theme);
      localStorage.setItem("theme", theme);
    } catch { /* the preference still applies to this page */ }
    document.documentElement.dataset.theme = theme;
    document.documentElement.dataset.orbitAppearance = appearance;
    document.documentElement.style.colorScheme = theme;
    document.body.dataset.theme = theme;
    if (lang !== form.dataset.culture) {
      location.href = "/culture?culture=" + encodeURIComponent(lang) + "&returnUrl=" + encodeURIComponent(form.dataset.return || "/");
      return;
    }
    if (status) status.textContent = form.dataset.saved;
  });
  document.getElementById("cancel-settings")?.addEventListener("click", () => { paint(); if (status) status.textContent = ""; });
})();
