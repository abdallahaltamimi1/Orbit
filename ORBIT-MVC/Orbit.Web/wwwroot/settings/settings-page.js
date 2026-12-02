/* Settings page: appearance is a browser preference; language is the server culture (GET /culture, LOCALIZATION-CONTRACT.md). */
(() => {
  "use strict";
  const form = document.getElementById("settings-form");
  if (!form) return;
  const status = document.getElementById("status");
  const key = "orbit.settings.appearance";
  const read = (name, fallback) => { try { return JSON.parse(localStorage.getItem(name)) ?? fallback; } catch { return fallback; } };
  const saved = () => {
    const value = read(key, null) ?? (read("orbit.student.v1", {}) || {}).theme ?? localStorage.getItem("orbitTheme");
    return ["light", "dark", "auto"].includes(value) ? value : "auto";
  };
  const paint = () => {
    form.elements.appearance.value = saved();
    form.elements.lang.value = form.dataset.culture;
    const world = document.querySelector(".settings-world");
    if (world) world.dataset.preview = document.documentElement.dataset.theme || "light";
  };
  paint();
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    const appearance = form.elements.appearance.value;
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
    const lang = form.elements.lang.value;
    if (lang !== form.dataset.culture) {
      location.href = "/culture?culture=" + encodeURIComponent(lang) + "&returnUrl=" + encodeURIComponent(form.dataset.return || "/");
      return;
    }
    if (status) status.textContent = form.dataset.saved;
  });
  document.getElementById("cancel-settings")?.addEventListener("click", () => { paint(); if (status) status.textContent = ""; });
})();
