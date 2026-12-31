/* Speech practice is optional. Keep the recording in this card only. Never submit audio or transcripts. */
(() => {
  'use strict';
  const Q = window.Quest, tx = Q.tx;
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const button = (text, name = 'g-replay') => {
    const b = Q.el('button', name);
    b.type = 'button';
    b.textContent = tx(text);
    return b;
  };

  Q.voice = (q, box) => {
    const model = q.repeat || q.say;
    if (!model) return () => {};
    const panel = Q.el('div', 'g-voice');
    const status = Q.el('p', 'g-voice-note');
    status.setAttribute('role', 'status');
    const listen = button(['استمع', 'Listen'], 'g-listen');
    listen.insertAdjacentHTML('afterbegin', Q.speaker);
    const wave = Q.el('span', 'g-wave');
    wave.setAttribute('aria-hidden', 'true');
    for (let i = 0; i < 9; i++) {
      const bar = Q.el('i');
      bar.style.animationDelay = (-i * 0.13) + 's';
      wave.append(bar);
    }
    listen.append(wave);
    const slow = button(['ببطء', 'Slow']);
    panel.append(listen, slow, status);
    box.append(panel);

    let disposed = false, voice, alarm, recognition, stream, recorder, context, frame, cutoff, player, url;
    const synth = window.speechSynthesis;
    function silence() {
      clearTimeout(alarm);
      if (voice) {
        voice.onstart = voice.onend = voice.onerror = null;
        synth.cancel();
        voice = null;
      }
      player?.pause();
      panel.classList.remove('playing');
    }
    function unavailable() {
      silence();
      status.textContent = Q.t('noVoice') + ' ' + (q.repeat ? '' : q.fallback);
    }
    function play(rate) {
      silence();
      if (!synth || !window.SpeechSynthesisUtterance) return unavailable();
      status.textContent = '';
      try {
        voice = new SpeechSynthesisUtterance(model);
        voice.lang = 'en-US';
        voice.rate = rate;
        const local = synth.getVoices().find(v => v.localService && /^en[-_]/i.test(v.lang));
        if (local) voice.voice = local;
        voice.onstart = () => {
          clearTimeout(alarm);
          panel.classList.add('playing');
          listen.childNodes[1].textContent = tx(['أعد الاستماع', 'Replay']);
        };
        voice.onend = silence;
        voice.onerror = unavailable;
        alarm = setTimeout(unavailable, 5000);
        synth.speak(voice);
      } catch { unavailable(); }
    }
    listen.onclick = () => play(1);
    slow.onclick = () => play(0.65);
    if (!synth || !window.SpeechSynthesisUtterance) unavailable();

    function release() {
      clearTimeout(cutoff);
      cancelAnimationFrame(frame);
      stream?.getTracks().forEach(track => track.stop());
      stream = null;
      if (context) context.close().catch(() => {});
      context = null;
    }
    function clearClip() {
      player?.pause();
      if (url) URL.revokeObjectURL(url);
      url = player = null;
    }
    if (q.repeat) {
      const practice = Q.el('div', 'g-pronounce');
      const record = button('', 'g-record');
      const idle = () => {
        record.innerHTML = '<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><rect x="9" y="2" width="6" height="13" rx="3"/><path d="M5 11a7 7 0 0 0 14 0M12 18v4m-4 0h8"/></svg>';
        record.append(tx(['تدرّب بصوتك', 'Speak']));
      };
      idle();
      const replay = button(['صوتي', 'My voice']);
      replay.hidden = true;
      const meter = Q.el('canvas', 'g-meter');
      meter.width = 200;
      meter.height = 52;
      meter.hidden = true;
      meter.setAttribute('aria-hidden', 'true');
      const hint = Q.el('p', 'g-hint');
      hint.textContent = tx(['اختياري · يبقى التسجيل على جهازك ولا يؤثر على النقاط.', 'Optional · Your recording stays on this device and does not affect XP.']);
      const feedback = Q.el('p', 'g-voice-note');
      feedback.setAttribute('role', 'status');
      practice.append(record, meter, replay, hint, feedback);
      panel.after(practice);
      const fallback = () => { feedback.textContent = Q.t('micUnavailable'); };
      const compare = () => tx(['قارن صوتك بالمثال. لا يتوفر تقييم النطق.', 'Compare your voice with the model. Pronunciation scoring is unavailable.']);
      const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
      function analyse() {
        if (calm || !window.AudioContext) return;
        try {
          context = new AudioContext();
          const analyser = context.createAnalyser();
          analyser.fftSize = 512;
          context.createMediaStreamSource(stream).connect(analyser);
          const data = new Uint8Array(analyser.fftSize);
          const pen = meter.getContext('2d');
          meter.hidden = false;
          pen.strokeStyle = getComputedStyle(record).color;
          pen.lineWidth = 3;
          function draw() {
            analyser.getByteTimeDomainData(data);
            pen.clearRect(0, 0, 200, 52);
            pen.beginPath();
            for (let i = 0; i < 200; i++) pen.lineTo(i, 26 + (data[i * 2] - 128) * 0.65);
            pen.stroke();
            frame = requestAnimationFrame(draw);
          }
          draw();
        } catch { meter.hidden = true; }
      }
      function transcribe() {
        // A browser may use remote recognition by default. Require explicit local mode.
        if (!Recognition || !('processLocally' in Recognition.prototype)) return;
        try {
          const engine = recognition = new Recognition();
          engine.processLocally = true;
          if (!engine.processLocally) return;
          engine.lang = 'en-US';
          engine.onresult = e => {
            if (disposed || engine !== recognition || !e.results[0]?.isFinal) return;
            const heard = e.results[0][0].transcript;
            const words = s => s.toLowerCase().match(/[a-z']+/g) || [];
            const actual = words(heard);
            const missed = words(model).find((word, i) => word !== actual[i]);
            feedback.textContent = tx(['سمعت: ', 'Heard: ']) + heard + ' · ' +
              (missed ? tx(['تدرّب على ', 'Practice ']) + missed :
                actual.length === words(model).length ? tx(['تطابقت الكلمات. هذا ليس تقييماً للنطق.', 'Words matched. No pronunciation score.']) : compare());
          };
          engine.onerror = () => { if (!disposed && recognition === engine) feedback.textContent = compare(); };
          engine.start();
        } catch { recognition = null; }
      }
      function stop() {
        if (recorder?.state === 'recording') recorder.stop();
        try { recognition?.stop(); } catch { /* already ended */ }
        release();
        meter.hidden = true;
        record.classList.remove('is-recording');
        idle();
        listen.disabled = slow.disabled = false;
        if (!feedback.textContent) feedback.textContent = compare();
      }
      replay.onclick = () => {
        silence();
        player.currentTime = 0;
        player.play().catch(fallback);
      };
      if (!navigator.mediaDevices?.getUserMedia || !window.MediaRecorder) {
        record.disabled = true;
        fallback();
      }
      record.onclick = async () => {
        if (stream) return stop();
        silence();
        clearClip();
        recognition?.abort();
        recognition = null;
        replay.hidden = true;
        record.disabled = listen.disabled = slow.disabled = true;
        feedback.textContent = tx(['بانتظار إذن الميكروفون…', 'Waiting for microphone permission…']);
        try {
          stream = await navigator.mediaDevices.getUserMedia({audio: true});
          if (disposed) return release();
          feedback.textContent = '';
          const capture = recorder = new MediaRecorder(stream);
          capture.ondataavailable = e => {
            if (disposed || capture !== recorder || !e.data.size) return;
            url = URL.createObjectURL(e.data);
            player = new Audio(url);
            replay.hidden = false;
          };
          capture.onerror = () => { stop(); fallback(); };
          capture.start();
          analyse();
          transcribe();
          record.classList.add('is-recording');
          record.textContent = Q.t('stopRecord');
          cutoff = setTimeout(stop, 9000);
        } catch {
          stop();
          fallback();
        } finally { record.disabled = false; }
      };
      if (q.tip) hint.textContent += ' ' + q.tip;
    }
    return () => {
      disposed = true;
      silence();
      if (recorder?.state === 'recording') recorder.stop();
      recognition?.abort();
      release();
      clearClip();
    };
  };
})();
