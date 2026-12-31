/* Videos: choosing one (the video dialog, and the forms of a post), the filter of the library, the player and the practice questions.
   The dialog is loaded from the server when it opens, so its events are handled on the document. */
(function () {
  "use strict";
  const formOf = (element) => element.closest?.("[data-video-form]");
  const part = (form, name) => form.querySelector(`[data-video-${name}]`);
  const settings = (form) => part(form, "texts").dataset;             // the limits and the messages (_VideoSource.cshtml)
  const titleOf = (form) => form.elements.Title || form.elements.title;   // the video dialog and the form of a post

  // ---- The dialog -----------------------------------------------------------------------------------------------------------
  function problem(form, message) {
    const line = part(form, "problem");
    if (!line) return;
    line.textContent = message || "";
    line.hidden = !message;
  }

  function source(form, name) {
    form.elements.Source.value = name;
    form.querySelectorAll("[data-video-source]").forEach((button) => button.setAttribute("aria-pressed", String(button.dataset.videoSource === name)));
    form.querySelectorAll("[data-video-panel]").forEach((panel) => {
      panel.hidden = panel.dataset.videoPanel !== name;
      // Only the shown way is sent, so a file that was chosen before a link does not travel along.
      panel.querySelectorAll("input").forEach((input) => { input.disabled = panel.hidden; });
    });
    preview(form, null);
    problem(form, "");
    if (name === "YouTube") link(form); else file(form);
  }

  function preview(form, url) {
    const image = part(form, "preview");
    if (!image) return;
    if (image.src.startsWith("blob:")) URL.revokeObjectURL(image.src);
    image.hidden = !url;
    if (url) image.src = url; else image.removeAttribute("src");
  }

  // A post may go without a video. Only a chosen one can be cleared, and only then its subject and grade are asked.
  function chosen(form, any) {
    const bar = part(form, "chosen"), details = part(form, "details");
    if (bar) bar.hidden = !any;
    if (!details) return;
    details.hidden = !any;
    details.querySelectorAll("select").forEach((select) => { select.disabled = !any; });
  }
  function clear(form) {
    if (!part(form, "texts")) return;
    part(form, "file").value = "";
    part(form, "link").value = "";
    source(form, "Upload");
  }

  const youTubeId = (text) => {
    const found = /(?:youtu\.be\/|youtube(?:-nocookie)?\.com\/(?:watch\?(?:[^#]*&)?v=|embed\/|shorts\/|live\/))([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])/.exec(text);
    return found ? found[1] : null;
  };
  function link(form) {
    const field = part(form, "link"), id = youTubeId(field.value.trim());
    preview(form, id ? `https://i.ytimg.com/vi/${id}/mqdefault.jpg` : null);
    chosen(form, Boolean(id));
    problem(form, field.value.trim() && !id ? settings(form).tLink : "");
  }

  // What is inside the file. The same rule as Data/FilmFormat.cs, asked here first so that nobody uploads a large film only to have it refused.
  const letters = async (blob) => new TextDecoder("latin1").decode(await blob.arrayBuffer());
  async function plays(film) {
    if (/\.webm$/i.test(film.name)) return /V_VP[89]/.test(await letters(film.slice(0, 1048576)));
    for (let at = 0; at + 8 <= film.size;) {
      // An MP4 is a row of boxes, each with its size and its name. The box "moov" describes the picture and the sound.
      const head = new DataView(await film.slice(at, at + 16).arrayBuffer());
      let size = head.getUint32(0);
      if (size === 1) size = Number(head.getBigUint64(8)); else if (size === 0) size = film.size - at;
      if (size < 8) return false;
      if (head.getUint32(4) === 0x6d6f6f76) {
        const tracks = (await letters(film.slice(at, at + size))).split("trak").slice(1);
        const formats = (kind) => tracks.filter((track) => new RegExp("hdlr[^]{8}" + kind).test(track)).map((track) => [/stsd[^]{12}([^]{4})/.exec(track)?.[1], track]);
        const sounds = formats("soun");
        // B, M, X and d are the H.264 profiles Baseline, Main, Extended and High.
        return formats("vide").some(([name, track]) => name === "vp09" || /^avc[13]$/.test(name) && /avcC[^][BMXd]/.test(track)) &&
          (sounds.length === 0 || sounds.some(([name]) => /^(mp4a|\.mp3|Opus|fLaC)$/.test(name)));
      }
      at += size;
    }
    return false;
  }

  async function file(form) {
    const field = part(form, "file"), film = field.files[0], name = part(form, "name"), text = settings(form);
    form.elements.Seconds.value = "";
    part(form, "thumbnail").value = "";
    preview(form, null);
    name.textContent = film ? film.name : name.dataset.empty;
    chosen(form, Boolean(film));
    problem(form, "");
    if (!film) return;
    let wrong = !/\.(mp4|m4v|webm)$/i.test(film.name) ? text.tType : film.size > Number(text.maxBytes) ? text.tSize : "";
    if (!wrong && !await plays(film).catch(() => true)) wrong = text.tCodec;   // a file that cannot be read here is left to the server
    if (field.files[0] !== film) return;   // another one was chosen in the meantime
    if (wrong) { field.value = ""; name.textContent = name.dataset.empty; chosen(form, false); return problem(form, wrong); }
    const title = titleOf(form);
    if (!title.value.trim()) title.value = film.name.replace(/\.[^.]+$/, "").replace(/[_-]+/g, " ").trim().slice(0, 160);
    frame(form, film);
  }

  // The browser takes the picture of the card and the length from the file itself, so the server needs no video software.
  function frame(form, film) {
    const video = document.createElement("video"), url = URL.createObjectURL(film);
    video.muted = true; video.preload = "auto"; video.src = url;
    const done = () => { video.removeAttribute("src"); video.load(); URL.revokeObjectURL(url); };
    const current = () => part(form, "file").files[0] === film;
    video.addEventListener("loadedmetadata", () => {
      if (current() && Number.isFinite(video.duration)) form.elements.Seconds.value = Math.max(1, Math.round(video.duration));
      video.currentTime = Math.min(3, (video.duration || 0) / 4);
    }, { once: true });
    video.addEventListener("seeked", () => {
      const canvas = document.createElement("canvas"), width = Math.min(640, video.videoWidth || 0);
      if (!width || !current()) return done();
      canvas.width = width; canvas.height = Math.round(width * video.videoHeight / video.videoWidth);
      canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
      canvas.toBlob((blob) => {
        done();
        if (!blob || !current()) return;
        const files = new DataTransfer();
        files.items.add(new File([blob], "thumbnail.jpg", { type: "image/jpeg" }));
        part(form, "thumbnail").files = files.files;
        preview(form, URL.createObjectURL(blob));
      }, "image/jpeg", 0.82);
    }, { once: true });
    video.addEventListener("error", done, { once: true });
  }

  // The units and lessons of the curriculum for the chosen subject and grade. Own names stay possible.
  const places = new WeakMap();
  function options(form, id, values) {
    form.querySelector("#" + id).replaceChildren(...values.map((value) => Object.assign(document.createElement("option"), { value })));
  }
  function lessons(form) {
    const units = places.get(form) || [], unit = part(form, "unit").value.trim(), chosen = units.find((row) => row.name === unit);
    options(form, "ve-lessons", chosen ? chosen.lessons : units.flatMap((row) => row.lessons));
  }
  async function loadPlaces(form) {
    const subject = form.elements.SubjectId.value, grade = form.elements.Grade.value;
    let units = [];
    if (subject && grade) {
      try {
        const response = await fetch(`/videos/places?subjectId=${encodeURIComponent(subject)}&grade=${encodeURIComponent(grade)}`, { headers: { Accept: "application/json" } });
        if (response.ok) units = await response.json();
      } catch { /* the names can still be typed */ }
      if (subject !== form.elements.SubjectId.value || grade !== form.elements.Grade.value) return;
    }
    places.set(form, units);
    options(form, "ve-units", units.map((row) => row.name));
    lessons(form);
  }

  async function suggest(form, button) {
    const state = part(form, "suggest-state"), title = form.elements.Title;
    if (title.value.trim().length < 3) { title.focus(); title.reportValidity(); return; }
    state.hidden = false;
    button.disabled = true;
    try {
      const found = await window.ClassroomAi.run("VideoDetails", { title: title.value.trim(), description: form.elements.Description.value.trim(), unit: form.elements.Unit.value.trim(),
        lesson: form.elements.Lesson.value.trim(), language: form.elements.Language.value }, (text) => { state.textContent = text; });
      title.value = found.title;
      form.elements.Description.value = found.description;
      form.elements.Tags.value = found.tags.join(document.documentElement.lang === "ar" ? "، " : ", ");
      // A subject the teacher already chose is not changed.
      if (found.subjectId && !form.elements.SubjectId.value) { form.elements.SubjectId.value = found.subjectId; loadPlaces(form); }
      state.textContent = button.dataset.done;
    } catch (error) { state.textContent = error.message; }
    finally { button.disabled = false; }
  }

  document.addEventListener("orbit:loaded", (event) => {
    const form = event.target.querySelector?.("[data-video-form]");
    if (!form) return;
    window.QuestionEditor?.setup(form.querySelector("[data-qe]"));
    if (!window.ClassroomAi) part(form, "suggest").hidden = true;
    loadPlaces(form);
  });
  document.addEventListener("click", (event) => {
    const form = formOf(event.target);
    if (!form) return;
    const way = event.target.closest("[data-video-source]"), asking = event.target.closest("[data-video-suggest]");
    if (way) source(form, way.dataset.videoSource);
    if (event.target.closest("[data-video-clear]")) clear(form);
    if (asking) suggest(form, asking);
  });
  // The dialogs of a post are filled again each time they open, and start without a video.
  document.addEventListener("reset", (event) => { if (event.target.matches?.("[data-video-form]")) setTimeout(() => clear(event.target), 0); });
  document.addEventListener("change", (event) => {
    const target = event.target, form = formOf(target);
    if (form && target.matches("[data-video-file]")) file(form);
    if (form && target.matches("[data-video-place]")) loadPlaces(form);
    if (form && target.matches("[data-video-platform]")) form.elements.Visibility.value = target.checked ? "Platform" : "Channels";
    if (target.matches("[data-video-filter] select")) target.form.requestSubmit();
  });
  document.addEventListener("input", (event) => {
    const form = formOf(event.target);
    if (form && event.target.matches("[data-video-link]")) link(form);
    if (form && event.target.matches("[data-video-unit]")) lessons(form);
  });
  for (const name of ["dragover", "dragleave", "drop"]) document.addEventListener(name, (event) => {
    const drop = event.target.closest?.("[data-video-drop]");
    if (!drop) return;
    event.preventDefault();
    drop.classList.toggle("is-over", name === "dragover");
    if (name !== "drop" || !event.dataTransfer.files.length) return;
    const files = new DataTransfer();
    files.items.add(event.dataTransfer.files[0]);
    const form = formOf(drop);
    part(form, "file").files = files.files;
    file(form);
  });

  // ---- The player -----------------------------------------------------------------------------------------------------------
  document.addEventListener("click", (event) => {
    const start = event.target.closest?.("[data-youtube]");
    if (!start) return;
    const player = document.createElement("iframe");
    player.src = `https://www.youtube-nocookie.com/embed/${start.dataset.youtube}?rel=0&autoplay=1`;
    player.title = start.dataset.title;
    player.allow = "autoplay; encrypted-media; picture-in-picture; fullscreen";
    player.allowFullscreen = true;
    player.referrerPolicy = "strict-origin-when-cross-origin";
    start.replaceWith(player);
    player.focus();
    document.querySelectorAll(".vd-player video").forEach((other) => other.pause());
  });

  // A film that this browser cannot play, or that cannot be loaded any more, says so instead of staying black.
  async function explain(video) {
    const box = video.closest(".vd-player")?.parentElement.querySelector("[data-video-fail]");
    if (!box || !box.hidden) return;
    const found = await fetch(video.currentSrc || video.src, { headers: { Range: "bytes=0-1" }, credentials: "same-origin" }).then((answer) => answer.ok && !answer.redirected, () => false);
    box.querySelector("[data-video-fail-text]").textContent = found ? box.dataset.tCodec : box.dataset.tGone;
    box.querySelector("[data-video-fail-link]").hidden = !found;
    box.hidden = false;
  }
  // These events do not bubble, so they are caught on their way down.
  const onPlayer = (name, act) => document.addEventListener(name, (event) => { if (event.target.matches?.(".vd-player video")) act(event.target); }, true);
  onPlayer("error", explain);
  onPlayer("loadeddata", (video) => { if (video.videoWidth === 0) { video.pause(); explain(video); } });   // sound without a picture
  onPlayer("play", (video) => document.querySelectorAll(".vd-player video").forEach((other) => { if (other !== video) other.pause(); }));
  // A film can fail before this script runs.
  document.querySelectorAll(".vd-player video").forEach((video) => { if (video.error || (video.readyState > 1 && video.videoWidth === 0)) explain(video); });

  // ---- Practice questions: the server compares, so the answers are not in the page ------------------------------------------
  document.addEventListener("submit", async (event) => {
    const form = event.target;
    if (!form.matches?.("[data-video-quiz]")) return;
    event.preventDefault();
    const text = form.dataset, score = form.querySelector("[data-video-score]"), button = form.querySelector("[type=submit]");
    button.disabled = true;
    try {
      const response = await fetch(form.action, { method: "POST", body: new FormData(form), headers: { Accept: "application/json" } });
      if (!response.ok) throw new Error();
      const results = await response.json();
      for (const result of results) {
        const mark = form.querySelector(`[data-question="${CSS.escape(result.id)}"] [data-mark]`);
        if (!mark) continue;
        mark.textContent = !result.answered ? text.tMissing : result.correct ? text.tRight : text.tWrong;
        mark.dataset.tone = !result.answered ? "" : result.correct ? "good" : "bad";
        mark.hidden = false;
      }
      score.textContent = text.tScore.replace("{0}", results.filter((result) => result.correct).length).replace("{1}", results.length);
    } catch { score.textContent = text.tFailed; }
    finally { score.hidden = false; button.disabled = false; }
  });
  document.addEventListener("change", (event) => {
    const mark = event.target.closest?.("[data-video-quiz] [data-question]")?.querySelector("[data-mark]");
    if (mark) mark.hidden = true;
  });
})();
