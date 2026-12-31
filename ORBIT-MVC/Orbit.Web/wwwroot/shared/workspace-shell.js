/* Behaviour for the server-rendered workspace shell (#orbit-rail and the top-bar actions).
   Presentation preferences only: theme, sidebar collapse and the mobile menu. Language is decided by the server
   (culture cookie, GET /culture) and every label is rendered localized, so nothing here translates or stores a language.
   The role, name, links and notifications are rendered by the server; only the signed-in photo is loaded here, without browser storage. */
(() => {
  "use strict";
  const sun = '<circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l2 2m10 10 2 2M5 19l2-2m12-12-2 2"/>';
  const moon = '<path d="M21 13A9 9 0 0 1 11 3a9 9 0 1 0 10 10Z"/>';

  function themeButton() {
    const button = document.querySelector("[data-orbit-theme-toggle]");
    if (!button) return;
    const paint = () => {
      const dark = document.documentElement.dataset.theme === "dark";
      const label = dark ? button.dataset.labelToLight : button.dataset.labelToDark;
      button.setAttribute("aria-pressed", String(dark));
      if (label) { button.setAttribute("aria-label", label); button.title = label; }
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
    const nav = railEl.querySelector("nav");
    const page = document.getElementById("orbit-page");
    const collapsed = () => { try { return localStorage.getItem("orbit.sidebar.collapsed") === "true"; } catch { return false; } };
    const paintCollapse = () => {
      const isCollapsed = collapsed();
      body.classList.toggle("orbit-sidebar-collapsed", isCollapsed);
      if (!collapse) return;
      const label = isCollapsed ? collapse.dataset.labelExpand : collapse.dataset.labelCollapse;
      collapse.setAttribute("aria-expanded", String(!isCollapsed));
      if (label) { collapse.setAttribute("aria-label", label); collapse.title = label; }
    };
    collapse?.addEventListener("click", () => {
      try { localStorage.setItem("orbit.sidebar.collapsed", String(!collapsed())); } catch { /* keep current state */ }
      paintCollapse();
    });
    paintCollapse();

    const toggle = document.createElement("button");
    toggle.id = "orbit-mobile-toggle";
    toggle.type = "button";
    toggle.setAttribute("aria-label", nav?.dataset.labelOpen || "Menu");
    toggle.setAttribute("aria-expanded", "false");
    toggle.setAttribute("aria-controls", "orbit-rail");
    toggle.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h16"/></svg>';
    const shade = document.createElement("button");
    shade.id = "orbit-mobile-shade";
    shade.type = "button";
    shade.setAttribute("aria-label", nav?.dataset.labelClose || "Close");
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

  // Only the two signed-in shell avatars. Keep initials until an authorized
  // image has loaded, and ignore stale loads after replacement or removal.
  function accountPhoto() {
    const avatars = [...document.querySelectorAll("#orbit-rail .orbit-identity .orbit-avatar, .orbit-workspace-actions .orbit-account-menu > .top-avatar")];
    if (!avatars.length) return;
    const initials = avatars.map(el => el.textContent);
    let current;
    function show(url) {
      current = url;
      avatars.forEach((el, index) => {
        el.textContent = initials[index];
        if (!url) return;
        const photo = new Image();
        photo.alt = "";
        photo.onload = () => { if (url === current) el.replaceChildren(photo); };
        photo.src = url;
      });
    }
    if (document.getElementById("pf-details")) {
      document.addEventListener("orbit:account-photo", event => show(event.detail));
    } else {
      fetch("/account/profile-details", { cache: "no-store", redirect: "error", signal: AbortSignal.timeout(12000) })
        .then(response => response.ok ? response.json() : null)
        .then(data => show(data?.photoUrl))
        .catch(() => { /* Initials remain available offline. */ });
    }
  }

  document.addEventListener("DOMContentLoaded", () => {
    accountPhoto();
    themeButton();
    rail();
    menus();
  });
})();
