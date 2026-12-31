(() => {
  const hero = document.querySelector("[data-film]");
  const video = hero?.querySelector("video");
  if (!video) return;
  const button = hero.querySelector(".film-toggle");
  const overlay = hero.querySelector(".film-overlay");
  const actions = hero.querySelector(".film-actions");
  // Keep playback available even during the montage and built-in end title.
  hero.append(button);
  const small = matchMedia("(max-width: 700px)").matches;
  const file = `/public-site/film/orbit-${hero.dataset.filmLang}-${small ? "small" : "wide"}.mp4?v=3`;
  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  let wanted = !reduced.matches && !navigator.connection?.saveData;
  let visible = false;
  let frame = 0;
  let lastOpacity;

  // Seconds on the shared Arabic and English edit. Leave a short clear
  // interval at each fade through black so no position change is visible.
  const cues = [
    { shot: "student", start: .12, end: 5.78 },
    { shot: "teacher", start: 5.95, end: 11.34 },
    { shot: "school", start: 11.56, end: 17.48 }
  ];

  function compose(t) {
    // Keep the first shot visible on the poster, including reduced motion.
    if (!hero.classList.contains("is-playing")) {
      if (t >= .6 && !video.error) hero.classList.add("is-playing");
      else t = .6;
    }
    const cue = cues.find(({ start, end }) => t >= start && t < end);
    const shot = cue?.shot ?? (t >= 19.6 ? "branding" : t >= 17.48 ? "montage" : "cut");
    if (hero.dataset.shot !== shot) hero.dataset.shot = shot;

    const p = !cue ? 0 : reduced.matches ? 1 : Math.min(1, (t - cue.start) / .46, (cue.end - t) / .38);
    const opacity = p * p * (3 - 2 * p);
    if (opacity === lastOpacity) return;
    lastOpacity = opacity;
    overlay.style.opacity = opacity;
    const hidden = opacity < .5;
    if (hidden === actions.inert) return;
    if (hidden && actions.contains(document.activeElement)) button.focus({ preventScroll: true });
    actions.inert = hidden;
  }

  function follow(now, metadata) {
    frame = 0;
    compose(metadata?.mediaTime ?? video.currentTime);
    if (!video.paused && visible && !document.hidden) {
      frame = video.requestVideoFrameCallback ? video.requestVideoFrameCallback(follow) : requestAnimationFrame(follow);
    }
  }
  function label() {
    button.dataset.state = wanted ? "playing" : "paused";
    button.setAttribute("aria-label", wanted ? button.dataset.pause : button.dataset.play);
    button.title = button.getAttribute("aria-label");
  }
  function update() {
    if (wanted && visible && !document.hidden) {
      if (!video.src) video.src = file;
      video.play().catch(error => {
        if (error.name !== "AbortError") { wanted = false; label(); }
      });
    } else {
      video.pause();
      if (frame && video.cancelVideoFrameCallback) video.cancelVideoFrameCallback(frame);
      else if (frame) cancelAnimationFrame(frame);
      frame = 0;
    }
  }

  video.addEventListener("playing", () => { if (!frame) follow(); });
  video.addEventListener("seeked", () => compose(video.currentTime));
  video.addEventListener("error", () => { hero.classList.remove("is-playing"); compose(0); button.hidden = true; });
  button.addEventListener("click", () => { wanted = !wanted; label(); update(); });
  hero.querySelector(".film-stage").addEventListener("click", () => { if (!button.hidden) button.click(); });
  document.addEventListener("visibilitychange", update);
  reduced.addEventListener("change", () => {
    if (reduced.matches) { wanted = false; label(); update(); }
    compose(video.currentTime);
  });
  new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    update();
  }, { threshold: .2 }).observe(hero);
  button.hidden = false;
  label();
})();
