// The public website is light only. Some older page scripts apply a saved or system dark theme, so for visitors this puts
// light back whenever that happens. Nothing the person saved is changed: after signing in, their workspace is as they left it.
(() => {
  const root = document.documentElement;
  // A theme button would now do nothing, so visitors do not see one. Some are drawn later by script, hence a style rule.
  const hide = document.createElement("style");
  hide.textContent = '[data-action="theme"], [data-orbit-theme-toggle], #orbit-theme-toggle { display: none !important; }';
  document.head.append(hide);
  const keep = () => {
    for (const element of [root, document.body]) if (element && element.dataset.theme !== "light") element.dataset.theme = "light";
    if (root.style.colorScheme !== "light") root.style.colorScheme = "light";
  };
  const watch = new MutationObserver(keep);
  watch.observe(root, { attributes: true, attributeFilter: ["data-theme", "style"] });
  document.addEventListener("DOMContentLoaded", () => {
    watch.observe(document.body, { attributes: true, attributeFilter: ["data-theme"] });
    keep();
  });
  keep();
})();
