// Browser adapter for the floating assistant. No chat requests, storage or automatic retries.
// Recognition can use the browser vendor's speech service. Only the UI's Record action starts it.
(() => {
  "use strict";
  const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
  const synth = window.speechSynthesis;
  const limitSeconds = 60;

  function capture(language, events) {
    let recognition, recorder, stream;
    let cancelled = false;
    let finishing = false;
    let transcript = "";
    let ticker, timeout;
    const chunks = [];

    function releaseMic() {
      clearInterval(ticker);
      if (recorder?.state === "recording") recorder.stop();
      stream?.getTracks().forEach(track => track.stop());
      stream = null;
    }

    function cancel() {
      if (cancelled) return;
      cancelled = true;
      clearTimeout(timeout);
      recognition?.abort();
      releaseMic();
      chunks.length = 0;
    }

    function fail(reason) {
      if (cancelled) return;
      cancel();
      events.error(reason);
    }

    function finish() {
      if (cancelled || finishing || !recognition) return;
      finishing = true;
      events.processing();
      // Some providers never send an end event after losing their connection.
      timeout = setTimeout(() => fail("network"), 8000);
      try { recognition.stop(); } catch { fail("network"); }
      releaseMic();
    }

    async function start() {
      let recordingReady = Promise.resolve();
      try {
        recognition = new Recognition();
        recognition.lang = language;
        recognition.continuous = true;
        recognition.interimResults = true;
        recognition.onstart = () => {
          if (cancelled || finishing) return;
          clearTimeout(timeout);
          const began = performance.now();
          events.listening();
          ticker = setInterval(() => {
            const seconds = Math.floor((performance.now() - began) / 1000);
            events.tick(seconds);
            if (seconds >= limitSeconds) finish();
          }, 250);
        };
        recognition.onresult = event => {
          if (cancelled) return;
          // Interim hypotheses replace earlier words. Rebuild the draft from the complete list.
          transcript = Array.from(event.results, result => result[0].transcript.trim()).join(" ").trim();
          events.words(transcript);
        };
        recognition.onerror = event => fail(event.error);
        recognition.onend = async () => {
          if (cancelled) return;
          clearTimeout(timeout);
          finishing = true;
          events.processing();
          releaseMic();
          // The final audio packet is delivered after stop(). Never hold up dictation for preview.
          await Promise.race([recordingReady, new Promise(resolve => setTimeout(resolve, 1200))]);
          if (cancelled) return;
          const audio = chunks.length ? new Blob(chunks, {type: chunks[0].type}) : null;
          cancelled = true;
          chunks.length = 0;
          events.review(transcript, audio);
        };

        // The recording only supplies the optional, in-memory listen-back control.
        if (window.MediaRecorder && navigator.mediaDevices?.getUserMedia) {
          stream = await navigator.mediaDevices.getUserMedia({ audio: true });
          // A permission prompt can outlive a dismissed assistant.
          if (cancelled) { releaseMic(); return; }
          try {
            recorder = new MediaRecorder(stream);
            recorder.ondataavailable = event => {
              if (!cancelled && event.data.size) chunks.push(event.data);
            };
            recordingReady = new Promise(resolve => {
              recorder.onstop = resolve;
              recorder.onerror = resolve;
            });
            recorder.start();
          } catch {
            releaseMic();
            recordingReady = Promise.resolve();
          }
        }
        timeout = setTimeout(() => fail("network"), 15000);
        recognition.start();
      } catch (error) {
        fail(error.name === "NotAllowedError" ? "not-allowed" : "audio-capture");
      }
    }
    start();
    return { finish, cancel };
  }

  // Small phrases avoid long-utterance cutoffs. Pause remembers a word boundary even on
  // mobile engines where native pause acts like cancel. At worst one phrase repeats.
  function speak(text, language, update) {
    const voices = synth.getVoices();
    const matching = voices.filter(v => v.lang.split(/[-_]/)[0] === language.slice(0, 2));
    const voice = matching.find(v => v.localService && v.lang === language)
      || matching.find(v => v.localService) || matching.find(v => v.lang === language) || matching[0];
    let remaining = text;
    let current = null;
    let boundary = 0;
    let watchdog;
    function stop() {
      clearTimeout(watchdog);
      if (!current) return;
      current = null;
      synth.cancel();
    }
    function next() {
      const phrase = remaining.match(/^[\s\S]{1,160}(?:\s|$)/)?.[0] || remaining.slice(0, 160);
      const utterance = new SpeechSynthesisUtterance(phrase);
      current = utterance;
      boundary = 0;
      utterance.lang = voice?.lang || language;
      if (voice) utterance.voice = voice;
      utterance.onboundary = event => {
        if (current === utterance && event.charIndex < phrase.length) boundary = event.charIndex;
      };
      utterance.onstart = () => {
        if (current === utterance) update("speaking");
      };
      utterance.onend = () => {
        if (current !== utterance) return;
        clearTimeout(watchdog);
        current = null;
        remaining = remaining.slice(phrase.length);
        if (remaining) next();
        else update("done");
      };
      utterance.onerror = () => {
        if (current !== utterance) return;
        clearTimeout(watchdog);
        current = null;
        update("error");
      };
      watchdog = setTimeout(() => { stop(); update("error"); }, 45000);
      try { synth.speak(utterance); } catch { utterance.onerror(); }
    }
    function pause() {
      if (!current) return;
      remaining = remaining.slice(boundary);
      stop();
      update("paused");
    }
    if (voices.length && !voice) update("error");
    else next();
    return { pause, resume: next, stop };
  }

  window.OrbitChatSpeech = Object.freeze({
    canCapture: Boolean(Recognition && window.isSecureContext),
    canSpeak: Boolean(synth && window.SpeechSynthesisUtterance),
    capture, speak
  });
})();
