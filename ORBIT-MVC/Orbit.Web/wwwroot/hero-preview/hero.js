(() => {
  const english = new URLSearchParams(location.search).get("lang") === "en";
  const language = english ? "en" : "ar";
  if (english) {
    document.documentElement.lang = "en";
    document.documentElement.dir = "ltr";
    document.title = "ORBIT | One education platform";
    document.querySelectorAll("[data-en]").forEach(el => el.textContent = el.dataset.en);
    document.querySelectorAll("[data-label-en]").forEach(el => el.setAttribute("aria-label", el.dataset.labelEn));
    document.querySelectorAll("[data-alt-en]").forEach(el => el.alt = el.dataset.altEn);
    document.querySelector("#headline").replaceChildren(document.querySelector("#headline-en").content);
    const languageLink = document.querySelector(".pub-language");
    languageLink.lang = "ar";
    languageLink.href = "/hero-preview.html";
  }

  // Only the sample screens change language. Keep them in their original orientation.
  for (const image of document.querySelectorAll("[data-device]")) {
    image.src = "/public-site/assets/" + image.dataset.device + "-" + language + ".webp";
  }

  // Keep preview language changes local. Pass the selected language to ORBIT on exit.
  for (const link of document.querySelectorAll("a:not(.pub-language)")) {
    const destination = link.getAttribute("href");
    link.href = "/culture?culture=" + language + "&returnUrl=" + encodeURIComponent(destination);
  }

  // Let the foreground respond gently to a pointer, without a continuous render loop.
  const scene = document.querySelector(".scene");
  const devices = scene.querySelector(".products");
  const track = scene.querySelector(".near");
  const motion = matchMedia("(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)");

  function reset() {
    devices.style.translate = "";
    track.style.translate = "";
  }
  scene.addEventListener("pointermove", event => {
    if (!motion.matches) return;
    const box = scene.getBoundingClientRect();
    const x = (event.clientX - box.left) / box.width - .5;
    const y = (event.clientY - box.top) / box.height - .5;
    devices.style.translate = x * 12 + "px " + y * 10 + "px";
    track.style.translate = -x * 5 + "px " + -y * 4 + "px";
  });
  scene.addEventListener("pointerleave", reset);
  motion.addEventListener("change", reset);
})();
