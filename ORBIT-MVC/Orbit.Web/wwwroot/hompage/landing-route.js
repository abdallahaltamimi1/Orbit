/* The homepage is served at /, /home, /index.html and /hompage/hompage.html. Its assets resolve through
   <base href="/hompage/hompage.html">, which makes links like "#features" navigate to /hompage/hompage.html#features
   when the visitor is on another landing route. Keep in-page anchors on the current route instead. */
(() => {
  const canonical = "/hompage/hompage.html";
  if (location.pathname === canonical) return;
  document.addEventListener("click", (event) => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target.closest?.("a[href]");
    if (!link || link.target) return;
    let url;
    try { url = new URL(link.href, location.href); } catch { return; }
    if (url.origin !== location.origin || url.pathname !== canonical || !url.hash) return;
    let target = null;
    try { target = document.getElementById(decodeURIComponent(url.hash.slice(1))); } catch { return; }
    if (!target) return;
    event.preventDefault();
    history.pushState(null, "", location.pathname + location.search + url.hash);
    target.scrollIntoView({ behavior: matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth", block: "start" });
  }, true);
})();
