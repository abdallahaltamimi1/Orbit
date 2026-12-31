// The public navbar: solid once the page is scrolled, and the menu on narrow screens.
(() => {
  const nav = document.querySelector("[data-public-nav]");
  const button = nav?.querySelector(".pub-burger");
  if (!nav || !button) return;

  // The home page already uses native smooth anchors with --nav-h scroll padding.
  // Measure the real bar so changing language or zoom keeps headings in view.
  if (nav.classList.contains("pub-nav--over")) {
    const home = nav.querySelector('.pub-links a[aria-current="page"]');
    const anchors = Array.from(nav.querySelectorAll('.pub-links a[href*="#"]'), link => ({
      link, section: document.getElementById(link.hash.slice(1))
    })).filter(item => item.section);
    let current = home;
    function update() {
      // Over a full-screen hero the bar stays see-through until the hero has scrolled past it.
      const hero = document.getElementById("hero");
      nav.classList.toggle("is-solid", hero ? hero.getBoundingClientRect().bottom <= nav.offsetHeight : window.scrollY > 32);
      const marker = nav.offsetHeight + 24;
      const active = anchors.find(({ section }) => {
        const rect = section.getBoundingClientRect();
        return rect.top <= marker && rect.bottom > marker;
      });
      const next = active?.link || home;
      if (current === next) return;
      current?.removeAttribute("aria-current");
      next?.setAttribute("aria-current", active ? "location" : "page");
      current = next;
    }
    function measure() {
      document.documentElement.style.setProperty("--nav-h", nav.offsetHeight + "px");
      update();
    }
    measure();
    new ResizeObserver(measure).observe(nav);
    addEventListener("scroll", update, { passive: true });
    addEventListener("pageshow", update);
  } else {
    const solid = () => nav.classList.toggle("is-solid", window.scrollY > 32);
    addEventListener("scroll", solid, { passive: true });
    solid();
  }

  const setMenu = (open) => {
    nav.classList.toggle("is-open", open);
    button.setAttribute("aria-expanded", String(open));
  };
  button.addEventListener("click", () => setMenu(!nav.classList.contains("is-open")));
  nav.addEventListener("click", (event) => { if (event.target.closest("a")) setMenu(false); });
  document.addEventListener("keydown", (event) => {
    if (event.key !== "Escape" || !nav.classList.contains("is-open")) return;
    setMenu(false);
    button.focus();
  });
})();
