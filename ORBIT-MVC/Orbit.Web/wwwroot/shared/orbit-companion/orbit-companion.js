// The reading companion on the assistant's launcher: the official robot reads on a small beach.
// It plays finished clips and shows small fixed sentences. The sea is a film of its own that goes on whatever the robot does.
// It is a layer on top. It only READS the chat's state (data-state, data-role); opening, closing and everything else in the chat
// belong to ai-chatbot.js. Without this file, or without video, the launcher works the same and shows a still picture.
(() => {
  "use strict";
  const chat = document.getElementById("orbit-chat"), launcher = document.getElementById("oc-launcher"), figure = launcher?.querySelector(".orc-robot"), sea = launcher?.querySelector(".orc-sea"), lines = window.OrbitCompanionLines;
  if (!figure || !sea || !lines) return;
  const desktop = matchMedia("(min-width: 900px)"), still = matchMedia("(prefers-reduced-motion: reduce)"), PLACE = "/shared/orbit-companion/assets/";
  const LOOKS_AT = 0.7;                                     // the second of "up" from which it is a loop (RISE in source/scene.js)
  const closed = () => chat.dataset.state === "closed", picture = figure.querySelector("img"), clips = {};
  let wanted = "reading", hovered = false, waves = null;

  /* ---------- its place: never on top of the page's content ---------- */
  const page = document.querySelector("body > :is(main, #orbit-page, .sa-page)") ?? document.querySelector("main"), WIDTH = 264, SMALLEST = 0.6, EDGE = 14;       // EDGE: from the window and from the content
  let fitted = "";
  /** As large as the free strip beside the content allows. Where even the smallest size does not fit, the content leaves it room. */
  function fit() {
    if (!page) return;
    const room = () => { const box = page.getBoundingClientRect(), wide = document.documentElement.clientWidth, style = getComputedStyle(page); return style.direction === "rtl" ? box.left + parseFloat(style.paddingLeft) : wide - box.right + parseFloat(style.paddingRight); };
    const box = page.getBoundingClientRect(), now = [document.documentElement.clientWidth, box.left, box.right].map(Math.round).join();
    if (now === fitted) return;
    page.style.removeProperty("padding-inline-end");
    if (desktop.matches) {
      const free = room() - EDGE, missing = WIDTH * SMALLEST - free;
      if (missing > 0) page.style.setProperty("padding-inline-end", `${Math.ceil(parseFloat(getComputedStyle(page).paddingInlineEnd) + missing)}px`, "important");
      chat.style.setProperty("--orc", Math.min(1, Math.max(SMALLEST, free / WIDTH)).toFixed(3));
    }
    const after = page.getBoundingClientRect(); fitted = [document.documentElement.clientWidth, after.left, after.right].map(Math.round).join();
  }
  fit(); addEventListener("resize", fit); if (page) new ResizeObserver(fit).observe(page, { box: "border-box" });

  /* ---------- the robot ---------- */
  const show = (part) => { for (const other of part.parentNode.children) other.toggleAttribute("data-on", other === part); };
  function play(name) {
    wanted = name; waves?.play().then(() => show(waves), () => {});
    if (still.matches || !clips.reading) {
      const file = PLACE + (name === "up" ? "looking" : "reading") + ".webp";
      if (!picture.src.endsWith(file)) picture.src = file;
      show(sea.querySelector("img")); return show(picture);
    }
    const clip = clips[name];
    clip.currentTime = 0;
    clip.play().then(() => {
      if (wanted !== name) return clip.pause();
      show(clip);
      setTimeout(() => { for (const other of Object.values(clips)) if (other !== clips[wanted]) other.pause(); }, 200);
    }, () => { /* the browser does not play now: the picture before stays */ });
  }
  const rest = () => { wanted = ""; waves?.pause(); Object.values(clips).forEach((clip) => clip.pause()); };

  /** A browser that knows no transparent video would show a black box. Then the still picture is better. */
  function transparent(clip) {
    const paper = document.createElement("canvas"); paper.width = paper.height = 8;
    const pen = paper.getContext("2d"); pen.drawImage(clip, 0, 0, 8, 8);
    return pen.getImageData(0, 0, 1, 1).data[3] < 40;
  }
  const film = (name, loop) => { const clip = document.createElement("video"); Object.assign(clip, { muted: true, playsInline: true, preload: "auto", loop, disablePictureInPicture: true, tabIndex: -1, src: `${PLACE}${name}.webm` }); return clip; };
  function load() {
    if (clips.reading || still.matches || !desktop.matches) return;
    const made = {};
    for (const name of ["reading", "down", "up"]) {
      figure.append(made[name] = film(name, name === "reading"));
    }
    made.up.addEventListener("ended", () => { if (wanted === "up") { made.up.currentTime = LOOKS_AT; made.up.play().catch(() => {}); } });
    made.down.addEventListener("ended", () => { if (wanted === "down") play("reading"); });
    made.reading.addEventListener("loadeddata", () => {
      if (!transparent(made.reading)) return Object.values(made).forEach((clip) => clip.remove());
      Object.assign(clips, made); sea.append(waves = film("beach", true));
      if (closed()) play(hovered ? "up" : "reading");
    }, { once: true });
  }

  /* ---------- what it says ---------- */
  const english = document.documentElement.lang.startsWith("en"), bubble = document.createElement("span"), KEY = "orbit.companion";
  const FIRST = 7000, SHOWN = 6500, PAUSE = 55000, MORE = 35000;
  bubble.className = "orc-say"; bubble.setAttribute("aria-hidden", "true"); chat.append(bubble);
  const say = (line) => { if (line) bubble.textContent = english ? line.en : line.ar; bubble.toggleAttribute("data-on", !!line); };
  const memory = { read() { try { return JSON.parse(sessionStorage.getItem(KEY)) ?? {}; } catch { return {}; } }, write(value) { try { sessionStorage.setItem(KEY, JSON.stringify(value)); } catch { /* private window */ } } };
  const role = chat.dataset.role, here = lines.pages.filter((page) => page.path.test(location.pathname) && (!page.roles || page.roles.includes(role))).flatMap((page) => page.lines);
  const all = [...here, ...(lines.roles[role] ?? []), ...lines.all];
  /** Not while the person writes, reads a dialog, or uses the chat. */
  const mayTalk = () => closed() && !hovered && desktop.matches && !document.hidden && !document.querySelector("dialog[open]") && !document.activeElement?.matches("input, textarea, select, [contenteditable]");
  let timer = 0;
  function talk() {
    clearTimeout(timer);
    const { last = 0, said = [] } = memory.read(), left = last + PAUSE + Math.random() * MORE - Date.now();
    timer = setTimeout(() => {
      if (!mayTalk()) return talk();
      let fresh = all.filter((line) => !said.includes(line.en));
      if (!fresh.length) fresh = all.filter((line) => line.en !== said.at(-1));
      const line = fresh.find((one) => here.includes(one)) ?? fresh[Math.floor(Math.random() * fresh.length)];
      memory.write({ last: Date.now(), said: (fresh.length === all.length ? [] : said).concat(line.en).slice(-all.length) });
      say(line); play("up");                                // it looks up from the book while it speaks
      timer = setTimeout(() => { if (!hovered) { say(null); if (closed() && wanted === "up") play("down"); } talk(); }, SHOWN);
    }, Math.max(FIRST, left));
  }

  /* ---------- when ---------- */
  let since = 0;                                            // when the chat closes under a resting mouse, the robot reads on until the mouse moves
  const look = () => { if (hovered || !closed() || performance.now() - since < 700) return; hovered = true; if (wanted !== "up") play("up"); say(lines.hover); };
  const read = () => { if (!hovered) return; hovered = false; say(null); if (closed()) play("down"); };
  launcher.addEventListener("pointermove", look);
  launcher.addEventListener("pointerleave", read);
  new MutationObserver(() => {
    hovered = false; since = performance.now(); say(null);
    if (closed()) play("down"); else rest();
  }).observe(chat, { attributes: true, attributeFilter: ["data-state"] });
  document.addEventListener("visibilitychange", () => { if (document.hidden) rest(); else if (closed()) play("reading"); });
  still.addEventListener("change", () => { rest(); load(); play("reading"); });
  desktop.addEventListener("change", () => { load(); if (!desktop.matches) rest(); else if (closed()) play("reading"); });

  const start = () => { load(); if (!lines.quiet.test(location.pathname)) talk(); };
  if (document.readyState === "complete") start(); else addEventListener("load", start, { once: true });
})();
