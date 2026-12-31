(() => {
  const guide = document.querySelector(".price-guide");
  if (!guide) return;
  const panels = guide.querySelectorAll(".price-panel");
  const links = guide.querySelectorAll(".price-audience a");
  const billing = guide.querySelector(".price-period");

  // Keep links from the assistant, bookmarks and the browser's Back button working.
  function selectAudience() {
    const target = location.hash.slice(1);
    const active = [...panels].some(panel => panel.id === target) ? target : guide.dataset.default;
    for (const panel of panels) {
      panel.hidden = panel.id !== active;
      if (!panel.hidden && billing) billing.hidden = !panel.querySelector(".tier-premium .tier-amount");
    }
    for (const link of links) {
      if (link.hash === "#" + active) link.setAttribute("aria-current", "true");
      else link.removeAttribute("aria-current");
    }
  }

  for (const link of links) {
    link.addEventListener("click", event => {
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      if (location.hash !== link.hash) history.pushState(null, "", location.pathname + location.search + link.hash);
      selectAudience();
    });
  }
  window.addEventListener("hashchange", selectAudience);
  selectAudience();

  // Keep the same billing period when changing audience. With scripts disabled
  // the server-rendered prices for both periods remain readable.
  guide.dataset.billing = "month";
  billing?.addEventListener("click", event => {
    const period = event.target.closest("[data-period]")?.dataset.period;
    const yearly = period ? period === "year" : guide.dataset.billing !== "year";
    guide.dataset.billing = yearly ? "year" : "month";
    billing.setAttribute("aria-checked", String(yearly));
  });
})();
