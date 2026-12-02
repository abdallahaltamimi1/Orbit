/* Behaviour for the server-rendered workspace shell (#orbit-rail and the top-bar actions).
   Presentation preferences only: language, theme, sidebar collapse and the mobile menu. The role, name, links and
   notifications are rendered by the server; nothing here reads or stores an account, role or session. */
(() => {
  "use strict";
  const PREFS = "orbit.student.v1"; // same preference record the other ORBIT pages already use for language
  const readJson = (key) => { try { return JSON.parse(localStorage.getItem(key) || "{}") || {}; } catch { return {}; } };
  const lang = readJson(PREFS).lang === "en" ? "en" : "ar";
  // Applied while parsing so the page never flashes the wrong direction.
  document.documentElement.lang = lang;
  document.documentElement.dir = lang === "ar" ? "rtl" : "ltr";

  const sun = '<circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l2 2m10 10 2 2M5 19l2-2m12-12-2 2"/>';
  const moon = '<path d="M21 13A9 9 0 0 1 11 3a9 9 0 1 0 10 10Z"/>';

  function localise() {
    for (const el of document.querySelectorAll("[data-ar][data-en]")) el.textContent = el.dataset[lang];
    for (const el of document.querySelectorAll("[data-label-ar][data-label-en]")) {
      const label = el.dataset[lang === "en" ? "labelEn" : "labelAr"];
      el.setAttribute("aria-label", label);
      if (el.tagName !== "SUMMARY") el.title = label;
    }
    const unread = document.getElementById("premium-unread");
    const bell = document.querySelector(".orbit-notifications summary");
    if (bell) bell.setAttribute("aria-label", (lang === "en" ? "Notifications, " + (unread?.textContent || 0) + " unread" : "الإشعارات، " + (unread?.textContent || 0) + " غير مقروءة"));
  }

  function languageButton() {
    const button = document.getElementById("orbit-language-button");
    if (!button) return;
    button.textContent = lang === "ar" ? "English" : "العربية";
    const label = lang === "ar" ? "التبديل إلى الإنجليزية" : "Switch to Arabic";
    button.setAttribute("aria-label", label);
    button.title = label;
    button.addEventListener("click", () => {
      const next = lang === "ar" ? "en" : "ar";
      try {
        const current = readJson(PREFS);
        current.lang = next;
        localStorage.setItem(PREFS, JSON.stringify(current));
        localStorage.setItem("orbitLanguage", next);
        localStorage.setItem("language", next);
      } catch { return; }
      location.reload();
    });
  }

  function themeButton() {
    const button = document.querySelector("[data-orbit-theme-toggle]");
    if (!button) return;
    const paint = () => {
      const dark = document.documentElement.dataset.theme === "dark";
      const label = lang === "en" ? (dark ? "Switch to light mode" : "Switch to dark mode") : (dark ? "التبديل إلى الوضع الفاتح" : "التبديل إلى الوضع الداكن");
      button.setAttribute("aria-pressed", String(dark));
      button.setAttribute("aria-label", label);
      button.title = label;
      button.querySelector("svg").innerHTML = dark ? sun : moon;
    };
    button.addEventListener("click", () => {
      const next = document.documentElement.dataset.theme === "dark" ? "light" : "dark";
      document.documentElement.dataset.theme = next;
      document.documentElement.dataset.orbitAppearance = next;
      document.documentElement.style.colorScheme = next;
      document.body.dataset.theme = next;
      try {
        localStorage.setItem("orbit.settings.appearance", JSON.stringify(next));
        localStorage.setItem("orbitTheme", next);
        localStorage.setItem("theme", next);
      } catch { /* the choice still applies for this page */ }
      paint();
    });
    paint();
    new MutationObserver(paint).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
  }

  function rail() {
    const railEl = document.getElementById("orbit-rail");
    if (!railEl) return;
    const body = document.body;
    const collapse = document.getElementById("orbit-rail-collapse");
    const page = document.getElementById("orbit-page");
    const collapsed = () => { try { return localStorage.getItem("orbit.sidebar.collapsed") === "true"; } catch { return false; } };
    const paintCollapse = () => {
      const isCollapsed = collapsed();
      body.classList.toggle("orbit-sidebar-collapsed", isCollapsed);
      if (!collapse) return;
      const label = lang === "en" ? (isCollapsed ? "Expand sidebar" : "Collapse sidebar") : (isCollapsed ? "توسيع القائمة" : "طي القائمة");
      collapse.setAttribute("aria-expanded", String(!isCollapsed));
      collapse.setAttribute("aria-label", label);
      collapse.title = label;
    };
    collapse?.addEventListener("click", () => {
      try { localStorage.setItem("orbit.sidebar.collapsed", String(!collapsed())); } catch { /* keep current state */ }
      paintCollapse();
    });
    paintCollapse();

    const toggle = document.createElement("button");
    toggle.id = "orbit-mobile-toggle";
    toggle.type = "button";
    toggle.setAttribute("aria-label", lang === "en" ? "Open navigation" : "فتح القائمة");
    toggle.setAttribute("aria-expanded", "false");
    toggle.setAttribute("aria-controls", "orbit-rail");
    toggle.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h16"/></svg>';
    const shade = document.createElement("button");
    shade.id = "orbit-mobile-shade";
    shade.type = "button";
    shade.setAttribute("aria-label", lang === "en" ? "Close navigation" : "إغلاق القائمة");
    const setOpen = (open) => {
      body.classList.toggle("orbit-menu-open", open);
      toggle.setAttribute("aria-expanded", String(open));
      if (page) page.inert = open;
      if (open) railEl.querySelector("a")?.focus();
    };
    toggle.addEventListener("click", () => setOpen(!body.classList.contains("orbit-menu-open")));
    shade.addEventListener("click", () => setOpen(false));
    railEl.addEventListener("click", (event) => { if (event.target.closest("nav a")) setOpen(false); });
    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && body.classList.contains("orbit-menu-open")) { setOpen(false); toggle.focus(); }
    });
    body.append(toggle, shade);
    // Keep the active item visible when the list is longer than the sidebar.
    const nav = railEl.querySelector("nav");
    const active = nav?.querySelector(".is-current");
    if (nav && active) {
      const offset = active.getBoundingClientRect().top - nav.getBoundingClientRect().top + nav.scrollTop;
      nav.scrollTop = Math.max(0, offset - nav.clientHeight / 2 + active.offsetHeight / 2);
    }
  }

  function menus() {
    const all = () => [...document.querySelectorAll(".orbit-workspace-actions details")];
    document.addEventListener("click", (event) => {
      for (const details of all()) if (details.open && !details.contains(event.target)) details.open = false;
    });
    document.addEventListener("keydown", (event) => {
      if (event.key !== "Escape") return;
      for (const details of all()) if (details.open) { details.open = false; details.querySelector("summary")?.focus(); }
    });
    for (const details of all()) {
      details.addEventListener("toggle", () => {
        if (!details.open) return;
        for (const other of all()) if (other !== details) other.open = false;
      });
    }
  }

  document.addEventListener("DOMContentLoaded", () => {
    if (lang === "en") localise();
    else for (const el of document.querySelectorAll("[data-label-ar]")) { /* Arabic labels are already server-rendered */ }
    languageButton();
    themeButton();
    rail();
    menus();
  });
})();
