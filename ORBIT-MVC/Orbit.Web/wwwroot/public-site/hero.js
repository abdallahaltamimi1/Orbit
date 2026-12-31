// The story of the hero: one light travels along the orbit, from the teacher to the student to the school, while the headline
// follows it. It plays once, can be paused or replayed, and waits while it is out of sight. Without JavaScript, or when the
// visitor asks for less motion, the page simply shows the finished scene with the last headline.
(() => {
  const hero = document.querySelector("[data-hero]");
  if (!hero || matchMedia("(prefers-reduced-motion: reduce)").matches) return;

  const STEP = 3200;          // milliseconds for each headline
  const TRAVEL = 1100;        // how long the light takes to reach the next stop
  // Places on the orbit, from its left end (0) along the bottom to its right end (0.5) and back over the top (1).
  const STOPS = [0.28, 0.28, 0.42, 0.69, 1.28];

  const lines = [...hero.querySelectorAll("[data-line]")];
  const control = hero.querySelector("[data-hero-control]");
  const label = hero.querySelector("[data-hero-label]");
  const [back, front] = [".ps-orbit-back path", ".ps-orbit-front path"].map((name) => hero.querySelector(name));
  const light = hero.querySelector(".ps-pulse");

  let time = 0, previous = null, frame = 0, paused = false, visible = true, shown = 0;
  const end = STEP * 3 + TRAVEL;   // the fourth headline arrives with the light and stays

  function place(position) {
    const along = position % 1;
    const onFront = along < 0.5;                 // the front half is drawn from right to left, the back half from left to right
    const path = onFront ? front : back;
    const share = onFront ? 1 - along * 2 : 2 - along * 2;
    const point = path.getPointAtLength(share * path.getTotalLength());
    light.setAttribute("cx", point.x);
    light.setAttribute("cy", point.y);
    light.classList.add("is-on");
  }

  function show(step) {
    if (step === shown) return;
    shown = step;
    lines.forEach((line) => line.classList.toggle("is-on", Number(line.dataset.line) === step));
    hero.dataset.step = String(step);
  }

  function draw() {
    const step = Math.min(4, Math.floor(time / STEP) + 1);
    show(step);
    const moved = Math.min(1, (time - (step - 1) * STEP) / TRAVEL);
    const eased = moved < 0.5 ? 2 * moved * moved : 1 - Math.pow(-2 * moved + 2, 2) / 2;
    place(STOPS[step - 1] + (STOPS[step] - STOPS[step - 1]) * eased);
  }

  function setState(state) {
    control.dataset.state = state;
    label.textContent = control.dataset[state === "done" ? "replay" : state === "paused" ? "play" : "pause"];
  }

  function tick(now) {
    if (previous !== null) time += Math.min(now - previous, 100);
    previous = now;
    draw();
    if (time >= end) { setState("done"); frame = 0; return; }
    frame = requestAnimationFrame(tick);
  }

  function run() {
    cancelAnimationFrame(frame);
    previous = null;
    frame = paused || !visible || time >= end ? 0 : requestAnimationFrame(tick);
  }

  control.addEventListener("click", () => {
    if (time >= end) { time = 0; paused = false; }
    else paused = !paused;
    setState(paused ? "paused" : "playing");
    run();
  });
  document.addEventListener("visibilitychange", () => { visible = !document.hidden; run(); });
  new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; run(); }, { threshold: 0.2 }).observe(hero);

  // The story starts when every device picture is there, so nothing pops in half way.
  Promise.all([...hero.querySelectorAll(".ps-device")].map((image) => image.decode().catch(() => {}))).then(() => {
    control.hidden = false;
    setState("playing");
    draw();
    run();
  });
})();
