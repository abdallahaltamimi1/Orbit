(() => {
  const form = document.querySelector("[data-security-link]");
  if (!form || !location.hash) return;
  const values = new URLSearchParams(location.hash.slice(1));
  form.elements.Id.value = values.get("id") || "";
  form.elements.Token.value = values.get("token") || "";
  history.replaceState(null, "", location.pathname + location.search);
})();

