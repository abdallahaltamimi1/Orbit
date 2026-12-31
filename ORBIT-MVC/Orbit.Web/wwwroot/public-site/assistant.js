// The public visitor guide. Only a deliberate directions request makes a network
// call. Names, preferences and tour progress stay in the visitor's browser tab.
// The short message about each page belongs to companion.js; this file only decides when it is due.
(() => {
  "use strict";
  const root = document.querySelector("[data-assistant]");
  if (!root) return;
  const find = key => root.querySelector("[data-" + key + "]");
  const { guide, words, paths, member, page: namedPage } = JSON.parse(find("guide").textContent);
  const pages = new Map(guide.pages.map(page => [page.Id, page]));
  const panel = root.querySelector(".pa-panel"), launcher = find("launcher");
  const footer = document.getElementById("orbit-site-footer");
  const nearFooter = () => footer && footer.getBoundingClientRect().top < innerHeight;
  const actions = find("actions"), message = find("message"), mascot = find("mascot");
  const navigation = window.orbitAssistantNavigation;
  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  const home = location.pathname === pages.get("home").Url;
  const hero = home && document.getElementById("hero");
  const video = document.querySelector("#discover-orbit video");
  const sections = [
    { id: "features", key: "features", title: words.StepFeatures },
    { id: "services", key: "services", title: words.StepServices },
    { id: "discover-orbit", key: "video", title: words.StepVideo },
    { id: "faq", key: "faq", title: words.StepFaq }
  ];
  const tour = [...sections, { key: "about", title: words.StepAbout }];
  const page = namedPage || guide.pages.find(item => item.Url === location.pathname)?.Id
    || Object.keys(paths).find(key => paths[key] === location.pathname);

  const prefix = "orbit.visitor.";
  function read(key) {
    try { return sessionStorage.getItem(prefix + key); } catch { return null; }
  }
  function save(key, value) {
    try {
      if (value === null) sessionStorage.removeItem(prefix + key);
      else sessionStorage.setItem(prefix + key, value);
    } catch { /* Storage is optional. The current page remains usable. */ }
  }

  function cleanName(value) {
    const name = (value || "").normalize("NFC").trim().replace(/ +/g, " ");
    if (Array.from(name).length > 32) return "";
    return /^\p{L}[\p{L}\p{M}]*(?:[ '’\-]\p{L}[\p{L}\p{M}]*)*$/u.test(name) ? name : "";
  }

  // A signed-in person has the first name of their account. It is never written into browser storage.
  const accountName = cleanName(member);
  let name = accountName || cleanName(read("name"));
  let known = Boolean(name || read("skip"));
  let preference = read("mode");
  let view = "", context = "";
  let request, timer, hintTimer, frame;
  let introduced = false;
  let companion;
  let autoOpenedAt = null;
  let resume = false;
  const seen = new Set((read("seen") || "").split(",").filter(Boolean));
  const cooldown = 45000;

  function element(tag, cls, text) {
    const el = document.createElement(tag);
    el.className = cls;
    if (text) el.textContent = text;
    return el;
  }

  function button(text, cls, run) {
    const item = element("button", cls, text);
    item.type = "button";
    item.addEventListener("click", run);
    return item;
  }
  function action(text, run, cls = "pa-primary") {
    const item = button(text, cls, run);
    actions.append(item);
    return item;
  }
  function link(id, label, cls) {
    const page = pages.get(id);
    if (page) destination(id, page.Url, label || page.Label, cls);
  }
  function destination(id, url, label, cls) {
    if (!navigation.safe(url)) return;
    action(label, () => {
      stopWaiting();
      navigation.go(url);
    }, cls).dataset.destination = id;
  }

  function personal(key) {
    const text = words[key] || words["Page." + key];
    if (!text) return words.Guest;
    if (!name && text.includes("{name}")) return words[key + "Guest"] || words.Guest;
    // Directional isolation keeps mixed Arabic and Latin names clear. No HTML interpolation.
    return text.replace("{name}", "\u2068" + name + "\u2069");
  }
  function stopWaiting() {
    request?.abort();
    request = null;
    clearTimeout(timer);
    clearTimeout(hintTimer);
  }
  function show(screen, text, pose = "speaking", focus = true) {
    stopWaiting();
    companion?.close(); // Only one of the two speaks at a time.
    resume = false;
    autoOpenedAt = focus ? null : scrollY;
    panel.dataset.stop = "";
    view = screen;
    panel.dataset.view = screen;
    launcher.hidden = true;
    launcher.setAttribute("aria-expanded", "true");
    panel.hidden = false;
    root.style.removeProperty("--pa-lift");
    actions.replaceChildren();
    message.removeAttribute("aria-describedby");
    message.textContent = text;
    mascot.src = "/shared/orbit-ai-guide/assets/stills/" + pose + ".webp";
    if (focus && screen !== "advice") message.focus({ preventScroll: true });
    if (!reduced.matches && (focus || !introduced)) {
      message.animate([{ opacity: .4, transform: "translateY(4px)" }, { opacity: 1, transform: "none" }], { duration: 210, easing: "ease-out" });
    }
    introduced = true;
    panel.scrollTop = 0;
  }

  function collapse(mode, focus = true) {
    stopWaiting();
    resume = Boolean(view) && mode !== "dismissed" && !["searching", "route", "hint"].includes(view);
    if (mode) {
      preference = mode;
      save("mode", mode);
      if (mode === "dismissed") {
        actions.replaceChildren();
        view = "";
      }
    }
    panel.hidden = true;
    launcher.hidden = false;
    launcher.setAttribute("aria-expanded", "false");
    if (focus) launcher.focus({ preventScroll: true });
    schedule();
  }

  function inputRow(label, submit, maxLength, onSubmit) {
    const form = element("form", "pa-entry");
    const input = element("input", "");
    input.type = "text";
    input.maxLength = maxLength;
    input.placeholder = label;
    input.setAttribute("aria-label", label);
    input.autocomplete = "off";
    input.dir = document.documentElement.dir;
    const send = element("button", "pa-primary", submit);
    send.type = "submit";
    form.append(input, send);
    form.addEventListener("submit", event => {
      event.preventDefault();
      onSubmit(input.value);
    });
    actions.append(form);
    return input;
  }

  function welcome(edit = false, focus = true) {
    show("name", edit ? words.Edit : words.Welcome, "wave", focus);
    const error = element("span", "pa-error");
    error.id = "pa-name-error";
    error.setAttribute("role", "alert");
    const input = inputRow(words.Name, words.Save, 64, value => {
      const valid = cleanName(value);
      if (!valid) {
        error.textContent = words.Invalid;
        input.setAttribute("aria-invalid", "true");
        input.focus();
        return;
      }
      name = valid;
      known = true;
      save("name", name);
      save("skip", null);
      main(personal("Hello"));
    });
    input.setAttribute("aria-describedby", error.id);
    input.addEventListener("input", () => {
      input.removeAttribute("aria-invalid");
      error.textContent = "";
    });
    if (edit) input.value = name;
    actions.append(error);
    const row = element("div", "pa-meta");
    row.append(element("span", "", words.Private), button(edit ? root.dataset.back : words.Skip, "pa-text", () => {
      if (edit) return settings();
      known = true;
      save("skip", "1");
      main(words.Guest);
    }));
    actions.append(row);
    if (focus) input.focus({ preventScroll: true });
  }

  // Only these fixed goals and destinations can be selected. Each goal has
  // Goal, Title, Advice and Features text in both Visitor resource sets.
  const audiences = [
    { id: "student", goals: [
      { id: "understand", page: "lessons", cta: "BrowseLessons" },
      { id: "practice", page: "lessons", cta: "BrowseLessons" },
      { id: "organise", page: "register", cta: "StudentAccount" },
      { id: "content", page: "lessons", cta: "BrowseLessons" }
    ] },
    { id: "teacher", goals: [
      { id: "prepare", page: "pricing", cta: "TeacherPlan" },
      { id: "create", page: "register", cta: "TeacherAccount" },
      { id: "classes", page: "pricing", cta: "TeacherPlan" },
      { id: "work", page: "jobs", cta: "BrowseJobs" }
    ] },
    { id: "manager", goals: [
      { id: "roster", page: "school", cta: "ApplySchool" },
      { id: "schedule", page: "school", cta: "ApplySchool" },
      { id: "monitor", page: "pricing", cta: "SchoolPlan" },
      { id: "hire", page: "pricing", cta: "SchoolPlan" }
    ] }
  ];

  // Store identifiers only. Browser data never supplies a URL, a translated
  // string, or an authenticated role. Keep one recent goal for each audience.
  function restoreChoices() {
    if (!words.Discover) return; // An older open page may still have the previous resource set.
    for (const audience of audiences) {
      const saved = read("goal." + audience.id);
      audience.choice = audience.goals.find(goal => goal.id === saved);
    }
    const savedAudience = read("audience");
    return audiences.find(item => item.id === savedAudience);
  }
  let audience = restoreChoices();

  function clearChoices() {
    for (const item of audiences) {
      item.choice = undefined;
      save("goal." + item.id, null);
    }
    audience = undefined;
    save("audience", null);
  }

  function guidance(section) {
    if (!audience) return personal(section);
    if (section === "school" && audience.id !== "manager") return personal(section);
    const topic = {
      features: "Features", pricing: "Pricing",
      school: "Register", register: "Register", jobs: "Jobs", lessons: "Lessons"
    }[section];
    if (section === "services" && audience.choice) return words[audience.id + "Features"];
    if (topic) {
      const goal = audience.choice;
      const specific = goal && words[goal.id + topic];
      return specific || words[audience.id + topic] || personal(section);
    }
    return personal(section);
  }

  function chooseAudience() {
    show("audience", personal("Audience"), "listening");
    for (const item of audiences) {
      const option = action(words[item.id], () => {
        audience = item;
        save("audience", item.id);
        chooseGoal();
      }, "pa-row");
      option.dataset.audience = item.id;
      if (item === audience) option.setAttribute("aria-current", "true");
    }
    action(root.dataset.menu, start, "pa-text");
  }

  function chooseGoal() {
    show("goals", words[audience.id + "Ask"], "listening");
    for (const goal of audience.goals) {
      const option = action(words[goal.id + "Goal"], () => {
        audience.choice = goal;
        save("goal." + audience.id, goal.id);
        recommend();
      }, "pa-row");
      option.dataset.goal = goal.id;
      if (goal === audience.choice) {
        option.setAttribute("aria-current", "true");
        option.title = words.repeatGoal;
      }
    }
    action(root.dataset.back, chooseAudience, "pa-text");
    action(root.dataset.menu, start, "pa-text");
  }

  // Use the public registry and the same AppRoutes values supplied by the
  // partial. Only an explicit button click opens a page via the leave guard.
  function nextStep(goal) {
    let { page: id, cta } = goal;
    if (page === id) {
      if (id === "pricing" || id === "jobs") {
        const school = audience.id === "manager";
        id = school ? "school" : "register";
        cta = school ? "ApplySchool" : "TeacherAccount";
      } else {
        id = "features";
        cta = "ExploreFeatures";
      }
    }
    let target = pages.get(id)?.Url || paths[id];
    if (!target) return;
    if (id === "pricing") target += audience.id === "teacher" ? "#teacher-plans" : "#school-plans";
    if (id === "register") target += audience.id === "teacher" ? "?role=Teacher" : "?role=Student";
    destination(id, target, words[cta]);
  }

  function recommend() {
    const goal = audience.choice;
    show("advice", words[goal.id + "Title"], "success");
    message.prepend(element("span", "pa-purpose", words[goal.id + "Goal"] + " "));
    const detail = element("p", "pa-advice", words[goal.id + "Advice"]);
    detail.id = "pa-advice";
    actions.append(detail);
    message.setAttribute("aria-describedby", detail.id);
    message.focus({ preventScroll: true });
    nextStep(goal);
    action(words.ChangeGoal, chooseGoal, "pa-text");
    action(root.dataset.menu, start, "pa-text");
  }

  function discover() {
    if (!audience) chooseAudience();
    else if (!audience.choice) chooseGoal();
    else recommend();
  }

  function main(text = guidance(context), focus = true) {
    show("main", text, "welcome", focus);
    if (words.Discover) {
      action(audience?.choice ? words.MyAdvice : words.Discover, discover).dataset.discover = "";
    }
    action(guide.topics.question.label, inquiries, "pa-secondary");
    action(words.Tour, tourIntro, words.Discover ? "pa-text" : "pa-primary").dataset.tour = "";
    action(words.Destination, directions, "pa-text pa-where");
  }
  function start() {
    if (known) main();
    else welcome();
  }
  function settings() {
    show("settings", accountName ? words.SettingsMember : words.Settings, "listening");
    // The name of an account is changed in the account, not here.
    if (!accountName) action(name ? words.Change : words.Set, () => welcome(true), "pa-row");
    if (name && !accountName) action(words.Forget, () => {
      name = "";
      known = true;
      save("name", null);
      save("skip", "1");
      main(words.Forgot);
    }, "pa-row");
    if (audience) {
      action(words.ChangeProfile, chooseAudience, "pa-row");
      action(words.ClearProfile, () => {
        clearChoices();
        main(words.Cleared);
      }, "pa-row");
    }
    action(words.Restart, () => {
      clearChoices();
      preference = null;
      save("mode", null);
      if (name) main(personal("Hello"));
      else welcome();
    }, "pa-row");
    action(root.dataset.back, start, "pa-text");
  }

  function inquiries() {
    show("inquiries", personal("Question"), "listening");
    for (const id of ["register", "school", "pricing", "contact", "login"]) {
      const topic = guide.topics[id];
      action(topic.label, () => {
        show("answer", topic.answer);
        link(topic.targets[0]);
        action(words.Answers, inquiries, "pa-text");
      }, "pa-row").dataset.topic = id;
    }
    action(root.dataset.menu, start, "pa-text");
  }

  // A tour moves only on Start or Next. Cross-page progress is a one-use index,
  // accepted only when the real path and section match the expected stop.
  function tourIntro() {
    show("tour-intro", words.TourIntro, "welcome");
    action(words.Start, () => visit(0));
    action(words.SkipTour, start, "pa-text");
  }
  function moveToSection(section) {
    // The homepage has both scroll-padding and scroll-margin. Combining them
    // via scrollIntoView would leave part of the hero visible on the first stop.
    const header = document.querySelector(".pub-nav")?.offsetHeight || 0;
    let start = section.getBoundingClientRect().top - header;
    if (section.contains(video)) {
      const player = video.getBoundingClientRect();
      start = Math.max(player.top - header - 8, player.bottom - innerHeight + panel.offsetHeight + 32);
    }
    const top = Math.ceil(scrollY + Math.max(hero.getBoundingClientRect().bottom + 1, start));
    window.scrollTo({ top, behavior: reduced.matches ? "instant" : "smooth" });
  }

  function visit(index) {
    const stop = tour[index];
    if (!stop) return finish();
    const section = home && stop.id && document.getElementById(stop.id);
    if (section) {
      tourStop(index);
      moveToSection(section);
      return;
    }
    const target = stop.id ? pages.get("home").Url + "#" + stop.id : pages.get(stop.key).Url;
    if (location.pathname + location.hash === target) return tourStop(index);
    save("arrival", String(index));
    navigation.go(target).finally(() => {
      // A cancelled leave must not resume the tour on an unrelated later visit.
      setTimeout(() => save("arrival", null), 1500);
    });
  }
  function tourStop(index, focus = true) {
    const stop = tour[index];
    show("tour", guidance(stop.key), stop.key === "about" ? "success" : "speaking", focus);
    panel.dataset.stop = stop.key;
    const progress = element("span", "pa-progress", words.Tour + " · " + (index + 1) + " / " + tour.length);
    actions.append(progress);
    if (index + 1 < tour.length) {
      action(words.Next + " · " + tour[index + 1].title, () => visit(index + 1));
      action(words.End, finish, "pa-text");
    } else {
      link("pricing", words.More + " · " + pages.get("pricing").Label, "pa-secondary");
      action(words.End, finish);
    }
  }
  function finish() {
    main(words.Done);
  }

  function directions() {
    show("directions", words.Directions, "listening");
    const input = inputRow(words.Destination, words.Go, 300, value => {
      if (value.trim()) locate(value.trim());
      else input.focus();
    });
    action(root.dataset.back, start, "pa-text");
    input.focus({ preventScroll: true });
  }
  async function locate(text) {
    show("searching", words.Searching, "thinking");
    const job = request = new AbortController();
    try {
      const response = await fetch("/api/public-assistant", {
        method: "POST", signal: job.signal, credentials: "same-origin",
        headers: { "Content-Type": "application/json", RequestVerificationToken: root.dataset.token },
        body: JSON.stringify({ text })
      });
      if (!response.ok) return main(response.status === 429 ? root.dataset.busy : root.dataset.error);
      const reply = await response.json();
      if (job.signal.aborted) return;
      const page = pages.get(reply.links?.[0]?.id);
      if (!page || reply.links.length !== 1 || page.Url !== reply.links[0].url) return main(reply.text);
      show("route", reply.text, "success");
      link(page.Id);
      action(root.dataset.menu, start, "pa-text");
      if (reply.open === true) timer = setTimeout(() => navigation.go(page.Url), 720);
    } catch {
      if (!job.signal.aborted) main(root.dataset.error);
    }
  }

  // A slim prompt is enough for a new section. Do not take keyboard focus
  // or replace a name, a menu, a tour or an in-progress request.
  function hint() {
    // Other pages have one message of their own, from the companion. Section hints are for visitors who told the guide
    // their name or skipped it, as before.
    if (!home || nearFooter() || companion?.speaking || !(read("name") || read("skip"))) return;
    if (root.hidden || !context || preference || !panel.hidden || seen.has(context) || resume) return;
    if (Date.now() - Number(read("lastHint")) < cooldown) return;
    seen.add(context);
    save("seen", [...seen].join(","));
    save("lastHint", String(Date.now()));
    show("hint", guidance(context), "speaking", false);
    panel.dataset.stop = context;
    if (audience?.choice) action(words.MyAdvice, recommend, "pa-text");
    else action(words.More, start, "pa-text");
    hintTimer = setTimeout(() => {
      if (view === "hint" && !panel.matches(":hover,:focus-within")) collapse(null, false);
    }, 9000);
  }

  function currentSection() {
    if (!home) return page || "";
    const baseline = Math.min(350, innerHeight * .4);
    return sections.find(stop => {
      const box = document.getElementById(stop.id)?.getBoundingClientRect();
      return box && box.top <= baseline && box.bottom > baseline;
    })?.key || "";
  }

  // Every page introduces itself once in a browser session. A message counts as given only when it was really
  // shown. Only the first one greets; the next ones go straight to the point.
  function introducePage() {
    const id = home ? "home" : page;
    const given = new Set((read("introduced") || "").split(",").filter(Boolean));
    const text = words["Page." + id];
    if (!companion || !text || preference === "dismissed" || given.has(id)) return false;
    const lead = given.size ? (name ? personal("Page.Tip") : "") : personal("Page.Hello");
    companion.introduce({ page: id, lead, text, shown() {
      given.add(id);
      save("introduced", [...given].join(","));
      save("lastHint", String(Date.now()));
    } });
    return true;
  }

  // On forms and narrow viewports keep the launcher clear of interactive
  // controls. Test the underlying elements, never the guide itself.
  function position() {
    if (!panel.hidden) {
      // Keep a deliberately opened conversation above the footer whenever it fits.
      // On short screens leave the controls reachable, including the minimize button.
      const space = footer?.getBoundingClientRect().top ?? innerHeight;
      const lift = space < innerHeight && space >= panel.offsetHeight + 84 ? innerHeight - space : 0;
      root.style.setProperty("--pa-lift", Math.ceil(lift) + "px");
      return;
    }
    const box = launcher.getBoundingClientRect();
    const base = box.top + (parseFloat(root.style.getPropertyValue("--pa-lift")) || 0);
    const buttons = document.querySelectorAll("video,a,button,summary,select,textarea,input,[role=button]");
    let lift = 0;
    for (const el of buttons) {
      if (root.contains(el) || el.closest(".hero-film")) continue;
      const target = el.getBoundingClientRect();
      if (target.width && target.right > box.left && target.left < box.right &&
          target.bottom > base - lift && target.top < base + box.height - lift) {
        lift = Math.min(200, base + box.height - target.top + 10);
      }
    }
    root.style.setProperty("--pa-lift", Math.round(lift) + "px");
  }

  const arrival = read("arrival");
  save("arrival", null);
  if (arrival === "0" && home && location.hash === "#features") {
    window.addEventListener("pageshow", () => moveToSection(document.getElementById("features")), { once: true });
  }
  let first = true;
  function update() {
    frame = null;
    // The guide never covers the homepage film or its words; it waits until the visitor has moved past them.
    const waitingForScroll = hero && hero.getBoundingClientRect().bottom > innerHeight * .5;
    const busy = document.fullscreenElement || document.querySelector('dialog[open], .pub-burger[aria-expanded="true"]');
    const player = video && !video.paused && video.getBoundingClientRect();
    root.hidden = Boolean(waitingForScroll || busy || (player && player.bottom > 0 && player.top < innerHeight));
    companion?.setBlocked(root.hidden);
    if (root.hidden) return;
    const current = currentSection();
    if (first) {
      first = false;
      context = current;
      const stop = arrival !== null && tour[Number(arrival)];
      if (stop && (stop.id ? home && location.hash === "#" + stop.id : page === stop.key)) {
        tourStop(Number(arrival), false);
      } else {
        collapse(null, false);
        if (!introducePage()) hint();
      }
      if (!reduced.matches) root.animate([{ opacity: 0, transform: "translateY(9px)" }, { opacity: 1, transform: "none" }], { duration: 275, easing: "ease-out" });
    } else if (current !== context) {
      context = current;
      if (view === "hint" && !panel.hidden) collapse(null, false);
      // Scrolling freely after the greeting should not leave the menu over
      // the next section. Never interrupt keyboard interaction with a control.
      if (!panel.hidden && view === "main" && !panel.querySelector("button:focus")) {
        collapse(null, false);
        resume = false;
      }
      if (panel.hidden) {
        clearTimeout(hintTimer);
        hintTimer = setTimeout(hint, 360);
      }
    }
    // Yield to the destination after a long scroll, including in-page links.
    if (!panel.hidden && autoOpenedAt !== null && view !== "tour" &&
        (nearFooter() || Math.abs(scrollY - autoOpenedAt) > innerHeight * .45) &&
        !panel.matches(":focus-within,:hover")) collapse(null, false);
    position();
  }
  function schedule() { frame ??= requestAnimationFrame(update); }

  // "Show me more" opens the same guide as the round button.
  companion = window.orbitPageCompanion?.create({ launcher, reduced, more: start, changed: schedule });
  launcher.addEventListener("click", () => {
    companion?.close();
    if (resume) {
      launcher.hidden = true;
      launcher.setAttribute("aria-expanded", "true");
      root.style.removeProperty("--pa-lift");
      panel.hidden = false;
      autoOpenedAt = null;
      resume = false;
      if (view === "main" && context) message.textContent = guidance(context);
      message.focus({ preventScroll: true });
    } else start();
  });
  find("settings").addEventListener("click", settings);
  find("minimize").addEventListener("click", () => collapse("minimized"));
  find("close").addEventListener("click", () => collapse("dismissed"));
  root.addEventListener("keydown", event => {
    if (event.key === "Escape" && !panel.hidden) collapse("minimized");
  });
  // Yield to the site as soon as the visitor interacts outside the guide.
  function yieldToPage(event) {
    if (root.contains(event.target) || panel.hidden || root.hidden || event.target.closest("dialog")) return;
    if (event.type === "focusin" || event.target.closest("button,a,form,video,summary")) collapse(null, false);
  }
  document.addEventListener("focusin", yieldToPage);
  document.addEventListener("pointerdown", yieldToPage);
  window.addEventListener("scroll", schedule, { passive: true });
  window.addEventListener("resize", schedule);
  if (footer) new ResizeObserver(schedule).observe(panel);
  window.addEventListener("pageshow", event => {
    if (event.persisted) {
      // Back/forward cache can hold an old name after a visitor chose Forget.
      name = accountName || cleanName(read("name"));
      known = Boolean(name || read("skip"));
      preference = read("mode");
      audience = restoreChoices();
      collapse(null, false);
      resume = false;
      actions.replaceChildren();
      message.textContent = "";
    }
    schedule();
  });
  video?.addEventListener("play", () => {
    if (!panel.hidden) collapse(null, false);
    schedule();
  });
  video?.addEventListener("pause", schedule);
  document.addEventListener("fullscreenchange", schedule);
  const menuToggle = document.querySelector(".pub-burger");
  if (menuToggle) new MutationObserver(schedule).observe(menuToggle, { attributes: true, attributeFilter: ["aria-expanded"] });
  update();
})();
