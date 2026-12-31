(() => {
  "use strict";
  const page = document.querySelector(".ay-workspace, [data-motion-tabs]");
  if (!page) return;
  const tabs = [...page.querySelectorAll(".ay-tab")];
  const selected = tabs.find(tab => tab.hasAttribute("aria-current"));
  const indicator = selected?.querySelector(".ay-indicator");
  const reduce = matchMedia("(prefers-reduced-motion: reduce)");

  // Ordinary MVC links own navigation. On browsers without a cross-document
  // transition, measure both tabs in the new document (RTL and two-row layouts).
  function slideFromPrevious() {
    if (!indicator || reduce.matches || !indicator.animate || !document.referrer) return;
    const prior = new URL(document.referrer);
    const previous = tabs.find(tab => {
      const link = new URL(tab.href);
      return link.origin === prior.origin && link.pathname === prior.pathname &&
        (!link.searchParams.has("tab") || link.searchParams.get("tab") === (prior.searchParams.get("tab") || "All"));
    });
    if (!previous || previous === selected || performance.getEntriesByType("navigation")[0]?.type !== "navigate") return;
    const from = previous.getBoundingClientRect();
    const to = selected.getBoundingClientRect();
    const tokens = getComputedStyle(page);
    indicator.animate([
      { transform: `translate(${from.left - to.left}px, ${from.top - to.top}px)` },
      { transform: "translate(0, 0)" }
    ], {
      duration: parseFloat(tokens.getPropertyValue("--orbit-motion-enter")),
      easing: tokens.getPropertyValue("--orbit-motion-ease").trim()
    });
  }
  if ("onpagereveal" in window) {
    window.addEventListener("pagereveal", event => { if (!event.viewTransition) slideFromPrevious(); }, { once: true });
  } else {
    slideFromPrevious();
  }

  // Only show placeholders while a real request is outstanding. The timer
  // avoids a flash for quick responses and never intercepts or delays a link.
  const stage = page.querySelector(".ay-stage");
  const loading = page.querySelector(".ay-loading");
  if (!stage || !loading) return;
  let timer;
  function clearLoading() {
    clearTimeout(timer);
    stage.removeAttribute("aria-busy");
    loading.hidden = true;
  }
  window.navigation?.addEventListener("navigate", event => {
    clearLoading();
    if (event.destination.sameDocument || event.downloadRequest != null || event.hashChange || event.formData) return;
    const url = new URL(event.destination.url);
    const tab = tabs.find(link => link.href === url.origin + url.pathname);
    if (!tab || event.signal.aborted) return;
    timer = window.setTimeout(() => {
      if (event.signal.aborted || document.querySelector("dialog[open]")) return;
      loading.dataset.kind = url.pathname.split("/").pop();
      loading.hidden = false;
      stage.setAttribute("aria-busy", "true");
    }, 180);
    event.signal.addEventListener("abort", clearLoading, { once: true });
  });
  window.addEventListener("pageswap", clearLoading);
  window.addEventListener("pagehide", clearLoading);
  window.addEventListener("pageshow", clearLoading);
  window.navigation?.addEventListener("navigateerror", clearLoading);

  page.addEventListener("orbit:cell", event => {
    if (!reduce.matches) event.target.classList.add("ay-updated");
  });
  page.addEventListener("animationend", event => {
    if (event.animationName === "orbit-updated") event.target.classList.remove("ay-updated");
  });
})();
