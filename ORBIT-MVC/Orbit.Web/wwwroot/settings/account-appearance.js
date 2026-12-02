(() => {
  const form = document.getElementById("appearance-settings");
  const status = document.getElementById("appearance-status");
  const key = "orbit.settings.appearance";
  const preferencesKey = "orbit.student.v1";
  const read = (name, fallback) => {
    try { return JSON.parse(localStorage.getItem(name)) ?? fallback; }
    catch { return fallback; }
  };
  const preferences = () => read(preferencesKey, {}) || {};
  const supported = ["auto", "light", "dark"];
  try {
    const saved = read(key, preferences().theme || localStorage.getItem("orbitTheme"));
    form.elements.appearance.value = supported.includes(saved) ? saved : "auto";
    form.elements.language.value = (localStorage.getItem("orbitLanguage") || preferences().lang) === "en" ? "en" : "ar";
  } catch {}
  form.addEventListener("submit", event => {
    event.preventDefault();
    try {
      const appearance = form.elements.appearance.value;
      const lang = form.elements.language.value;
      const theme = appearance === "auto"
        ? (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light")
        : appearance;
      localStorage.setItem(key, JSON.stringify(appearance));
      localStorage.setItem(preferencesKey, JSON.stringify({ ...preferences(), theme, lang }));
      localStorage.setItem("orbitTheme", theme);
      localStorage.setItem("orbitLanguage", lang);
      window.dispatchEvent(new StorageEvent("storage", { key }));
      status.textContent = "تم حفظ التفضيلات.";
    } catch {
      status.textContent = "تعذّر حفظ التفضيلات في هذا المتصفح.";
    }
  });
})();

