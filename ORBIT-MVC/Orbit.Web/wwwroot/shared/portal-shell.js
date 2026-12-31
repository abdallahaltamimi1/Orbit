/* Shared feedback and loading, loaded once on authenticated portal pages. */
(() => {
  if (document.querySelector("script[data-orbit-motion]")) return;
  const base = new URL("../shared/", location.href);
  const css = document.createElement("link");
  css.rel = "stylesheet";
  css.href = new URL("motion-system.css", base).href;
  document.head.append(css);
  const script = document.createElement("script");
  script.dataset.orbitMotion = "true";
  script.src = new URL("motion-system.js", base).href;
  document.head.append(script);
})();
(() => {
  "use strict";
  if (!window.OrbitThemePreference) {
    const valid = (value) => ["light", "dark", "auto"].includes(value),
      read = (key, fallback) => {
        try { return OrbitAuth.get(key, fallback); } catch { return fallback; }
      },
      preference = () => {
        const saved = read("orbit.settings.appearance", null),
          prefs = read("orbit.student.v1", {}),
          legacy = localStorage.getItem("orbitTheme") || localStorage.getItem("theme") || "light";
        return valid(saved) ? saved : valid(prefs.theme) ? prefs.theme : valid(legacy) ? legacy : "light";
      },
      resolve = () => {
        const selected = preference();
        return selected === "auto" ? matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light" : selected;
      },
      apply = () => {
        const theme = resolve();
        document.documentElement.dataset.orbitAppearance = preference();
        document.documentElement.dataset.theme = theme;
        document.body.dataset.theme = theme;
        return theme;
      },
      save = (selected) => {
        if (!valid(selected)) return apply();
        const theme = selected === "auto" ? matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light" : selected;
        OrbitAuth.set("orbit.settings.appearance", selected);
        OrbitAuth.set("orbit.student.v1", { ...read("orbit.student.v1", {}), theme });
        OrbitAuth.set("orbit.preferences", { ...read("orbit.preferences", {}), theme });
        localStorage.setItem("orbitTheme", theme);
        return apply();
      };
    window.OrbitThemePreference = { read: () => ({ preference: preference(), theme: resolve() }), apply, save };
    const systemAppearance = matchMedia("(prefers-color-scheme: dark)");
    systemAppearance.addEventListener?.("change", () => { if (preference() === "auto") apply(); });
    if (!window.__orbitThemeToggleCapture) {
      window.__orbitThemeToggleCapture = true;
      document.addEventListener("click", (event) => {
        if (!event.target.closest?.('[data-action="theme"]')) return;
        save(apply() === "dark" ? "light" : "dark");
      }, true);
    }
    window.addEventListener("storage", (event) => {
      if (["orbit.settings.appearance", "orbit.student.v1", "orbitTheme", "theme"].includes(event.key)) apply();
    });
    apply();
  } else {
    window.OrbitThemePreference.apply();
  }
  // The sidebar is rendered by the server (WorkspaceRail) and driven by workspace-shell.js. This script used to build a
  // second sidebar from localStorage "orbitUser", which could replace the real menu with leftover demo data. It no longer
  // creates or changes any navigation. tests/design-architecture-guard.cjs keeps it that way.
})();

/* Optional, explicitly initialized presentation content; no automatic data mutation. */
document.addEventListener("DOMContentLoaded", () => {
  if (!window.OrbitAuth?.current() || !window.ORBIT) return;
  const css = document.createElement("link");
  css.rel = "stylesheet";
  css.href = "../shared/presentation.css";
  document.head.append(css);
  const script = document.createElement("script");
  script.src = "../shared/presentation.js";
  document.head.append(script);
});
