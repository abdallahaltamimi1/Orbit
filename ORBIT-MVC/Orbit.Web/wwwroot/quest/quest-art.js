/* ORBIT Quest preview: how pictures and the mascot are shown.
   Planets, ships, medals and icons are 3D models rendered to pictures (tools/quest-art).
   The mascot "Orbi" is the approved ORBIT robot; its transparent clips come from shared/orbit-ai-guide, unchanged. */
(() => {
  'use strict';
  const Q = window.Quest;
  const robot = '/shared/orbit-ai-guide/assets/';
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;

  const scenery = { "land-speaking": "land-reading", "land-writing": "land-spelling", "land-mixed": "land-algebra" };
  Q.art = (name, className = '', alt = '') => `<img class="q-art ${className}" src="/quest/art/${scenery[name] || name}.webp" alt="${alt}" draggable="false" />`;

  // What the mascot does in each moment: [clip, still picture]
  const moves = {
    idle: ['idle', 'idle'], welcome: ['welcome', 'welcome'], ready: ['wave', 'wave'], think: ['thinking', 'thinking'],
    celebrate: ['celebrate', 'celebrate'], complete: ['celebrate', 'celebrate'], encourage: ['speaking', 'speaking'], discover: ['pointing', 'pointing']
  };
  const media = (state) => {
    const [clip, still] = moves[state];
    return calm ? `<img src="${robot}stills/${still}.webp" alt="" />`
      : `<video src="${robot}clips/${clip}.webm" poster="${robot}stills/${still}.webp" autoplay muted loop playsinline aria-hidden="true"></video>`;
  };
  Q.orbi = (state = 'idle') => `<span class="orbi" data-state="${state}">${media(state)}</span>`;
  Q.setOrbi = (node, state) => {
    if (node.dataset.state === state) return;
    node.dataset.state = state;
    node.innerHTML = media(state);
  };

  const icon = (path) => `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="${path}" fill="currentColor"/></svg>`;
  Q.lock = icon('M7 10V8a5 5 0 0 1 10 0v2h1a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zm2 0h6V8a3 3 0 0 0-6 0z');
  Q.speaker = icon('M3 9v6h4l5 5V4L7 9zm13.500 3a4.500 4.500 0 0 0-2.500-4v8a4.500 4.500 0 0 0 2.500-4zM14 3.200v2.100a7 7 0 0 1 0 13.400v2.100a9 9 0 0 0 0-17.600z');
  Q.tick = icon('M9.500 17.500 4 12l2.100-2.100 3.400 3.400 8.400-8.400L20 7z');
})();

/* ---------- Turning planets: one small WebGL globe shared by every planet on screen, under a still ring picture ---------- */
(() => {
  'use strict';
  const Q = window.Quest;
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const air = { math: [1, 0.77, 0.56], lang: [0.8, 0.73, 1] };

  Q.globe = (world, className = '') => `<span class="q-globe ${className}" data-world="${world}"><img class="q-still" src="/quest/art/planet-${world}.webp" alt="" />
    <canvas width="480" height="480" aria-hidden="true"></canvas><img class="q-ringart" src="/quest/art/ring-${world}.webp" alt="" /></span>`;

  if (calm) return;
  const source = document.createElement('canvas');
  source.width = source.height = 480;
  const gl = source.getContext('webgl', { premultipliedAlpha: true });
  if (!gl) return; // The still picture stays.

  const shader = (type, code) => { const s = gl.createShader(type); gl.shaderSource(s, code); gl.compileShader(s); return s; };
  const program = gl.createProgram();
  gl.attachShader(program, shader(gl.VERTEX_SHADER, 'attribute vec2 a; varying vec2 p; void main(){ p = a * 1.6; gl_Position = vec4(a, 0., 1.); }'));
  gl.attachShader(program, shader(gl.FRAGMENT_SHADER, `
    precision mediump float;
    varying vec2 p; uniform float spin; uniform vec3 air; uniform sampler2D land, sky;
    mat2 turn(float a){ return mat2(cos(a), -sin(a), sin(a), cos(a)); }
    vec2 place(vec3 n, float a){ n.xz = turn(a) * n.xz; return vec2(atan(n.z, -n.x) / 6.2831853, acos(clamp(n.y, -1., 1.)) / 3.1415927); }
    void main(){
      float r = length(p);
      if (r > 1.) { float halo = pow(clamp((1.11 - r) / .11, 0., 1.), 2.) * .75; gl_FragColor = vec4(air * halo, halo); return; }
      vec3 v = vec3(p, sqrt(1. - r * r)), n = v;
      n.yz = turn(-.35) * n.yz; n.xy = turn(.15) * n.xy;
      vec3 colour = texture2D(land, place(n, spin)).rgb;
      vec4 cloud = texture2D(sky, place(n, spin * 1.25 + 1.3));
      colour = mix(colour, vec3(1.), cloud.a * .85);
      colour *= .5 + .68 * max(dot(v, normalize(vec3(-.5, .55, .65))), 0.);
      colour = mix(colour, air, pow(1. - v.z, 2.2) * .75);
      gl_FragColor = vec4(colour, 1.);
    }`));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return;
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  const at = (name) => gl.getUniformLocation(program, name);
  gl.uniform1i(at('land'), 0);
  gl.uniform1i(at('sky'), 1);

  const texture = (url) => new Promise((done) => {
    const image = new Image();
    image.onload = () => {
      const t = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, t);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      done(t);
    };
    image.src = url;
  });
  const worlds = {};
  const load = (world) => {
    if (worlds[world] !== undefined) return worlds[world];
    worlds[world] = null;
    Promise.all(['surface', 'clouds'].map((layer) => texture(`/quest/art/tex-${world}-${layer}.webp`))).then((maps) => { worlds[world] = maps; });
    return null;
  };

  let last = 0;
  (function frame(now = 0) {
    requestAnimationFrame(frame);
    if (now - last < 32 || document.hidden || document.querySelector('#q-layer:not(:empty)')) return;
    const step = Math.min(0.1, (now - last) / 1000);
    last = now;
    document.querySelectorAll('.q-globe').forEach((node) => {
      const world = node.dataset.world, maps = load(world);
      if (!maps || (calm && node.classList.contains('is-live'))) return;
      // A chosen planet spins up, then settles.
      node.boost = node.classList.contains('is-picked') ? 6 : (node.boost || 0) * 0.92;
      node.angle = (node.angle || (world === 'math' ? 2 : 5)) + step * (0.22 + node.boost);
      maps.forEach((map, i) => { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, map); });
      gl.uniform1f(at('spin'), node.angle);
      gl.uniform3fv(at('air'), air[world]);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      const context = node.querySelector('canvas').getContext('2d');
      context.clearRect(0, 0, 480, 480);
      context.drawImage(source, 0, 0);
      node.classList.add('is-live');
    });
  })();
})();

/* ---------- Little bursts of light, and a robot that answers when you poke it ---------- */
(() => {
  'use strict';
  const Q = window.Quest;
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const colours = ['sun', 'orbi', 'rose', 'leaf', 'lang', 'math'];

  Q.burst = (target, count = 18, reach = 90) => {
    if (calm || !target?.isConnected) return;
    const box = target.getBoundingClientRect(), x = box.left + box.width / 2, y = box.top + box.height / 2;
    for (let i = 0; i < count; i++) {
      const bit = document.createElement('i');
      bit.className = 'q-spark' + (i % 3 ? '' : ' is-star');
      bit.style.cssText = `left:${x}px;top:${y}px;background:var(--quest-${colours[i % colours.length]})`;
      document.body.append(bit);
      const angle = (i / count) * Math.PI * 2 + Math.random() * 0.4, far = reach * (0.6 + Math.random() * 0.7);
      const run = bit.animate([
        { transform: 'translate(-50%,-50%) scale(.3)', opacity: 1 },
        { transform: `translate(calc(-50% + ${Math.cos(angle) * far}px), calc(-50% + ${Math.sin(angle) * far}px)) scale(1.2) rotate(140deg)`, opacity: 1, offset: 0.7 },
        { transform: `translate(calc(-50% + ${Math.cos(angle) * far * 1.15}px), calc(-50% + ${Math.sin(angle) * far * 1.15 + 20}px)) scale(0) rotate(220deg)`, opacity: 0 }
      ], { duration: 650 + Math.random() * 300, easing: 'cubic-bezier(.15,.7,.3,1)' });
      run.onfinish = () => bit.remove();
      setTimeout(() => bit.remove(), 1400);
    }
  };

  const tricks = ['wave', 'celebrate', 'pointing', 'speaking'];
  const clips = { wave: 'ready', celebrate: 'celebrate', pointing: 'discover', speaking: 'encourage' };
  let turn = 0;
  document.addEventListener('click', (e) => {
    const robot = e.target.closest('.orbi');
    if (!robot || robot.dataset.busy) return;
    const before = robot.dataset.state, bubble = robot.parentElement.querySelector('.q-bubble'), words = bubble?.textContent;
    robot.dataset.busy = '1';
    Q.setOrbi(robot, clips[tricks[turn++ % tricks.length]]);
    Q.burst(robot, 10, 70);
    if (bubble) bubble.textContent = Q.pick('tap');
    setTimeout(() => {
      delete robot.dataset.busy;
      if (!robot.isConnected) return;
      Q.setOrbi(robot, before);
      if (bubble) bubble.textContent = words;
    }, 2400);
  });
})();
