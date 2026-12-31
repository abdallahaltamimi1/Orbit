(() => {
  "use strict";
  const root = document.documentElement;
  const params = new URLSearchParams(location.search);
  const get = id => document.getElementById(id);
  const translated = document.querySelectorAll("[data-en]");
  const labels = document.querySelectorAll("[data-label]");
  translated.forEach(el => el.dataset.ar = el.textContent);
  labels.forEach(el => el.dataset.arLabel = el.getAttribute("aria-label"));

  // Keep preview controls independent of the saved site settings.
  function language(lang) {
    const english = lang === "en";
    root.lang = english ? "en" : "ar";
    root.dir = english ? "ltr" : "rtl";
    document.title = english ? "ORBIT | Homepage preview" : "ORBIT | معاينة الصفحة الرئيسية";
    translated.forEach(el => el.textContent = el.dataset[root.lang]);
    labels.forEach(el => el.setAttribute("aria-label", english ? el.dataset.label : el.dataset.arLabel));
  }
  let lang = params.get("lang");
  try { lang ||= localStorage.getItem("orbitLanguage"); } catch {}
  language(lang);
  get("language").onclick = () => language(root.lang === "ar" ? "en" : "ar");

  function theme(value) {
    if (value !== "light" && value !== "dark") return;
    root.dataset.theme = document.body.dataset.theme = root.style.colorScheme = value;
  }
  document.addEventListener("DOMContentLoaded", () => theme(params.get("theme")));
  get("theme").onclick = () => theme(root.dataset.theme === "dark" ? "light" : "dark");

  const menu = get("menu");
  function toggleMenu(open) {
    menu.setAttribute("aria-expanded", String(open));
    get("navigation").classList.toggle("visible", open);
  }
  menu.onclick = () => {
    const opening = menu.getAttribute("aria-expanded") !== "true";
    toggleMenu(opening);
    if (opening) get("navigation").querySelector("a").focus();
  };
  get("navigation").addEventListener("focusout", event => {
    if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget) && event.relatedTarget !== menu) {
      toggleMenu(false);
    }
  });
  document.addEventListener("click", e => {
    if (!menu.contains(e.target)) toggleMenu(false);
  });
  document.addEventListener("keydown", e => {
    if (e.key === "Escape" && menu.getAttribute("aria-expanded") === "true") {
      toggleMenu(false);
      menu.focus();
    }
  });

  // QuestPreviewController only offers a guest preview outside production.
  // Expose the choice on the local design review host only.
  if (["localhost", "127.0.0.1", "[::1]"].includes(location.hostname)) {
    get("quest").dataset.dialog = "games";
  }
  document.querySelectorAll("[data-dialog]").forEach(trigger => {
    trigger.setAttribute("aria-haspopup", "dialog");
    trigger.addEventListener("click", event => {
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      const dialog = get(trigger.dataset.dialog);
      dialog.showModal();
      dialog.querySelector("video")?.play().catch(() => { /* native controls remain available */ });
    });
  });
  document.querySelectorAll("dialog").forEach(dialog => {
    dialog.querySelector("[data-close]").onclick = () => dialog.close();
    dialog.addEventListener("close", () => dialog.querySelector("video")?.pause());
    dialog.addEventListener("click", e => {
      if (e.target !== dialog) return;
      const rect = dialog.getBoundingClientRect();
      if (e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom) dialog.close();
    });
  });
})();

