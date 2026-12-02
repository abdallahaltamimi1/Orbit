/* Keeps the browser-side language record in step with the server culture (LOCALIZATION-CONTRACT.md).
   The server renders <meta name="orbit-culture">; legacy pages that still build their DOM in JavaScript read
   localStorage["orbit.student.v1"].lang, so this runs first on every page and the server value always wins. */
(() => {
  const meta = document.querySelector('meta[name="orbit-culture"]');
  const lang = meta && meta.content === "en" ? "en" : "ar";
  try {
    const prefs = JSON.parse(localStorage.getItem("orbit.student.v1") || "{}") || {};
    if (prefs.lang !== lang) { prefs.lang = lang; localStorage.setItem("orbit.student.v1", JSON.stringify(prefs)); }
    localStorage.setItem("orbitLanguage", lang);
    localStorage.setItem("language", lang);
  } catch { /* storage unavailable: pages fall back to the rendered lang attribute */ }
})();
