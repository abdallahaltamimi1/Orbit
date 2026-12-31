/* OrbitPublicGuide: decides when the ORBIT robot speaks on a public page, where it stands and what it does there.
   The words come prepared from the server (PublicGuideResource). The robot itself is shared/orbit-ai-guide.
   Good manners are the most important part of this file:
     - it speaks first only once per page; whoever comes back finds the small face in the corner
     - it looks for the side of the window where it covers the least, and steps aside when it stands in front of something
     - it never opens by itself again after somebody made it small, and it stays away for 30 days after "hide"
     - it never takes the keyboard focus, and it becomes quiet as soon as somebody fills in a form */
(() => {
  "use strict";
  const root = document.getElementById("orbit-public-guide"), source = document.getElementById("orbit-public-guide-data");
  if (!root || !source || !window.OrbitAiGuide) return;

  const page = JSON.parse(source.textContent), ui = page.ui;
  const find = (selector) => root.querySelector(selector);
  const voice = find(".opg-voice"), text = find(".opg-text"), status = find(".opg-status"), replies = find(".opg-replies"), way = find(".opg-way");
  const robot = find(".opg-robot"), figure = find(".opg-figure"), chip = find(".opg-chip"), touch = find(".opg-touch");
  const small = matchMedia("(max-width: 640px), (max-height: 520px)"), low = matchMedia("(max-height: 520px)"), mouse = matchMedia("(hover: hover)"), still = matchMedia("(prefers-reduced-motion: reduce)");
  const FIELDS = "input, textarea, select", DAYS_AWAY = 30, DAY = 86_400_000;
  const HEIGHT = { full: 295, small: 150 }, WORD = 48;     // WORD: the time from one word to the next, in milliseconds
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  /* ---------- what it remembers, only in this browser ---------- */
  const KEY = "orbit.public-guide";
  const memory = (() => { try { return JSON.parse(localStorage.getItem(KEY)) ?? {}; } catch { return {}; } })();
  const remember = (changes) => { Object.assign(memory, changes); try { localStorage.setItem(KEY, JSON.stringify(memory)); } catch { /* without storage it only forgets */ } };
  const greetedBefore = Date.now() - (memory.greeted?.[page.page] ?? 0) < DAYS_AWAY * DAY;
  if (memory.awayUntil > Date.now()) return;

  let guide = null, open = false, turn = 0, closing = 0, touring = false;
  const told = new Set();                      // places it already talked about
  const homeSide = document.documentElement.dir === "rtl" ? "left" : "right";
  root.dataset.side = homeSide;

  /* ---------- where it stands ---------- */
  const other = (side) => (side === "left" ? "right" : "left");
  /** What lies under a part of the window: how much text, how many controls, and both together (a control counts more). */
  function covers({ left, top, right, bottom }) {
    let text = 0, controls = 0;
    for (let y = Math.max(4, top); y < Math.min(innerHeight, bottom); y += 26) for (let x = Math.max(4, left); x < Math.min(innerWidth, right); x += 26) {
      const element = document.elementsFromPoint(x, y).find((e) => !e.closest(".opg, .opg-light"));
      if (!element) continue;
      if (element.closest(`a, button, label, summary, video, form, ${FIELDS}`)) controls++;
      else if ([...element.childNodes].some((node) => node.nodeType === 3 && node.data.trim())) text++;
    }
    return { text, controls, all: text + controls * 3 };
  }
  const area = (side, width, height) => ({ top: innerHeight - height, bottom: innerHeight, left: side === "left" ? 0 : innerWidth - width, right: side === "left" ? width : innerWidth });
  const meets = (a, b) => Math.max(0, Math.min(a.right, b.right) - Math.max(a.left, b.left)) * Math.max(0, Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top));
  /** The better side for robot and words. "place" is what it talks about: that must stay free above all. */
  function bestSide(place) {
    if (small.matches) return homeSide;
    const now = root.dataset.side, cost = (side) => { const own = area(side, 590, 330); return Math.min(covers(own).all, covers(area(side, 362, 490)).all + 4) + (place ? meets(own, place.getBoundingClientRect()) / 260 : 0) + (side === now ? 0 : 6); };
    return cost(now) <= cost(other(now)) ? now : other(now);
  }
  /**
   * Finds a posture that covers no control: tall with the words beside it, tall with the words above it (in the margin of a wide window),
   * or small in the corner with the words close to it. Returns false when there is no room for words at all.
   */
  function takeRoom(tall = false) {
    const side = root.dataset.side, free = (width, height, most) => { const under = covers(area(side, width, height)); return !under.controls && under.text < most; };
    const stands = tall || small.matches || free(210, 275, 5), beside = stands && (tall || small.matches || free(590, 330, 20)), above = stands && !beside && free(362, 490, 8);
    root.toggleAttribute("data-above", above);
    root.toggleAttribute("data-aside", !beside && !above && !(stands && !free(470, 165, 99)));
    return beside || above || free(470, 165, 99);
  }
  /** It glides to the other side of the window and looks where it goes. */
  async function standOn(side) {
    if (side === root.dataset.side) return;
    const from = robot.getBoundingClientRect().left;
    root.dataset.side = side;
    if (robot.hidden || still.matches) return;
    const far = from - robot.getBoundingClientRect().left;
    guide?.play("idle"); guide?.lookAt(side);
    robot.style.setProperty("--lean", side === "left" ? "-5deg" : "5deg");
    await robot.animate([{ transform: `translateX(${far}px)` }, { transform: `translateX(${far * 0.5}px) rotate(var(--lean))`, offset: 0.45 }, { transform: "none" }], { duration: 950, easing: "cubic-bezier(.55, .05, .2, 1)" }).finished.catch(() => {});
  }
  /** The small face over a control: then it only looks in from the edge of the window. */
  function peek() { if (!chip.hidden) chip.toggleAttribute("data-peek", covers(area(root.dataset.side, 74, 70)).controls > 0); }
  /** Silent and in front of something? Then it becomes smaller. It comes back when somebody talks to it. */
  /** Would even the small robot stand on a button, a link or a field? */
  const inTheWay = () => covers(area(root.dataset.side, 156, 170)).controls > 0;
  function stepAside() {
    peek();
    if (!open || !voice.hidden || small.matches) return;
    if (covers(area(root.dataset.side, 210, 275)).all > 2) root.dataset.aside = "";
    if (inTheWay()) shrink();
  }

  /* ---------- the voice ---------- */
  /** Somebody is using the words now: the mouse is on them, or the keyboard is in them. (A finger leaves a "hover" behind, so that does not count.) */
  const inUse = () => (mouse.matches && voice.matches(":hover")) || !!voice.querySelector(":focus-visible");
  /**
   * Says something. The words appear one after the other, as fast as the robot speaks them.
   * gesture: what the body does meanwhile. parts: what it talks about. The light goes from one to the next, and the robot looks and points there.
   */
  async function say(words, { answers = [], parts = [], step = 0, steps = 0, gesture = "speaking" } = {}) {
    if (!open) return;
    const mine = ++turn, spoken = words.split(/\s+/);
    clearTimeout(closing);
    const hadFocus = voice.contains(document.activeElement);
    text.replaceChildren(...spoken.flatMap((word, i) => { const span = document.createElement("span"); span.textContent = word; span.style.setProperty("--n", i); return [span, " "]; }));
    status.textContent = words;                // read aloud as one sentence
    replies.style.setProperty("--after", `${Math.min(900, spoken.length * WORD)}ms`);
    replies.replaceChildren(...answers.map(reply));
    way.replaceChildren(...Array.from({ length: steps }, (_, i) => { const dot = document.createElement("i"); dot.toggleAttribute("data-now", i === step); dot.toggleAttribute("data-done", i < step); return dot; }));
    way.hidden = !steps;
    voice.hidden = true; void voice.offsetWidth; voice.hidden = false;    // the words begin again from the first one
    if (hadFocus) (replies.firstElementChild ?? touch).focus({ preventScroll: true });
    touch.setAttribute("aria-expanded", "true");
    // Long enough to read it twice. While the pointer or the focus is in the words, they stay. A tour waits for the visitor.
    const later = () => { closing = setTimeout(() => (inUse() || touring ? later() : quiet()), 6000 + words.length * 80); };
    later();

    const time = Math.max(1400, spoken.length * WORD + 700);
    if (!parts.length) { guide.play(gesture); guide.lookAt("visitor"); await wait(time); }
    else {
      for (const part of parts) { shine(part); guide.play("pointing", { target: part }); guide.lookAt(part); await wait(Math.max(900, time / parts.length)); if (mine !== turn) return; }
      if (parts.length > 1) shine(...parts);
      guide.lookAt("visitor"); await wait(1500);     // did you see it?
    }
    if (mine === turn && ["speaking", "pointing"].includes(guide.state)) { guide.play("idle"); guide.lookAt(touring ? "visitor" : null); }
  }
  function hush() {
    turn++; clearTimeout(closing);
    if (voice.contains(document.activeElement)) touch.focus({ preventScroll: true });
    voice.hidden = true; touring = false; shine(); root.removeAttribute("data-low");
    touch.setAttribute("aria-expanded", "false");
  }
  function quiet() {
    hush();
    if (small.matches) return void shrink();   // a phone has no room for somebody who only stands there
    guide?.play("idle"); guide?.lookAt(null); stepAside();
  }
  /** What the visitor can answer. An answer with an address is a real link. */
  function reply({ text: label, target, say: words, focus, run, soft }, number) {
    const link = target && !target.startsWith("#"), element = document.createElement(link ? "a" : "button");
    element.className = "opg-reply"; element.textContent = label; element.style.setProperty("--n", number); element.toggleAttribute("data-soft", !!soft);
    if (link) element.href = target;
    else { element.type = "button"; element.addEventListener("click", run ?? (() => visit({ at: target, text: words, focus }))); }
    return element;
  }

  /* ---------- the light on the page ---------- */
  let light = null;
  /** A fine line runs around a part of the page, and the rest becomes a little quieter. Without a part the light goes out. */
  function shine(...parts) {
    if (!parts.length) { light?.removeAttribute("data-on"); return; }
    if (!light) { light = document.createElement("div"); light.className = "opg-light"; light.setAttribute("aria-hidden", "true"); light.innerHTML = '<svg><rect pathLength="100"/><rect pathLength="100"/></svg>'; document.body.append(light); }
    const boxes = parts.map((part) => part.getBoundingClientRect()), AIR = parts[0].getBoundingClientRect().width > innerWidth - 60 ? 4 : 10, base = light.offsetParent?.getBoundingClientRect() ?? { left: -scrollX, top: -scrollY };
    const left = Math.min(...boxes.map((b) => b.left)) - AIR, top = Math.min(...boxes.map((b) => b.top)) - AIR, right = Math.max(...boxes.map((b) => b.right)) + AIR, bottom = Math.max(...boxes.map((b) => b.bottom)) + AIR;
    const first = !light.hasAttribute("data-on");
    if (first) light.style.transition = "none";      // it appears at the place, and does not fly in from the last one
    Object.assign(light.style, { left: `${left - base.left}px`, top: `${top - base.top}px`, width: `${right - left}px`, height: `${bottom - top}px` });
    light.style.setProperty("--round", `${(parseFloat(getComputedStyle(parts[0]).borderTopLeftRadius) || 12) + AIR * 0.7}px`);
    if (first) { void light.offsetWidth; light.style.transition = ""; }
    light.setAttribute("data-on", "");
  }
  addEventListener("resize", () => shine());

  /* ---------- places on the page ---------- */
  async function bringIntoView(place) {
    // The words stand in the lower part of the window, so the place goes above them. Is it too tall for that, the words go down.
    const box = place.getBoundingClientRect(), HEADER = small.matches ? 76 : 86, free = innerHeight - (small.matches ? 300 : 290), tall = !small.matches && box.height > free - HEADER;
    root.toggleAttribute("data-low", tall);
    const top = tall ? Math.min(HEADER, Math.max(innerHeight - 176 - box.height, 24)) : Math.max(HEADER, (HEADER + free - box.height) / 2);
    const goal = Math.max(0, Math.min(scrollY + box.top - top, document.documentElement.scrollHeight - innerHeight));
    if (Math.abs(goal - scrollY) < 8) return;
    const arrived = new Promise((resolve) => addEventListener("scrollend", resolve, { once: true }));
    scrollTo({ top: goal, behavior: still.matches ? "auto" : "smooth" });
    await Promise.race([arrived, wait(1100)]);
  }
  const partsOf = (stop) => { const place = document.querySelector(stop.at), parts = place && stop.focus ? [...document.querySelectorAll(stop.focus)].filter((p) => p.getClientRects().length).slice(0, 4) : []; return parts.length ? parts : place ? [place] : []; };
  /** Goes to a place, stands beside it and explains it. A field gets the focus instead, because the visitor asked for exactly that. */
  async function visit(stop, more = {}) {
    const wasTouring = touring, parts = partsOf(stop);
    if (!parts.length) return;
    told.add(stop.at);
    if (parts[0].matches(FIELDS)) { hush(); await bringIntoView(parts[0]); return parts[0].focus({ preventScroll: true }); }
    voice.classList.add("opg-going"); shine();
    const mine = ++turn, region = small.matches ? parts[0] : document.querySelector(stop.at);
    guide.lookAt(region.getBoundingClientRect().top > innerHeight / 2 ? "down" : region);
    await bringIntoView(parts.length > 1 && small.matches ? parts[0] : parts.length > 1 ? parts[0].parentElement : parts[0]);
    if (mine === turn) { voice.hidden = true; await standOn(bestSide(parts.length > 1 ? parts[0].parentElement : parts[0])); }
    voice.classList.remove("opg-going");
    takeRoom(true);
    if (mine !== turn || !open) return;
    touring = wasTouring;
    await say(stop.text, { parts: small.matches ? parts.slice(0, 1) : parts, ...more });
  }

  const stops = () => page.tips.filter((tip) => document.querySelector(tip.at));
  /** The tour: the visitor decides when it goes on. */
  async function tour(number) {
    const list = stops(), stop = list[number];
    touring = true;
    if (!stop) {
      touring = false; shine();
      return void say(ui.Finish, { gesture: "celebrate", answers: [{ text: ui.SignUp, target: "/account/register" }, { text: ui.Later, soft: true, run: quiet }] });
    }
    await visit(stop, { step: number, steps: list.length, answers: [{ text: number + 1 < list.length ? ui.Next : ui.Last, run: () => tour(number + 1) }, { text: ui.Stop, soft: true, run: quiet }] });
  }

  /** When somebody reads a part of the page for a moment, the guide points at it, and says one sentence if there is room. */
  function watchPlaces() {
    const timers = new Map();
    const observer = new IntersectionObserver((entries) => entries.forEach(({ target, isIntersecting }) => {
      clearTimeout(timers.get(target));
      if (!isIntersecting) return;
      timers.set(target, setTimeout(() => {
        const stop = stops().find((s) => document.querySelector(s.at) === target);
        if (!stop || !open || touring || !voice.hidden || told.has(stop.at) || small.matches) return;
        told.add(stop.at);
        const part = partsOf(stop)[0];
        if (takeRoom()) return void say(stop.text, { parts: [part] });
        const mine = ++turn; guide.play("pointing", { target: part }); guide.lookAt(part);
        setTimeout(() => { if (mine === turn) { guide.play("idle"); guide.lookAt(null); } }, 2200);
      }, 1300));
    }), { rootMargin: "-30% 0px -45%" });
    stops().forEach((stop) => observer.observe(document.querySelector(stop.at)));
  }

  /* ---------- coming, growing small, going ---------- */
  const answers = () => [...(stops().length > 1 ? [{ text: ui.Tour, run: () => tour(0) }] : []), ...page.actions].slice(0, 3);
  const hello = () => { const hour = new Date().getHours(); return hour < 5 ? ui.Hello : hour < 12 ? ui.Morning : hour < 17 ? ui.Hello : ui.Evening; };
  const introduce = (again) => say(again ? ui.Again : page.greeting.replace("{hello}", hello()), { answers: answers() });

  async function appear(first, again) {
    open = true;
    root.dataset.side = bestSide();
    root.hidden = false; chip.hidden = true; robot.hidden = false;
    const room = takeRoom() || again;         // called by the visitor it always answers
    if (!room && first && !small.matches && inTheWay()) { open = false; robot.hidden = true; chip.hidden = false; peek(); return; }   // it waits as the small face from the beginning
    if (!guide) {
      guide = OrbitAiGuide.mount(figure, { size: small.matches ? HEIGHT.small : HEIGHT.full, messagePlace: "none", enter: true });
      await new Promise((resolve) => figure.addEventListener("orbit-ai-guide:complete", resolve, { once: true }));
    } else await guide.show();
    if (!open) return;
    guide.lookAt("visitor");
    if (first) await guide.play("wave");        // first the hand, then the words, as people do it
    if (open && voice.hidden && room) introduce(again);
    else { guide.lookAt(null); stepAside(); }
  }
  async function shrink() {
    if (!open) return;
    open = false;
    hush();
    guide?.play("idle");
    await guide?.hide();
    if (!open) { robot.hidden = true; chip.hidden = false; delete root.dataset.aside; peek(); }
  }

  root.addEventListener("click", async (event) => {
    const task = event.target.closest("[data-guide]")?.dataset.guide;
    if (task === "open") { remember({ minimized: false }); appear(false, !!memory.greeted?.[page.page]); touch.focus({ preventScroll: true }); }
    if (task === "talk") { if (voice.hidden) { await standOn(bestSide()); takeRoom(); introduce(true); } else quiet(); }
    if (task === "minimize") { remember({ minimized: true }); await shrink(); if (root.contains(document.activeElement) || document.activeElement === document.body) chip.focus({ preventScroll: true }); }
    if (task === "dismiss") { remember({ awayUntil: Date.now() + DAYS_AWAY * DAY }); await shrink(); guide?.destroy(); light?.remove(); root.remove(); }
  });
  document.addEventListener("keydown", (event) => {
    if (event.key !== "Escape" || voice.hidden || !(touring || root.contains(event.target))) return;
    event.stopPropagation(); quiet(); (open ? touch : chip).focus({ preventScroll: true });
  });
  small.addEventListener("change", () => guide?.setSize(small.matches ? HEIGHT.small : HEIGHT.full));

  /* ---------- small signs of attention ---------- */
  let seen = 0;
  if (mouse.matches) document.addEventListener("pointermove", ({ clientX: x, clientY: y, timeStamp }) => {
    if (!open || !voice.hidden || guide?.state !== "idle" || timeStamp - seen < 140) return;
    seen = timeStamp;
    const box = robot.getBoundingClientRect(), far = Math.hypot(x - box.left - box.width / 2, y - box.top - box.height / 3);
    guide.lookAt(far < 90 ? "visitor" : far < 620 ? { x, y } : null);
  }, { passive: true });
  touch.addEventListener("pointerenter", () => { if (mouse.matches && voice.hidden && guide?.state === "idle") { guide.play("listening"); guide.lookAt("visitor"); } });
  touch.addEventListener("pointerleave", () => { if (voice.hidden && guide?.state === "listening") { guide.play("idle"); guide.lookAt(null); } });

  let scrolled = 0;
  addEventListener("scroll", () => {
    clearTimeout(scrolled);
    scrolled = setTimeout(() => {
      if (!open) return void peek();
      if (touring) return;
      // Somebody reads on: words that now lie on something else go away
      if (!voice.hidden && !inUse() && covers(voice.getBoundingClientRect()).all > 14) quiet(); else stepAside();
    }, 260);
  }, { passive: true });

  // Somebody does something else on the page: the words were only an offer
  document.addEventListener("pointerdown", ({ target }) => { if (open && !voice.hidden && !root.contains(target)) quiet(); });

  /* ---------- forms: attention instead of words ---------- */
  document.addEventListener("focusin", ({ target }) => {
    if (root.contains(target) || !target.matches?.(FIELDS)) return;
    root.toggleAttribute("data-yield", meets(root.getBoundingClientRect(), target.getBoundingClientRect()) > 0);
    if (!open) return;
    if (small.matches) return void shrink();   // the screen keyboard needs the room
    hush(); stepAside();
    guide?.play("listening"); guide?.lookAt(target);
  });
  document.addEventListener("focusout", ({ target, relatedTarget }) => {
    if (!target.matches?.(FIELDS) || relatedTarget?.matches?.(FIELDS)) return;
    root.removeAttribute("data-yield");
    if (!open) return;
    guide?.lookAt(null);
    if (guide?.state === "listening") guide.play("idle");
  });
  function watchContactForm() {
    const form = document.getElementById("contact-form"), result = document.getElementById("contact-status");
    if (!form || !result) return;
    new MutationObserver(() => { if (open && form.getAttribute("aria-busy") === "true") guide?.play("thinking"); }).observe(form, { attributeFilter: ["aria-busy"] });
    new MutationObserver(() => {
      if (!open || !result.dataset.state) return;
      const sent = result.dataset.state === "success";
      guide.play("idle");
      say(sent ? ui.Sent : ui.NotSent, { gesture: sent ? "success" : "speaking" });
    }).observe(result, { attributeFilter: ["data-state"] });
  }

  /* ---------- the beginning: the page first, the guide afterwards ---------- */
  async function begin() {
    await wait(900);
    watchPlaces(); watchContactForm();
    // A phone with a form on it: the form is more important than a greeting
    const busy = small.matches && covers({ left: 0, right: innerWidth, top: innerHeight - 290, bottom: innerHeight }).controls > 3;
    if (memory.minimized || greetedBefore || low.matches || busy) { root.hidden = false; robot.hidden = true; chip.hidden = false; return void peek(); }
    remember({ greeted: { ...memory.greeted, [page.page]: Date.now() } });
    appear(true);
  }
  if (document.readyState === "complete") begin(); else addEventListener("load", begin, { once: true });
})();
