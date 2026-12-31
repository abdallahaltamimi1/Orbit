// Both assistants use this guard only when leaving via an assistant suggestion.
// Track changed controls in memory. Never copy form values into chat or browser storage.
(() => {
  if (window.orbitAssistantNavigation) return;
  const changed = new Set();
  const initial = new WeakMap();

  function value(field) {
    if (field.type === "password" || field.type === "file") return Boolean(field.value);
    if (field.matches("input[type=radio],input[type=checkbox]")) return field.checked;
    if (field.multiple && field.options) return JSON.stringify(Array.from(field.selectedOptions, o => o.index));
    return field.isContentEditable ? field.innerHTML : field.value;
  }

  function editable(field) {
    if (!field.matches("input,textarea,select,[contenteditable=true]")) return false;
    if (field.closest(".pa, #oc-form, [role=search], form[method=get i]") || field.type === "search") return false;
    return field.form || field.isContentEditable || field.closest("dialog,[role=dialog],#oc-messages") || field.matches("textarea,input[type=file]");
  }

  document.addEventListener("focusin", ({ target }) => {
    if (editable(target) && !initial.has(target)) initial.set(target, value(target));
  });
  function track({ target }) {
    if (!editable(target)) return;
    if (!initial.has(target)) initial.set(target, target.defaultValue);
    changed.add(target);
  }
  document.addEventListener("input", track, true);
  document.addEventListener("change", track, true);
  document.addEventListener("reset", event => {
    queueMicrotask(() => {
      if (event.defaultPrevented) return;
      for (const field of changed) if (field.form === event.target) {
        initial.delete(field);
        changed.delete(field);
      }
    });
  });

  function safe(path) {
    return typeof path === "string" && /^\/(?!\/)/.test(path) && !/[\\\s\u0000-\u001f]/.test(path)
      && new URL(path, location.origin).origin === location.origin;
  }
  // Some public pages don't otherwise load the shared modal. Load it only when needed.
  let dialogReady;
  function loadDialog() {
    if (!document.querySelector('link[href*="/shared/orbit-components.css"]')) {
      const style = document.createElement("link");
      style.rel = "stylesheet";
      style.href = "/shared/orbit-components.css";
      document.head.append(style);
    }
    if (window.OrbitUI) return Promise.resolve(true);
    return new Promise(resolve => {
      const script = document.createElement("script");
      script.src = "/shared/orbit-ui.js";
      script.onload = () => resolve(Boolean(window.OrbitUI));
      script.onerror = () => resolve(false);
      document.head.append(script);
    });
  }

  async function canLeave(path) {
    if (!safe(path)) return false;
    const next = new URL(path, location.origin);
    if (next.hash && next.pathname === location.pathname && next.search === location.search) return true;
    for (const field of changed) {
      if (!field.isConnected || value(field) === initial.get(field)) continue;
      dialogReady ??= loadDialog();
      if (!await dialogReady) { dialogReady = null; return false; }
      const ar = document.documentElement.lang.startsWith("ar");
      return window.OrbitUI.confirm({
        title: ar ? "مغادرة الصفحة؟" : "Leave this page?",
        message: ar ? "ستفقد التغييرات التي لم تحفظها." : "Your unsaved changes will be lost.",
        ok: ar ? "مغادرة دون حفظ" : "Leave without saving",
        tone: "danger"
      });
    }
    return true;
  }
  document.addEventListener("click", event => {
    const link = event.target.closest(".pa-log a, #oc-messages a");
    if (!link || event.defaultPrevented || event.ctrlKey || event.metaKey || event.shiftKey || link.target === "_blank") return;
    if (link.hasAttribute("download") || link.hasAttribute("data-o-confirm")) return;
    event.preventDefault();
    go(link.getAttribute("href"));
  });
  let checking = false;
  async function go(path) {
    if (checking) return;
    checking = true;
    try {
      if (await canLeave(path)) location.assign(path);
    } finally {
      checking = false;
    }
  }
  window.orbitAssistantNavigation = { safe, go };
})();
