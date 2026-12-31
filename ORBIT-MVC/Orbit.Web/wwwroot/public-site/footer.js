// Razor renders the public footer. Only the interactive controls need scripting.
(() => {
  "use strict";
  const footer = document.getElementById("orbit-site-footer");
  if (!footer) return;
  footer.querySelector(".orbit-footer-top").onclick = () => {
    window.scrollTo({
      top: 0,
      behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth",
    });
    const target = document.querySelector(".pub-brand, .bar .logo, main h1");
    target?.focus({ preventScroll: true });
  };
  const social = window.OrbitConfig?.socialLinks || {};
  for (const [name, url] of Object.entries(social)) {
    try {
      const parsed = new URL(url);
      if (parsed.protocol !== "https:") continue;
      const a = document.createElement("a");
      a.href = parsed.href;
      if (name.toLowerCase() === "whatsapp") {
        a.append(footer.querySelector('a[href^="https://wa.me/"] svg').cloneNode(true));
      } else {
        a.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" aria-hidden="true"><path d="M10 13a5 5 0 0 0 7 .5l3-3a5 5 0 0 0-7-7l-2 2M14 11a5 5 0 0 0-7-.5l-3 3a5 5 0 0 0 7 7l2-2"/></svg>';
      }
      a.setAttribute("aria-label", name);
      a.title = name;
      a.target = "_blank";
      a.rel = "noopener noreferrer";
      footer.querySelector(".orbit-social-links").append(a);
    } catch {}
  }
})();
