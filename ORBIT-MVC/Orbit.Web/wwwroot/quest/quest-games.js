/* Render answer controls. Student missions send only the selected value to the server. */
(() => {
  'use strict';
  const Q = window.Quest;

  Q.el = (tag, className, html) => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (html !== undefined) node.innerHTML = html;
    return node;
  };
  const el = Q.el;
  const shuffle = (list) => {
    const copy = [...list];
    for (let i = copy.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [copy[i], copy[j]] = [copy[j], copy[i]]; }
    // A puzzle that starts solved is no puzzle.
    return copy.length > 1 && copy.every((item, i) => item === list[i]) ? copy.reverse() : copy;
  };
  // A value such as "img:sun" is a picture instead of a word.
  const plain = (value) => Q.tx(value).replace('img:', '');
  const button = (className, text) => {
    const node = el('button', className);
    node.type = 'button';
    node.textContent = text;
    node.dir = /^[0-9]/.test(text) ? 'ltr' : 'auto';
    return node;
  };
  const single = (buttons, onPick) => buttons.forEach((item, i) => item.addEventListener('click', () => {
    buttons.forEach((other) => other.setAttribute('aria-pressed', String(other === item)));
    onPick(i);
  }));

  function speak(text, box, control) {
    if (!window.speechSynthesis) { box.append(el('p', 'g-hint', Q.t('noVoice'))); return; }
    speechSynthesis.cancel();
    const voice = new SpeechSynthesisUtterance(text);
    voice.lang = 'en-US';
    voice.rate = 0.85;
    control?.classList.add('is-playing');
    voice.onend = voice.onerror = () => control?.classList.remove('is-playing');
    speechSynthesis.speak(voice);
  }

  const renderers = {
    write(q, box, ready) {
      const wrap = el('label', 'g-writing');
      const prompt = el('span', 'g-hint', Q.tx(['اكتب بالإنجليزية', 'Write in English']));
      const input = el('input', 'g-write-input');
      input.dir = 'ltr'; input.lang = 'en'; input.maxLength = 160;
      input.type = 'text'; input.autocomplete = 'off'; input.autocapitalize = 'none'; input.spellcheck = false;
      input.setAttribute('aria-label', Q.tx(q.q));
      input.addEventListener('input', () => ready(input.value.trim().length > 0));
      wrap.append(prompt, input); box.append(wrap);
      const normalize = (value) => value.toLowerCase().trim().replace(/[.,!?']/g, '').replace(/\s+/g, ' ');
      return { answer: () => input.value.trim(), check: () => q.answers.some(answer => normalize(answer) === normalize(input.value)), solution: q.answers?.[0], picked: () => input };
    },

    number(q, box, ready) {
      const wrap = el('div', 'g-number-entry');
      wrap.dir = 'ltr';
      const input = el('input', 'g-number-input');
      input.type = 'text'; input.inputMode = 'numeric'; input.autocomplete = 'off'; input.maxLength = 8;
      input.setAttribute('aria-label', Q.tx(q.q));
      const keys = el('div', 'g-number-keys');
      for (const key of ['1','2','3','4','5','6','7','8','9','⌫','0','C']) {
        const node = button('g-number-key', key);
        node.setAttribute('aria-label', key === '⌫' ? Q.t('deleteDigit') : key === 'C' ? Q.t('clearDigits') : key);
        node.addEventListener('click', () => {
          if (key === 'C') input.value = '';
          else if (key === '⌫') input.value = input.value.slice(0, -1);
          else if (input.value.length < 8) input.value += key;
          ready(input.value.length > 0);
        });
        keys.append(node);
      }
      input.addEventListener('input', () => { input.value = input.value.replace(/[٠-٩۰-۹]/g, d => d.charCodeAt(0) & 15).replace(/\D/g, ''); ready(input.value.length > 0); });
      wrap.append(input, keys); box.append(wrap);
      return { check: () => input.value === String(q.a), answer: () => String(Number(input.value)), solution: String(q.a), picked: () => input };
    },

    count(q, box, ready) {
      const row = el('div', 'g-count-stars');
      row.dir = 'ltr';
      const total = el('output', 'g-count', '0');
      for (let i = 0; i < q.count; i++) {
        const star = button('g-star', '');
        star.innerHTML = Q.art('star');
        star.disabled = i >= q.count - q.remove;
        star.setAttribute('aria-label', Q.tx(['نجمة ', 'Star ']) + (i + 1));
        star.setAttribute('aria-pressed', 'false');
        star.onclick = () => {
          star.setAttribute('aria-pressed', String(star.getAttribute('aria-pressed') !== 'true'));
          total.textContent = row.querySelectorAll('[aria-pressed=true]').length;
        };
        row.append(star);
      }
      row.append(total);
      box.append(row);
      return renderers.number(q, box, ready);
    },

    missing(q, box, ready) { return renderers.number(q, box, ready); },

    mc(q, box, ready) {
      const list = el('div', 'g-options');
      let chosen = -1;
      const buttons = q.options.map((option) => {
        const node = button('g-option', option);
        if (String(option).startsWith('img:')) node.innerHTML = Q.art(String(option).slice(4), 'g-picture', String(option).slice(4));
        return node;
      });
      single(buttons, (i) => { chosen = i; ready(true); });
      list.append(...buttons);
      box.append(list);
      return { check: () => chosen === q.a, answer: () => q.options[chosen], solution: q.options[q.a], picked: () => buttons[chosen] };
    },

    fill(q, box, ready) {
      const sentence = el('p', 'g-sentence');
      sentence.dir = 'ltr';
      const blank = el('span', 'g-blank', '…');
      sentence.append(el('span', '', q.before), blank, el('span', '', q.after));
      const chips = el('div', 'g-chips');
      let value = null;
      const buttons = q.choices.map((choice) => button('g-chip', choice));
      single(buttons, (i) => { value = q.choices[i]; blank.textContent = value; blank.classList.add('is-full'); ready(true); });
      chips.append(...buttons);
      box.append(sentence, chips);
      return { check: () => value === q.a, answer: () => value, solution: q.a, picked: () => blank };
    },

    order(q, box, ready) {
      box.append(el('p', 'g-hint', Q.t('orderHint')));
      const answer = el('div', 'g-answer'), bank = el('div', 'g-chips');
      answer.dir = bank.dir = 'ltr';
      (q.server ? q.pieces : shuffle(q.pieces)).forEach((piece) => {
        const chip = button('g-chip', piece);
        chip.addEventListener('click', () => {
          (chip.parentNode === bank ? answer : bank).append(chip);
          ready(bank.children.length === 0);
        });
        bank.append(chip);
      });
      box.append(answer, bank);
      return { answer: () => [...answer.children].map(c => c.textContent).join(' '), check: () => [...answer.children].map((c) => c.textContent).join('|') === q.pieces.join('|'), solution: q.pieces.join(' '), picked: () => answer };
    },

    // Pair the two columns. A matched pair gets the same number; clicking it again undoes it.
    match(q, box, ready) {
      box.append(el('p', 'g-hint', Q.t('matchHint')));
      const grid = el('div', 'g-match'), left = el('div'), right = el('div');
      const pairs = new Map();   // left button -> right button
      let waiting = null;
      const paint = () => {
        grid.querySelectorAll('button').forEach((b) => { delete b.dataset.pair; b.classList.toggle('is-waiting', b === waiting); b.setAttribute('aria-pressed', String(b === waiting || pairs.has(b) || [...pairs.values()].includes(b))); });
        [...pairs].forEach(([a, b], i) => { a.dataset.pair = b.dataset.pair = String(i + 1); });
        ready(pairs.size === (q.equations || q.pairs).length);
      };
      const make = (value, side, column) => {
        const node = button('g-option', plain(value));
        if (Q.tx(value).startsWith('img:')) node.innerHTML = Q.art(plain(value), 'g-picture', plain(value));
        node.dataset.side = side;
        node.addEventListener('click', () => {
          for (const [a, b] of pairs) if (a === node || b === node) pairs.delete(a);
          if (waiting && waiting.dataset.side !== side) {
            pairs.set(side === 'l' ? node : waiting, side === 'l' ? waiting : node);
            waiting = null;
          } else waiting = node;
          paint();
        });
        column.append(node);
        return node;
      };
      const lefts = (q.equations || q.pairs.map(([a]) => a)).map(a => make(a, 'l', left));
      if (q.equations) grid.dir = 'ltr';
      const rights = q.options || q.pairs.map(([, b]) => b);
      const rightNodes = new Map((q.server ? rights : shuffle(rights)).map((value) => [value, make(value, 'r', right)]));
      grid.append(left, right);
      box.append(grid);
      return {
        answer: () => lefts.map(a => pairs.get(a)?.textContent).join(','),
        check: () => lefts.every((a, i) => pairs.get(a) === rightNodes.get(rights[i])),
        solution: q.pairs?.map(([a, b]) => `${plain(a)} = ${plain(b)}`).join(' · '), picked: () => grid
      };
    },

    // Drag pieces into baskets. Click (or keyboard) works too: pick a piece, then pick a basket.
    drag(q, box, ready) {
      box.append(el('p', 'g-hint', Q.t('dragHint')));
      const pool = el('div', 'g-chips g-pool'), bins = el('div', 'g-bins');
      let held = null;
      const hold = (chip) => {
        box.querySelectorAll('.g-chip').forEach((c) => c.classList.toggle('is-waiting', c === chip));
        held = chip;
      };
      const place = (chip, target) => {
        target.append(chip);
        hold(null);
        ready(pool.children.length === 0);
      };
      const zones = q.bins.map((label) => {
        const zone = el('div', 'g-bin'), title = button('g-bin-title', Q.tx(label)), slot = el('div', 'g-slot');
        zone.append(title, slot);
        title.addEventListener('click', () => held && place(held, slot));
        zone.addEventListener('click', (e) => { if (held && !e.target.closest('.g-chip')) place(held, slot); });
        zone.addEventListener('dragover', (e) => { e.preventDefault(); zone.classList.add('is-over'); });
        zone.addEventListener('dragleave', () => zone.classList.remove('is-over'));
        zone.addEventListener('drop', (e) => { e.preventDefault(); zone.classList.remove('is-over'); if (held) place(held, slot); });
        bins.append(zone);
        return slot;
      });
      const chips = shuffle(q.items).map(([text, bin]) => {
        const chip = button('g-chip', text);
        chip.draggable = true;
        chip.dataset.bin = String(bin);
        chip.addEventListener('click', () => chip.parentNode === pool ? hold(chip) : place(chip, pool));
        chip.addEventListener('dragstart', (e) => { hold(chip); e.dataTransfer.setData('text/plain', text); });
        pool.append(chip);
        return chip;
      });
      box.append(pool, bins);
      return {
        check: () => chips.every((chip) => chip.parentNode === zones[Number(chip.dataset.bin)]),
        solution: q.bins.map((label, b) => `${Q.tx(label)}: ${q.items.filter((it) => it[1] === b).map((it) => it[0]).join(', ')}`).join(' · '),
        picked: () => bins
      };
    },

    visual(q, box, ready) { return visuals[q.kind](q, box, ready); }
  };

  const visuals = {
    // Colour slices of a circle.
    pie(q, box, ready) {
      const wrap = el('div', 'g-pie');
      const NS = 'http://www.w3.org/2000/svg';
      const svg = document.createElementNS(NS, 'svg');
      svg.setAttribute('viewBox', '-110 -110 220 220');
      const count = el('output', 'g-count', `0 / ${q.parts}`);
      count.dir = 'ltr';
      const slices = Array.from({ length: q.parts }, (_, i) => {
        const at = (n) => `${(100 * Math.sin(2 * Math.PI * n / q.parts)).toFixed(2)} ${(-100 * Math.cos(2 * Math.PI * n / q.parts)).toFixed(2)}`;
        const slice = document.createElementNS(NS, 'path');
        slice.setAttribute('d', `M0 0 L${at(i)} A100 100 0 0 1 ${at(i + 1)}Z`);
        slice.setAttribute('class', 'g-slice');
        slice.setAttribute('tabindex', '0');
        slice.setAttribute('role', 'button');
        slice.setAttribute('aria-label', String(i + 1));
        slice.setAttribute('aria-pressed', 'false');
        const toggle = () => {
          slice.setAttribute('aria-pressed', String(slice.getAttribute('aria-pressed') !== 'true'));
          const filled = svg.querySelectorAll('[aria-pressed="true"]').length;
          count.textContent = `${filled} / ${q.parts}`;
          ready(filled > 0);
        };
        slice.addEventListener('click', toggle);
        slice.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); toggle(); } });
        svg.append(slice);
        return slice;
      });
      wrap.append(svg, count);
      box.append(wrap);
      return { check: () => slices.filter((s) => s.getAttribute('aria-pressed') === 'true').length === q.a, solution: `${q.a} / ${q.parts}`, picked: () => wrap };
    },

    // Grow a field: choosing a cell plants every cell up to it, which shows what rows × columns means.
    array(q, box, ready) {
      const wrap = el('div', 'g-array'), label = el('output', 'g-count', '? × ?');
      wrap.dir = label.dir = 'ltr';
      let rows = 0, cols = 0;
      const cells = [];
      for (let r = 1; r <= 5; r++) for (let c = 1; c <= 6; c++) {
        const cell = el('button', 'g-cell');
        cell.type = 'button';
        cell.setAttribute('aria-label', `${r} × ${c}`);
        cell.addEventListener('click', () => {
          rows = r; cols = c;
          cells.forEach((other) => other.node.classList.toggle('is-on', other.r <= r && other.c <= c));
          label.textContent = `${r} × ${c} = ${r * c}`;
          ready(true);
        });
        cells.push({ node: cell, r, c });
        wrap.append(cell);
      }
      box.append(wrap, label);
      return { check: () => rows === q.rows && cols === q.cols, solution: `${q.rows} × ${q.cols}`, picked: () => wrap };
    },

    // A scale that tilts until both sides weigh the same.
    balance(q, box, ready) {
      const scale = el('div', 'g-scale');
      scale.dir = 'ltr';
      scale.innerHTML = `<div class="g-beam"><div class="g-pan">${q.left}</div><div class="g-pan">${q.base}${q.baseAdd ? ' + ' + q.baseAdd : ' + <b>?</b>'}</div></div><div class="g-pivot"></div>`;
      const chips = el('div', 'g-chips');
      const beam = scale.querySelector('.g-beam');
      const leftWeight = String(q.left).split('+').reduce((sum, n) => sum + Number(n), 0);
      const known = q.baseAdd || q.base;
      let value = null;
      const buttons = q.choices.map((n) => button('g-chip', String(n)));
      single(buttons, (i) => {
        value = q.choices[i];
        if (!q.baseAdd) scale.querySelector('b').textContent = value;
        const difference = Math.max(-10, Math.min(10, (known + value - leftWeight) * 2.5));
        beam.style.rotate = difference + 'deg';
        ready(true);
      });
      chips.append(...buttons);
      box.append(scale, chips);
      return { check: () => value === q.a, solution: String(q.a), picked: () => scale };
    },

    // Land a pod on a number line.
    line(q, box, ready) {
      const wrap = el('div', 'g-line');
      wrap.dir = 'ltr';
      let value = null;
      const stops = Array.from({ length: q.max + 1 }, (_, i) => button('g-stop', String(i)));
      single(stops, (i) => { value = i; ready(true); });
      wrap.append(...stops);
      box.append(wrap);
      return { check: () => value === q.a, solution: String(q.a), picked: () => wrap };
    }
  };

  Q.renderQuestion = (q, box, ready) => {
    box.append(el('h2', 'g-prompt', Q.tx(q.q)));
    if (q.passage) { const p = el('blockquote', 'g-passage', q.passage); p.dir = 'ltr'; box.append(p); }
    if (q.expr) { const e = el('div', 'g-expr', q.expr); e.dir = /[\u0600-\u06ff]/.test(q.expr) ? 'rtl' : 'ltr'; box.append(e); }
    if (q.picture) {
      const image = el('div', 'g-figure', Q.art(q.picture, '', Q.tx(['صورة', 'Picture'])));
      const clues = { sun: 'It gives us daylight', fish: 'It swims underwater', moon: 'It orbits Earth', tree: 'It has a trunk and leaves' };
      if (clues[q.picture]) image.querySelector('img').alt = clues[q.picture];
      box.append(image);
    }
    if (q.server) {
      if (q.fallback && !q.say) box.append(el('p', 'g-hint', q.fallback));
      const dispose = Q.voice(q, box);
      return { ...renderers[q.type](q, box, ready), dispose };
    }
    if (q.say) {
      const listen = button('g-listen', '');
      listen.innerHTML = Q.speaker + Q.t('listen');
      listen.addEventListener('click', () => speak(q.say, box, listen));
      box.append(listen);
      const slow = button('g-replay', Q.t('listenSlow'));
      slow.addEventListener('click', () => {
        if (!window.speechSynthesis) return;
        listen.classList.remove('is-playing');
        speechSynthesis.cancel();
        listen.classList.add('is-playing');
        const voice = new SpeechSynthesisUtterance(q.say); voice.lang = 'en-US'; voice.rate = 0.62;
        voice.onend = voice.onerror = () => listen.classList.remove('is-playing');
        speechSynthesis.speak(voice);
      });
      box.append(slow);
    }
    return renderers[q.type](q, box, ready);
  };
})();
