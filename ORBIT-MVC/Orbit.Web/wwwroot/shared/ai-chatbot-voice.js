// Voice is a draft editor and an on-demand reader. Only the original composer submits
// messages, so authorization, confirmation cards and navigation stay with the existing chat.
(() => {
  "use strict";
  const root = document.querySelector("#orbit-chat");
  const speech = window.OrbitChatSpeech;
  if (!root || !speech || root.querySelector("[data-voice=mic]")) return;
  const form = root.querySelector("#oc-form");
  const input = root.querySelector("#oc-input");
  const messages = root.querySelector("#oc-messages");
  const pending = root.querySelector("#oc-stop");
  const arabic = document.documentElement.lang.toLowerCase().startsWith("ar");
  const label = (ar, en) => arabic ? ar : en;
  let language = arabic ? "ar-JO" : "en-US";
  let session, preview, previewUrl, reader, activePlayer;

  const paths = {
    mic: "M9 5a3 3 0 0 1 6 0v7a3 3 0 0 1-6 0z M5 11v1a7 7 0 0 0 14 0v-1 M12 19v3 M9 22h6",
    listen: "M3 9h4l5-4v14l-5-4H3z M16 9q3 3 0 6 M19 6q6 6 0 12",
    pause: "M8 5v14 M16 5v14",
    resume: "M6 4l13 8-13 8z",
    stop: "M5 5h14v14H5z",
    replay: "M3 4v6h6 M3 10a9 9 0 1 1 2 8"
  };

  function element(tag, className, text) {
    const node = document.createElement(tag);
    node.className = className;
    if (text) node.textContent = text;
    return node;
  }

  function button(action, title, onClick) {
    const node = element("button", "oc-v-btn");
    node.type = "button";
    node.dataset.voice = action;
    node.title = title;
    node.setAttribute("aria-label", title);
    if (paths[action]) {
      const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
      const path = document.createElementNS(svg.namespaceURI, "path");
      path.setAttribute("d", paths[action]);
      svg.setAttribute("viewBox", "0 0 24 24");
      svg.setAttribute("aria-hidden", "true");
      svg.append(path);
      node.append(svg);
    } else node.textContent = title;
    node.addEventListener("click", onClick);
    return node;
  }

  const tray = element("div", "oc-voice");
  tray.id = "oc-voice";
  tray.hidden = true;
  form.querySelector(".oc-row").before(tray);
  const mic = button("mic", label("الإدخال الصوتي", "Voice input"), () => {
    if (tray.hidden) chooseLanguage();
    else dismiss();
  });
  mic.setAttribute("aria-controls", tray.id);
  mic.setAttribute("aria-expanded", "false");
  input.after(mic);

  function dismiss(focus = true) {
    if (tray.dataset.phase === "error" && !tray.hidden) stopReading();
    session?.cancel();
    session = null;
    if (preview) {
      preview.pause();
      preview.removeAttribute("src");
      preview.load();
      URL.revokeObjectURL(previewUrl);
      preview = previewUrl = null;
    }
    tray.replaceChildren();
    if (!tray.hidden) tray.hidden = true;
    mic.setAttribute("aria-expanded", "false");
    if (focus) mic.focus();
  }

  const cancelButton = () => button("cancel", label("إلغاء", "Cancel"), () => dismiss());
  function render(state, title, ...controls) {
    const status = element("div", "oc-v-status", title);
    status.setAttribute("role", state === "error" ? "alert" : "status");
    tray.dataset.phase = state;
    tray.replaceChildren(status, ...controls);
    tray.hidden = false;
    mic.setAttribute("aria-expanded", "true");
    return status;
  }

  function reportError(code) {
    const failure = {
      "not-allowed": label("السماح بالميكروفون مطلوب. يمكنك الكتابة بدلاً من ذلك.", "Allow microphone access or type your message."),
      "service-not-allowed": label("خدمة الإملاء غير متاحة. يمكنك الكتابة.", "Dictation is blocked. You can still type."),
      "language-not-supported": label("اختر لغة أخرى أو اكتب رسالتك.", "Choose another language or type your message."),
      "no-speech": code === "no-speech" && (window.OrbitPersonality?.phrase("silent") || label("لم نسمع صوتاً. حاول مجدداً أو اكتب رسالتك.", "No speech detected. Try again or type.")),
      "network": label("تعذّر الاتصال بخدمة الإملاء. يمكنك الكتابة.", "Dictation could not connect. You can still type.")
    };
    const retry = button("retry", label("إعادة المحاولة", "Retry"), chooseLanguage);
    render("error", failure[code] || label("تعذّر الإملاء. يمكنك الكتابة.", "Dictation unavailable. You can still type."), retry, cancelButton());
    if (code === "no-speech" && speech.canSpeak && window.OrbitPersonality) {
      const line = failure[code];
      tray.append(button("listen", label("استمع", "Listen"), () => {
        stopReading();
        reader = speech.speak(line, /[ء-ي]/.test(line) ? "ar-JO" : "en-US", () => {});
      }));
    }
    retry.focus();
  }

  function chooseLanguage() {
    dismiss(false);
    stopReading();
    if (!speech.canCapture) {
      render("error", label("الإملاء غير متاح في هذا المتصفح. اكتب رسالتك.", "Dictation unavailable here. Type your message instead."), cancelButton());
      input.focus();
      return;
    }
    const select = element("select", "oc-v-lang");
    select.setAttribute("aria-label", label("لغة الإملاء", "Dictation language"));
    select.add(new Option("العربية (الأردن)", "ar-JO"));
    select.add(new Option("العربية (السعودية)", "ar-SA"));
    select.add(new Option("English", "en-US"));
    select.value = language;
    const record = button("record", label("تسجيل", "Record"), () => {
      language = select.value;
      recordDraft();
    });
    render("ready", label("قد يعالج المتصفح صوتك عبر الإنترنت. التسجيل مؤقت ولمدة دقيقة.", "Your browser may process speech online. Temporary recording, up to 1 minute."), select, record, cancelButton());
    record.focus();
  }

  function recordDraft() {
    stopReading();
    const cancel = cancelButton();
    render("processing", label("بانتظار الميكروفون…", "Waiting for microphone…"), cancel);
    cancel.focus();
    const draft = element("div", "oc-v-draft");
    draft.dir = "auto";
    const duration = element("span", "oc-v-time", "0:00");
    duration.dir = "ltr";
    const wave = element("span", "oc-v-wave");
    wave.setAttribute("aria-hidden", "true");
    for (let i = 0; i < 7; i++) wave.append(document.createElement("i"));

    session = speech.capture(language, {
      listening() {
        const finish = button("finish", label("إيقاف", "Stop recording"), () => session.finish());
        render("listening", label("أستمع الآن", "Listening"), wave, duration, finish, cancel, draft);
        finish.focus();
      },
      words(text) {
        draft.textContent = text;
        draft.scrollTop = draft.scrollHeight;
      },
      tick(seconds) {
        duration.textContent = Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
      },
      processing() {
        render("processing", window.OrbitPersonality?.phrase("processing") || label("جارٍ تحويل الصوت إلى نص…", "Transcribing…"), cancel, draft);
        cancel.focus();
      },
      review: reviewDraft,
      error: reportError
    });
  }

  function reviewDraft(text, audio) {
    const title = (!text && window.OrbitPersonality?.phrase("silent")) || label("راجع النص قبل إضافته", "Review transcription");
    const editor = element("textarea", "oc-v-editor");
    editor.value = text;
    editor.dir = "auto";
    editor.rows = 2;
    editor.setAttribute("aria-label", title);
    editor.placeholder = label("لم نسمع كلمات واضحة. اكتب هنا.", "No clear speech. Type here.");
    const note = element("div", "oc-v-note");
    note.setAttribute("role", "status");
    const insert = button("insert", label("إضافة النص", "Use text"), () => {
      const next = [input.value, editor.value.trim()].filter(Boolean).join(" ");
      if (input.maxLength >= 0 && next.length > input.maxLength) {
        note.textContent = label("اختصر النص ليتسع في الرسالة.", "Shorten the text to fit the message.");
        editor.focus();
        return;
      }
      dismiss(false);
      input.value = next;
      input.dispatchEvent(new Event("input", { bubbles: true }));
      input.focus();
    });
    function validate() { insert.disabled = !editor.value.trim(); }
    editor.addEventListener("input", validate);
    validate();
    render("review", title, editor, note, insert, button("retry", label("إعادة", "Retry"), chooseLanguage), cancelButton());
    if (audio) {
      preview = element("audio", "oc-v-audio");
      preview.controls = true;
      preview.controlsList?.add("nodownload");
      preview.setAttribute("aria-label", label("سماع التسجيل", "Preview recording"));
      preview.addEventListener("play", stopReading);
      preview.addEventListener("error", event => {
        if (event.target === preview) note.textContent = label("المعاينة الصوتية غير متاحة.", "Audio preview unavailable.");
      });
      previewUrl = URL.createObjectURL(audio);
      preview.src = previewUrl;
      editor.before(preview);
    } else note.textContent = label("المعاينة الصوتية غير متاحة.", "Audio preview unavailable.");
    editor.focus();
  }

  function stopReading() {
    reader?.stop();
    reader = null;
    activePlayer?.reset();
    activePlayer = null;
  }

  function addReader(message) {
    if (!message.matches(".oc-msg.ai:not(.error):not([data-typing])")) return;
    const bubble = message.querySelector(".oc-bubble:not(.oc-typing)");
    if (!bubble || message.querySelector(".oc-v-player")) return;
    // Only speak answer prose. Do not read action cards, hidden citations, record tables or controls.
    const copy = bubble.cloneNode(true);
    copy.querySelectorAll("button, [hidden], [aria-hidden=true], details, table").forEach(node => node.remove());
    copy.querySelectorAll("p, li, br, h3, h4").forEach(node => node.after("\n"));
    const text = copy.textContent.trim();
    if (!text) return;
    const arabicLetters = text.match(/[ء-ي]/g)?.length || 0;
    const englishLetters = text.match(/[A-Za-z]/g)?.length || 0;
    const language = arabicLetters > englishLetters || (arabicLetters === englishLetters && arabic)
      ? "ar-JO" : "en-US";
    const player = element("div", "oc-v-player");
    const status = element("span", "oc-v-label");
    status.setAttribute("role", "status");
    const listen = button("listen", label("استمع للإجابة", "Read answer aloud"), play);
    const pause = button("pause", label("إيقاف مؤقت", "Pause"), () => reader.pause());
    const resume = button("resume", label("متابعة", "Resume"), () => reader.resume());
    const replay = button("replay", label("إعادة التشغيل", "Replay"), play);
    const stop = button("stop", label("إيقاف القراءة", "Stop reading"), () => { stopReading(); listen.focus(); });
    player.append(listen, pause, resume, replay, stop, status);

    function state(value) {
      const focused = player.contains(document.activeElement);
      const playing = value === "speaking" || value === "starting";
      const paused = value === "paused";
      listen.hidden = playing || paused || value === "done";
      pause.hidden = !playing;
      resume.hidden = !paused;
      replay.hidden = !playing && !paused && value !== "done";
      stop.hidden = !playing && !paused;
      status.textContent = ({
        starting: label("جارٍ التحضير…", "Preparing…"),
        speaking: label("جارٍ القراءة", "Speaking"),
        paused: label("متوقف مؤقتاً", "Paused"),
        error: label("القراءة الصوتية غير متاحة.", "Read-aloud unavailable."),
        done: label("إعادة الاستماع", "Replay")
      })[value] || "";
      if (focused) player.querySelector("button:not([hidden])").focus({ preventScroll:true });
    }

    function play() {
      stopReading();
      preview?.pause();
      if (!speech.canSpeak) { state("error"); return; }
      activePlayer = { element: player, reset: () => state("idle") };
      state("starting");
      const prefix = message.querySelector(".op-line")?.textContent;
      reader = speech.speak(prefix ? prefix + " " + text : text, language, state);
    }
    state("idle");
    bubble.after(player);
  }

  function reset() {
    dismiss(false);
    stopReading();
  }
  function sync() {
    const unavailable = root.dataset.state !== "open" || form.hidden || input.readOnly || !pending.hidden;
    mic.disabled = unavailable;
    if (unavailable && (!tray.hidden || activePlayer)) reset();
    const capturing = ["listening", "processing"].includes(tray.dataset.phase) && !tray.hidden;
    messages.querySelectorAll("[data-voice=listen], [data-voice=replay]").forEach(btn => btn.disabled = capturing);
  }
  // Observe the rendered assistant only. No wrapping fetch, key handling or submit interception.
  new MutationObserver(records => {
    for (const record of records) {
      for (const node of record.addedNodes) if (node.nodeType === 1) addReader(node);
    }
    if (activePlayer && !activePlayer.element.isConnected) stopReading();
  }).observe(messages, { childList:true });
  messages.querySelectorAll(".oc-msg.ai").forEach(addReader);
  const observer = new MutationObserver(sync);
  for (const node of [root, form, input, pending, tray]) {
    observer.observe(node, { attributes:true, attributeFilter:["data-state", "hidden", "readonly", "data-phase"] });
  }
  root.querySelector('[data-oc="new"]').addEventListener("click", reset);
  window.addEventListener("pagehide", reset);
  document.addEventListener("visibilitychange", () => { if (document.hidden) reset(); });
  sync();
})();
