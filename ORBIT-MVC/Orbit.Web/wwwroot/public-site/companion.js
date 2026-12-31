// The page companion: the ORBIT robot says one short thing about the page that is open, then goes away.
// The words come from the resource files through assistant.js. Nothing is sent to a server and no AI model is used.
//
// It must never cover anything, so it looks for room first:
//   float   an empty place of the window that is large enough for the robot and its bubble
//   strip   no empty place: a strip unfolds at the top of the page and moves the content down
//   wait    neither: it tries again after the visitor has scrolled
(() => {
  "use strict";

  // What the robot does on each page. "object" is an instrument it can hold (shared/orbit-ai-guide, README section 5b).
  // "face" is for the registration pages: a large ORBIT robot already stands there, so a second one would be too much.
  const SCENES = {
    home: { gesture: "welcome" },
    about: { gesture: "welcome", object: "school" },
    features: { gesture: "pointing", object: "gears" },
    pricing: { gesture: "thinking", object: "counter" },
    contact: { gesture: "wave", rest: "listening" },
    register: { face: true },
    school: { face: true },
    login: { gesture: "wave" },
    jobs: { gesture: "pointing", object: "board" },
    vacancy: { gesture: "thinking", object: "board" },
    lessons: { gesture: "success", object: "book" },
    lab: { gesture: "celebrate", object: "cradle" },
    labs: { gesture: "pointing", object: "prism" }
  };
  // From roomy to compact. The first size that fits is used.
  const SIZES = ["full", "compact"];
  const ROBOT_HEIGHT = { full: 124, compact: 84 };
  const EDGE = 14, GAP = 8, STEP = 12;

  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
  const letters = text => window.Intl?.Segmenter
    ? Array.from(new Intl.Segmenter(document.documentElement.lang).segment(text), part => part.segment)
    : Array.from(text);
  // Time to read after the last letter: a slow reader needs a little under half a second for a word.
  const readingTime = text => Math.min(15000, Math.max(8000, 3000 + text.split(/\s+/).length * 450));

  /* ---------- where is room? ---------- */
  /** An older browser cannot answer this. Then everything counts as visible, which only makes the companion more careful. */
  const visible = element => element.checkVisibility?.({ visibilityProperty: true }) ?? true;
  /** Every text, control and picture in the window, as rectangles. Sections that are about to fade in count as well. */
  function occupied(own) {
    const boxes = [];
    const add = box => {
      if (box.width > 2 && box.height > 2 && box.bottom > 0 && box.top < innerHeight && box.right > 0 && box.left < innerWidth) boxes.push(box);
    };
    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    const range = document.createRange();
    for (let node = texts.nextNode(); node; node = texts.nextNode()) {
      const parent = node.parentElement;
      if (!node.data.trim() || own.contains(parent) || parent.closest("script,style,noscript,template,.pa") || !visible(parent)) continue;
      if (parent.offsetWidth === 1) continue; // Text for screen readers only.
      range.selectNodeContents(node);
      for (const box of range.getClientRects()) add(box);
    }
    for (const element of document.querySelectorAll("a,button,input,select,textarea,summary,video,iframe,canvas,img,svg,[role=button]")) {
      if (own.contains(element) || element.closest(".pa") || !visible(element)) continue;
      const box = element.getBoundingClientRect();
      // A decorative picture behind a whole section is a background, not content.
      const background = element.matches("img,svg,canvas") && box.width * box.height > innerWidth * innerHeight * .45 &&
        (!element.getAttribute("alt") || element.closest("[aria-hidden=true]"));
      if (!background) add(box);
    }
    return boxes;
  }
  const clear = (left, top, width, height, boxes) => !boxes.some(box =>
    box.left < left + width + GAP && box.right > left - GAP && box.top < top + height + GAP && box.bottom > top - GAP);

  /** The bottom of a navbar that stays on the screen. Nothing may go above this line. */
  function headerBottom() {
    const nav = document.querySelector(".pub-nav");
    return nav ? Math.max(0, nav.getBoundingClientRect().bottom) : 0;
  }
  /** The corner of the round button first, then higher on that side, then the other side. */
  function findPlace(width, height, boxes) {
    const end = document.documentElement.dir === "rtl" ? "left" : "right";
    for (const side of [end, end === "right" ? "left" : "right"]) {
      const left = side === "right" ? document.documentElement.clientWidth - width - EDGE : EDGE;
      for (let top = innerHeight - height - EDGE; top >= headerBottom() + GAP; top -= STEP) {
        if (clear(left, top, width, height, boxes)) return { side, left, top };
      }
    }
    return null;
  }

  /** more() opens the guide. changed() tells it that the page has moved, so the round button can make room again. */
  function create({ launcher, reduced, more, changed }) {
    const root = document.querySelector("[data-companion]");
    if (!root) return null;
    const find = name => root.querySelector(".pc-" + name);
    const card = find("card"), bubble = find("bubble"), figure = find("figure"), robot = find("robot");
    const lead = find("lead"), line = find("text"), spoken = find("spoken");
    const home = document.createComment("companion"); // The strip leaves this place for a while and comes back.
    root.before(home);

    let job = null;        // { page, lead, text, shown, left, typed }
    let mode = "";         // "", "float" or "strip"
    let blocked = false;   // a menu, a dialog or a playing video
    let guide = null, robotSize = "", clock = 0, retry = 0, checked = 0;

    /* ---------- the robot ---------- */
    async function wakeRobot(size) {
      const scene = SCENES[job.page] || {};
      robot.style.setProperty("--pc-robot", ROBOT_HEIGHT[size] + "px");
      const wide = size === "full" && Boolean(scene.object);
      robot.classList.toggle("is-wide", wide);
      if (guide || figure.firstChild) return;
      if (scene.face || !window.OrbitAiGuide) {
        const face = new Image(62, 62);
        face.src = "/shared/orbit-ai-guide/assets/stills/face.webp";
        face.alt = "";
        figure.append(face);
        return;
      }
      const toText = card.dataset.side === "right" ? "left" : "right";
      const mine = guide = window.OrbitAiGuide.mount(figure, {
        size: ROBOT_HEIGHT[size], stage: wide ? "wide" : "portrait", side: toText, enter: !reduced.matches, messagePlace: "none"
      });
      // The picture of the gesture is fetched early, so the robot never disappears while it changes its pose.
      const gesture = scene.gesture || "wave";
      new Image().src = `/shared/orbit-ai-guide/assets/stills/${gesture}.webp?v=${window.OrbitAiGuide.version}`;
      if (wide) mine.present(scene.object);
      mine.lookAt("visitor");
      await wait(reduced.matches ? 0 : 1100);
      if (mine !== guide) return;
      // First the gesture of this page, then calm attention.
      if (window.OrbitAiGuide.durations[gesture]) await mine.play(gesture);
      else {
        mine.play(gesture, { target: gesture === "pointing" ? toText : undefined });
        await wait(2400);
      }
      if (mine !== guide) return;
      mine.lookAt("visitor");
      mine.play(scene.rest || (job?.typed ? "idle" : "speaking"));
    }
    function sleepRobot() {
      guide?.destroy(); // Gives the graphics memory back.
      guide = null;
      figure.replaceChildren();
    }

    /* ---------- the words ---------- */
    /** The whole text takes its place at once, so the bubble never grows. Only the part that was "typed" is visible. */
    function write(count, parts) {
      const rest = document.createElement("span");
      rest.className = "pc-untyped";
      rest.textContent = parts.slice(count).join("");
      line.replaceChildren(parts.slice(0, count).join(""), rest);
    }
    function type() {
      const current = job, parts = letters(current.text);
      if (reduced.matches || current.typed) {
        current.typed = true;
        return write(parts.length, parts);
      }
      const duration = Math.min(2800, parts.length * 28), started = performance.now() + 350;
      write(0, parts);
      requestAnimationFrame(function next(now) {
        if (job !== current || !mode) return;
        const count = Math.floor(Math.max(0, now - started) / duration * parts.length);
        write(count, parts);
        if (count < parts.length) return requestAnimationFrame(next);
        current.typed = true;
        if (guide?.state === "speaking") guide.play("idle");
      });
    }

    /* ---------- coming and going ---------- */
    function begin(newMode) {
      mode = newMode;
      root.dataset.mode = mode;
      launcher.classList.add("is-away"); // "Show me more" opens the same guide meanwhile.
      if (job.shown) {
        // Said once for screen readers, in one piece and without moving the focus.
        spoken.textContent = [job.lead, job.text].filter(Boolean).join(" ");
        job.shown();
        job.shown = null;
      }
      type();
      clearInterval(clock);
      clock = setInterval(tick, 250);
    }
    /** Counts only the time in which the message can really be read. Somebody who points at it or uses it is not hurried. */
    function tick() {
      if (!root.isConnected) return close();
      if (mode === "strip" && root.getBoundingClientRect().bottom < headerBottom()) return close();
      // The page can also move by itself, for example when a list arrives.
      if (mode === "float" && performance.now() - checked > 700) moved();
      if (!mode) return;
      if (!job.typed || document.hidden || card.matches(":hover, :focus-within")) return;
      job.left -= 250;
      if (job.left <= 0) close();
    }

    function tryFloat(boxes) {
      for (const size of SIZES) {
        card.dataset.size = size;
        root.dataset.mode = "float";
        robot.style.setProperty("--pc-robot", ROBOT_HEIGHT[size] + "px");
        robot.classList.toggle("is-wide", size === "full" && Boolean(SCENES[job.page]?.object));
        card.hidden = false;
        const place = findPlace(card.offsetWidth, card.offsetHeight, boxes);
        if (!place) { card.hidden = true; continue; }
        card.dataset.side = place.side;
        card.style.left = place.left + "px";
        card.style.top = place.top + "px";
        callRobot(size);
        begin("float");
        enter(place);
        return true;
      }
      return false;
    }
    function callRobot(size) {
      if (robotSize !== size) sleepRobot();
      robotSize = size;
      wakeRobot(size);
    }
    /** From the round button to its place, on a small curve like an orbit. */
    function enter(place) {
      if (reduced.matches) return;
      const from = launcher.getBoundingClientRect(), to = robot.getBoundingClientRect();
      const x = from.width ? from.left - to.left : 0, y = from.width ? from.top - to.top : 30;
      robot.animate([
        { transform: `translate(${x}px, ${y}px) scale(.35)`, opacity: 0 },
        { transform: `translate(${x * .35}px, ${y * .35 - 22}px) scale(.85)`, opacity: 1, offset: .6 },
        { transform: "none", opacity: 1 }
      ], { duration: 620, easing: "cubic-bezier(.2, .7, .2, 1)" });
      openBubble(place.side);
    }
    function openBubble(side) {
      bubble.style.transformOrigin = side === "right" ? "100% 75%" : "0% 75%";
      bubble.animate([
        { transform: "translateY(8px) scale(.9)", opacity: 0 },
        { transform: "none", opacity: 1 }
      ], { duration: 360, delay: 240, easing: "cubic-bezier(.2, .8, .3, 1.15)", fill: "backwards" });
    }

    /** The element after which a strip can unfold now, or null. "top" means the very beginning of the page. */
    function stripPlace() {
      // The homepage begins with its opening scene. There the strip unfolds below the scene, while that edge is in the window.
      const scene = job.page === "home" && document.getElementById("hero");
      if (scene) {
        const edge = scene.getBoundingClientRect().bottom;
        return edge > headerBottom() && edge < innerHeight - 100 ? scene : null;
      }
      if (scrollY > 8) return null;
      const page = document.getElementById("orbit-page") || document.body;
      return document.querySelector(".pub-nav") ||
        [...page.querySelectorAll("header")].find(item => visible(item) && item.getBoundingClientRect().top <= 8 && item.offsetHeight < 130) || "top";
    }
    /** The strip takes its own room and moves the rest of the page down, so nothing lies under it. */
    function tryStrip() {
      const before = stripPlace();
      if (!before) return false;
      if (before === "top") document.body.prepend(root); else before.after(root);
      root.dataset.mode = "strip";
      card.dataset.size = "compact";
      card.dataset.side = document.documentElement.dir === "rtl" ? "right" : "left";
      card.style.left = card.style.top = "";
      card.hidden = false;
      // A fixed navbar takes no room in the page. The strip moves below it and gives that distance back underneath.
      root.style.margin = "";
      const lift = Math.max(0, headerBottom() - root.getBoundingClientRect().top);
      root.style.marginBlock = `${lift}px ${-lift}px`;
      callRobot("compact");
      begin("strip");
      if (!reduced.matches) {
        root.animate([{ height: 0 }, { height: root.offsetHeight + "px" }], { duration: 420, easing: "cubic-bezier(.2, .7, .2, 1)" }).finished.then(changed, () => {});
        openBubble(card.dataset.side);
      } else changed();
      return true;
    }

    /** Looks for room now. Without room the page stays as it is and the next scroll tries again. */
    function place() {
      if (!job || mode || blocked || document.hidden) return;
      if (!tryFloat(occupied(root))) tryStrip();
      if (!mode) card.hidden = true;
    }
    function planPlace(delay) {
      clearTimeout(retry);
      retry = setTimeout(place, delay);
    }
    /** Out of the way at once: something moved below it, or a menu opened. The message comes back if it was not read yet. */
    function stepAside() {
      mode = "";
      clearInterval(clock);
      card.hidden = true;
      launcher.classList.remove("is-away");
      planPlace(450);
    }

    function close() {
      clearTimeout(retry);
      if (!job) return;
      const last = mode;
      const typed = job.typed;
      job = null;
      mode = "";
      clearInterval(clock);
      spoken.textContent = "";
      const finish = () => {
        if (job) return;
        card.hidden = true;
        sleepRobot();
        if (last === "strip") foldAway();
        delete root.dataset.mode;
      };
      launcher.classList.remove("is-away");
      if (!last || reduced.matches || !root.isConnected) return finish();
      if (last === "float") {
        const from = robot.getBoundingClientRect(), to = launcher.getBoundingClientRect();
        if (typed) guide?.play("wave");
        bubble.animate([{ opacity: 1 }, { opacity: 0, transform: "scale(.94)" }], { duration: 200, fill: "forwards" });
        robot.animate([{ transform: "none", opacity: 1 }, { transform: `translate(${to.left - from.left}px, ${to.top - from.top}px) scale(.35)`, opacity: 0 }],
          { duration: 420, easing: "cubic-bezier(.5, 0, .8, .4)", fill: "forwards" });
        wait(420).then(() => { finish(); for (const part of [bubble, robot]) part.getAnimations().forEach(item => item.cancel()); });
      } else if (root.getBoundingClientRect().bottom <= headerBottom()) finish();
      else root.animate([{ height: root.offsetHeight + "px" }, { height: 0 }], { duration: 320, easing: "ease-in-out" }).finished.then(finish, finish);
    }
    /** Takes the strip out of the page. When it is above the window, the text that is being read must not jump. */
    function foldAway() {
      const box = root.getBoundingClientRect();
      const page = document.documentElement, height = page.scrollHeight, above = box.bottom <= headerBottom();
      page.style.overflowAnchor = "none";
      root.style.margin = "";
      if (home.isConnected) home.after(root); else document.body.append(root);
      if (above) window.scrollBy({ top: page.scrollHeight - height, behavior: "instant" });
      requestAnimationFrame(() => { page.style.overflowAnchor = ""; changed(); });
    }

    /* ---------- the visitor ---------- */
    find("close").addEventListener("click", () => {
      close();
      launcher.focus({ preventScroll: true });
    });
    find("more").addEventListener("click", () => {
      close();
      more();
    });
    root.addEventListener("keydown", event => {
      if (event.key !== "Escape") return;
      close();
      launcher.focus({ preventScroll: true });
    });
    function moved() {
      if (!job) return;
      if (mode === "float" && performance.now() - checked > 100) {
        checked = performance.now();
        const box = card.getBoundingClientRect();
        if (box.bottom > innerHeight || box.right > innerWidth || !clear(box.left, box.top, box.width, box.height, occupied(root))) stepAside();
      }
      if (!mode) planPlace(450);
    }
    addEventListener("scroll", moved, { passive: true });
    addEventListener("scrollend", () => { checked = 0; moved(); });
    addEventListener("resize", () => { checked = 0; moved(); });
    document.addEventListener("visibilitychange", () => { if (!document.hidden) planPlace(300); });
    addEventListener("pagehide", close);

    return {
      get speaking() { return Boolean(mode); },
      close,
      introduce(message) {
        job = { ...message, left: readingTime(message.text), typed: false };
        lead.textContent = job.lead;
        lead.hidden = !job.lead;
        write(0, letters(job.text));
        // The page draws itself first. A slow picture or font does not hold the message back for long.
        const current = job, loaded = document.readyState === "complete" ? null : new Promise(resolve => addEventListener("load", resolve, { once: true }));
        Promise.race([Promise.all([loaded, document.fonts?.ready]), wait(4000)]).then(() => { if (job === current) planPlace(600); });
      },
      setBlocked(now) {
        if (now === blocked) return;
        blocked = now;
        if (blocked && mode === "float") stepAside();
        if (!blocked) planPlace(450);
      }
    };
  }

  window.orbitPageCompanion = { create };
})();
