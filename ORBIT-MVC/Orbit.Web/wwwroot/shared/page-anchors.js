/* Pages in _OrbitLayout set <base href> to the folder of their scripts and styles. The browser reads a link like
   "#faq" against that base, so it would leave the page. Keep every "#..." link on the page the visitor is on. */
(() => {
  window.addEventListener("click", (event) => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target.closest?.('a[href^="#"]');
    if (!link || link.target) return;
    event.preventDefault();
    location.hash = link.getAttribute("href");   // read against the current address: scrolls, focuses and updates :target
  });
})();
