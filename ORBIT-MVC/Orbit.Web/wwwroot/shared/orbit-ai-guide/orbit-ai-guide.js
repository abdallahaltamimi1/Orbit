/* The ORBIT AI guide: one character, used by every page that wants it. The contract is in README.md.
   This file is small and knows nothing about 3D. It keeps the rules (which animation follows which, when one is finished, what is
   said) and draws the character with the best view the browser allows:
     3D view     assets/orbit-ai-guide-3d.js, loaded only when a guide is really on the screen
     still view  one picture for every animation state (reduced motion, data saving, no 3D support, a second guide on the page)
   The time of an animation is measured here with a timer, not by the picture. So a promise or an event always comes, also when the
   tab is in the background or 3D is missing. */
(() => {
  "use strict";
  if (window.OrbitAiGuide) return;   // loaded twice: keep the first one

  const VERSION = "1.1.0";
  const base = new URL("./", document.currentScript.src);
  /** These stay until the next one. */
  const LASTING = ["idle", "speaking", "listening", "thinking", "pointing"];
  /** These play once, in milliseconds. Then the last lasting state comes back. */
  const ONCE = { enter: 1500, welcome: 3000, wave: 2200, success: 1700, celebrate: 3400, exit: 900 };
  const STATES = Object.freeze([...LASTING, ...Object.keys(ONCE)]);
  const DIRECTIONS = ["left", "right", "up", "down"];
  const WIDTH_PER_HEIGHT = { portrait: 0.8, wide: 1.25 };
  /** What the robot can hold and show, with present(). Only a wide stage has room for it. */
  const OBJECTS = Object.freeze(["book", "board", "school", "cradle", "molecule", "helix", "solid", "armillary", "gears", "counter", "prism"]);
  const SIZE = { smallest: 48, normal: 240, largest: 900 };

  let guideWith3d = null;   // only one guide on a page is drawn in 3D: every one costs graphics memory

  const warn = (text) => console.warn(`OrbitAiGuide: ${text}`);
  const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");
  const has3d = () => { try { return !!document.createElement("canvas").getContext("webgl2"); } catch { return false; } };

  class Guide {
    #root; #figure; #bubble; #text;
    #container; #options; #view = null;
    #lasting = "idle"; #current = "idle"; #running = null;
    #hidden = false; #destroyed = false;
    #messageTimer = 0; #speakTimer = 0;
    #observer; #seen = false; #since = 0;
    #look = null; #object = null;

    constructor(container, options) {
      this.#container = container;
      this.#options = { size: SIZE.normal, state: "idle", enter: false, language: null, messagePlace: "top", motion: "auto", stage: "portrait", side: "right", ...options };
      if (!WIDTH_PER_HEIGHT[this.#options.stage]) { warn(`"${this.#options.stage}" is not a stage. Use "portrait" or "wide".`); this.#options.stage = "portrait"; }
      if (LASTING.includes(this.#options.state)) this.#lasting = this.#current = this.#options.state;
      else warn(`"${this.#options.state}" cannot be the first state. Use one of: ${LASTING.join(", ")}.`);

      this.#draw();
      this.setSize(this.#options.size);
      if (this.#options.enter) this.#setHidden(true);

      // Nothing is downloaded for a guide that nobody can see yet.
      this.#observer = new IntersectionObserver((entries) => {
        this.#seen = entries.at(-1).isIntersecting;
        if (this.#seen && !this.#view) this.#start();
        this.#rest();
      }, { rootMargin: "120px" });
      this.#observer.observe(this.#root);
    }

    get state() { return this.#current; }
    get hidden() { return this.#hidden; }
    /** The name of the instrument that is shown, or null. */
    get object() { return this.#object; }

    /* ---------- animations ---------- */
    play(state, { target = null } = {}) {
      if (this.#destroyed) return Promise.resolve({ state, completed: false });
      if (!STATES.includes(state)) {
        warn(`"${state}" is not an animation state. Use one of: ${STATES.join(", ")}.`);
        return Promise.resolve({ state, completed: false });
      }
      // The arrival of a guide that is already here, and any gesture of a hidden one, would look like a mistake.
      if (state === "exit" && this.#hidden) return Promise.resolve({ state, completed: true });
      this.#finish(false);
      clearTimeout(this.#speakTimer);
      if (this.#hidden && state !== "exit") this.#setHidden(false);

      const once = ONCE[state];
      if (!once) this.#lasting = state;
      this.#show(state, target);
      if (!once) return Promise.resolve({ state, completed: true });

      return new Promise((resolve) => {
        const timer = setTimeout(() => this.#finish(true), once);
        this.#running = { state, timer, resolve };
      });
    }

    /** Ends the animation that plays once: by itself (completed) or because something else came. */
    #finish(completed) {
      const running = this.#running;
      if (!running) return;
      this.#running = null;
      clearTimeout(running.timer);
      if (completed && running.state === "exit") this.#setHidden(true);
      this.#send("complete", { state: running.state, completed });
      // Whoever heard "complete" may already have started the next animation. Then that one counts.
      if (completed && !this.#running && this.#current === running.state) this.#show(this.#lasting);
      running.resolve({ state: running.state, completed });
    }

    #show(state, target = null) {
      this.#current = state;
      this.#since = performance.now();
      this.#root.dataset.state = state;
      this.#view?.play(state, { target: this.#directionTo(target) });
      this.#send("start", { state });
    }

    /** Where something is, seen from the character: from -1 to 1 in each direction. */
    #directionTo(target) {
      if (DIRECTIONS.includes(target)) return { left: { x: -1, y: 0 }, right: { x: 1, y: 0 }, up: { x: 0.35, y: -1 }, down: { x: 0.35, y: 1 } }[target];
      if (target === "visitor") return { x: 0.36, y: 0, eyes: 0 };          // straight into the eyes of the person in front of the screen
      const point = target && !(target instanceof Element) && Number.isFinite(target.x) && Number.isFinite(target.y);
      if (!point && !(target instanceof Element)) return null;
      const here = this.#figure.getBoundingClientRect(), there = point ? { x: target.x, y: target.y, width: 0, height: 0 } : target.getBoundingClientRect();
      const own = here.height * WIDTH_PER_HEIGHT.portrait / 2, middle = this.#options.stage === "wide" ? (this.#options.side === "right" ? here.x + own : here.right - own) : here.x + here.width / 2;
      const x = there.x + there.width / 2 - middle, y = there.y + there.height / 2 - (here.y + here.height / 3);
      const far = Math.max(Math.abs(x), Math.abs(y), 1);
      return { x: x / far, y: y / far };
    }

    /** An element, a direction, "visitor" for eye contact, a point { x, y } of the window such as the mouse, or null. */
    lookAt(target) {
      this.#look = target === null ? null : this.#directionTo(target);
      this.#view?.lookAt?.(this.#look);
      return this;
    }

    /** Shows an instrument beside the robot (see OrbitAiGuide.objects), or puts it away with null. */
    present(name) {
      if (name && (!OBJECTS.includes(name) || this.#options.stage !== "wide")) { warn(`"${name}" cannot be shown. It needs { stage: "wide" } and one of: ${OBJECTS.join(", ")}.`); return this; }
      if (this.#destroyed || (name || null) === this.#object) return this;
      this.#object = name || null;
      this.#view?.present?.(this.#object);
      this.#send("object", { object: this.#object });
      return this;
    }
    /** On which side of the robot the free room of a wide stage is. */
    setSide(side) {
      if (!["left", "right"].includes(side)) { warn(`"${side}" is not a side.`); return this; }
      this.#options.side = side; this.#root.dataset.side = side; this.#view?.setSide?.(side === "right" ? 1 : -1);
      return this;
    }

    show() { return this.#hidden ? this.play("enter") : Promise.resolve({ state: "enter", completed: true }); }
    hide() { return this.play("exit"); }

    /** Nobody sees it: then nothing is drawn. */
    #rest() { this.#view?.setPaused?.(this.#hidden || !this.#seen); }

    #setHidden(hidden) {
      if (hidden === this.#hidden) return;
      this.#hidden = hidden;
      this.#root.toggleAttribute("data-hidden", hidden);
      if (hidden) this.setMessage(null);
      this.#rest();
      this.#send("visibility", { hidden });
    }

    /* ---------- words ---------- */
    setMessage(message, { speak = true, duration = 0 } = {}) {
      if (this.#destroyed) return this;
      clearTimeout(this.#messageTimer);
      clearTimeout(this.#speakTimer);
      const text = this.#inLanguage(message);
      this.#text.textContent = text;
      this.#bubble.hidden = !text || this.#options.messagePlace === "none";
      this.#send("message", { text });
      if (!text) {
        if (this.#current === "speaking" && this.#lasting !== "speaking") this.#show(this.#lasting);
        return this;
      }

      if (duration > 0) this.#messageTimer = setTimeout(() => this.setMessage(null), duration);
      // It moves its mouth while a person reads the first words, but never interrupts a gesture or another state.
      if (speak && !this.#running && this.#lasting === "idle") {
        this.#show("speaking");
        this.#speakTimer = setTimeout(() => { if (this.#current === "speaking") this.#show(this.#lasting); }, Math.min(6000, 900 + text.length * 45));
      }
      return this;
    }

    #inLanguage(message) {
      if (message === null || message === undefined) return "";
      if (typeof message === "string") return message.trim();
      const language = this.#options.language ?? (document.documentElement.lang.startsWith("en") ? "en" : "ar");
      return String(message[language] ?? message.ar ?? message.en ?? "").trim();
    }

    /* ---------- the picture ---------- */
    setSize(size) {
      const height = Math.round(Number(size));
      if (!Number.isFinite(height) || height <= 0) { warn(`"${size}" is not a size. Use the height in pixels.`); return this; }
      const allowed = Math.min(SIZE.largest, Math.max(SIZE.smallest, height));
      this.#root.style.setProperty("--oag-height", `${allowed}px`);
      this.#root.style.setProperty("--oag-width", `${Math.round(allowed * WIDTH_PER_HEIGHT[this.#options.stage])}px`);
      this.#view?.setSize?.(Math.round(allowed * WIDTH_PER_HEIGHT[this.#options.stage]), allowed);
      return this;
    }

    #draw() {
      const make = (tag, name) => { const element = document.createElement(tag); element.className = name; return element; };
      this.#root = make("div", "oag");
      this.#root.dataset.state = this.#current;
      this.#root.dataset.message = this.#options.messagePlace;
      this.#root.dataset.stage = this.#options.stage; this.#root.dataset.side = this.#options.side;
      this.#figure = make("div", "oag-figure");
      this.#figure.setAttribute("aria-hidden", "true");   // decoration: everything it tells is in the message
      const announcer = make("div", "oag-says");
      announcer.setAttribute("role", "status");
      this.#bubble = make("div", "oag-bubble");
      this.#bubble.hidden = true;
      this.#text = make("p", "oag-text");
      this.#text.dir = "auto";
      this.#bubble.append(this.#text);
      announcer.append(this.#bubble);
      this.#root.append(announcer, this.#figure);
      this.#container.append(this.#root);
    }

    async #start() {
      this.#view = stillView(this.#figure);
      this.#view.play(this.#current, {}); this.#view.present(this.#object);
      this.#send("ready", { view: "still" });
      if (this.#options.enter) { this.#options.enter = false; this.play("enter"); }

      const still = this.#options.motion === "still" || (this.#options.motion === "auto" && (reducedMotion.matches || navigator.connection?.saveData));
      if (still || guideWith3d || !has3d()) return;
      guideWith3d = this;
      try {
        const { createView } = await import(new URL(`assets/orbit-ai-guide-3d.js?v=${VERSION}`, base));
        const view = await createView(this.#figure, { durations: ONCE, onLost: () => this.#backToStill(), stage: this.#options.stage, side: this.#options.side === "right" ? 1 : -1 });
        if (this.#destroyed) return view.destroy();
        this.#view.destroy();
        this.#view = view;
        view.play(this.#current, { elapsed: performance.now() - this.#since });
        view.setSide(this.#options.side === "right" ? 1 : -1); view.lookAt(this.#look); if (this.#object) view.present(this.#object);
        this.#rest();
        this.#send("ready", { view: "3d" });
      } catch (error) {
        guideWith3d = null;      // the still picture stays, and the page goes on
        warn(`the 3D view is not available (${error.message}).`);
      }
    }

    /** The browser took the graphics memory away, for example after the computer slept. The page goes on with pictures. */
    #backToStill() {
      if (this.#destroyed) return;
      this.#view.destroy();
      this.#view = stillView(this.#figure);
      this.#view.play(this.#current, {}); this.#view.present(this.#object);
      guideWith3d = null;
      this.#send("ready", { view: "still" });
    }

    #send(name, detail) {
      this.#container.dispatchEvent(new CustomEvent(`orbit-ai-guide:${name}`, { bubbles: true, detail: { guide: this, ...detail } }));
    }

    destroy() {
      if (this.#destroyed) return;
      this.#finish(false);
      this.#destroyed = true;
      clearTimeout(this.#messageTimer);
      clearTimeout(this.#speakTimer);
      this.#observer.disconnect();
      this.#view?.destroy();
      if (guideWith3d === this) guideWith3d = null;
      this.#root.remove();
      mounted.delete(this.#container);
    }
  }

  /** One picture for every state, or a simple stand-in while there are no pictures. */
  function stillView(figure) {
    const picture = document.createElement("img");
    picture.className = "oag-still";
    picture.alt = "";
    picture.decoding = "async";
    let missing = false;
    picture.addEventListener("error", () => { missing = true; picture.remove(); figure.classList.add("oag-stand-in"); });
    const object = document.createElement("img"); object.className = "oag-object"; object.alt = ""; object.hidden = true;
    figure.append(picture, object);
    return {
      present(name) { object.hidden = !name; if (name) object.src = new URL(`assets/objects/${name}.webp?v=${VERSION}`, base).href; },
      play(state, { target } = {}) {
        const name = { exit: "wave", enter: "idle" }[state] ?? (state === "pointing" && target?.x > 0.2 ? "pointing-right" : state);
        if (!missing) picture.src = new URL(`assets/stills/${name}.webp?v=${VERSION}`, base).href;
      },
      destroy() { picture.remove(); object.remove(); figure.classList.remove("oag-stand-in"); }
    };
  }

  const mounted = new Map();

  /** Puts the guide into an element and returns it. A second call for the same element returns the guide that is already there. */
  function mount(container, options = {}) {
    const element = typeof container === "string" ? document.querySelector(container) : container;
    if (!(element instanceof Element)) throw new TypeError("OrbitAiGuide.mount: the container was not found.");
    if (!mounted.has(element)) mounted.set(element, new Guide(element, options));
    return mounted.get(element);
  }

  window.OrbitAiGuide = Object.freeze({ version: VERSION, states: STATES, objects: OBJECTS, durations: Object.freeze({ ...ONCE }), mount });
  document.dispatchEvent(new CustomEvent("orbit-ai-guide:available"));
})();
