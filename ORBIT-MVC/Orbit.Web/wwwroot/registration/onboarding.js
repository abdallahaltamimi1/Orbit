// One registration guide, using the v1 contract in shared/orbit-ai-guide/README.md.
(() => {
  'use strict';
  const mount = document.querySelector('#registration-guide');
  if (!mount) return;
  const page = mount.closest('.signup');
  const panel = mount.closest('main');
  const guideBox = mount.parentElement;
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  let guide;
  let sequence = 0;
  function connect() {
    if (!window.OrbitAiGuide) return;
    mount.addEventListener('orbit-ai-guide:ready', () => guideBox.classList.add('ready'), {once:true});
    guide = window.OrbitAiGuide.mount(mount, {
      size: guideBox.offsetHeight, messagePlace: 'none', motion: 'auto'
    });
    new ResizeObserver(() => guide.setSize(guideBox.offsetHeight)).observe(guideBox);
  }
  function listen(target) {
    sequence++;
    guide?.setMessage(null);
    guide?.play('listening');
    guide?.lookAt(target);
  }
  // Animation promises never gate navigation. Focusing a field cancels the rest of the greeting.
  async function say(message, gesture, enter = false) {
    if (!guide) return;
    const current = ++sequence;
    guide.lookAt(null);
    guide.setMessage(message, {speak:false});
    if (!reduced.matches) {
      if (enter) {
        await guide.play('enter');
        if (current !== sequence) return;
      }
      if (gesture !== 'celebrate') {
        guide.play('speaking');
        // Give the greeting a beat before the gesture. The form is already interactive.
        await new Promise(resolve => setTimeout(resolve, enter ? 550 : 300));
        if (current !== sequence || reduced.matches) return;
      }
      if (gesture === 'pointing') {
        guide.play('pointing', {target:page.querySelector('.signup-progress')});
        setTimeout(() => { if (current === sequence) listen(null); }, 1400);
        return;
      }
      await guide.play(gesture);
      if (current !== sequence) return;
    }
    guide.play(gesture === 'celebrate' ? 'idle' : 'listening');
  }
  reduced.addEventListener('change', () => {
    if (reduced.matches) {
      listen(null);
      for (const element of page.querySelectorAll('.join-guide,.join-object')) {
        element.getAnimations().forEach(animation => animation.cancel());
      }
    }
  });
  function animateObject(element) {
    if (reduced.matches) return;
    element.getAnimations().forEach(animation => animation.cancel());
    // Each strip has twelve locally rendered 3D frames. End on the same frame as the static CSS.
    element.animate([{backgroundPositionX:'0%'}, {backgroundPositionX:'100%'}],
      {duration:600, easing:'steps(11, end)'});
  }
  connect();
  window.addEventListener('pagehide', event => {
    if (!event.persisted) guide?.destroy();
  });

  // This markup is rendered only by the TempData-protected completion action.
  if (panel.dataset.complete) {
    say(panel.querySelector('h1').textContent, 'celebrate');
    animateObject(panel.querySelector('.join-object'));
    return;
  }

  const form = page.querySelector('#registration-form');
  const intro = panel.querySelector('.join-intro');
  const heading = panel.querySelector('.join-heading');
  const language = page.querySelector('[data-language]');
  const replies = [...intro.querySelectorAll('[data-choice]')];
  const back = form.querySelector('[data-return]');
  const role = () => form.elements.Role.value;
  const gestures = {Student:'wave', Teacher:'welcome', School:'pointing'};
  let pending;
  let choosing = false;

  function updateLanguage() {
    const url = new URL(language.href);
    url.searchParams.set('returnUrl', intro.hidden ? '/register?role=' + role() : '/register');
    language.href = url.href;
  }
  function greet(enter = false) {
    say(intro.querySelector('h1').textContent + ' ' + intro.querySelector('p').textContent, 'welcome', enter);
  }
  function personalize(speak = true) {
    const selected = role();
    for (const message of heading.querySelectorAll('[data-reply]')) {
      message.hidden = message.dataset.reply !== selected;
      if (!message.hidden && speak) say(message.textContent, gestures[selected]);
    }
    animateObject(heading.querySelector('.join-object'));
    updateLanguage();
  }
  // Move the existing guide between layouts. Only the wrapper travels, the character controls its pose.
  function settleGuide(from) {
    if (reduced.matches || !guideBox.animate) return;
    const to = guideBox.getBoundingClientRect();
    const dx = from.left + from.width / 2 - to.left - to.width / 2;
    const dy = from.top + from.height / 2 - to.top - to.height / 2;
    guideBox.getAnimations().forEach(animation => animation.cancel());
    guideBox.animate([
      {transform: 'translate(' + dx + 'px,' + dy + 'px) scale(' + from.height / to.height + ')'},
      {transform: 'none'}
    ], {duration: 290, easing: 'cubic-bezier(.23,1,.32,1)'});
  }
  function showForm(selected, skip = false, remember = true) {
    clearTimeout(pending);
    const from = guideBox.getBoundingClientRect();
    if (remember) history.pushState({registration:'form'}, '');
    const input = form.querySelector('[value="' + selected + '"][name=Role]');
    if (!input.checked) {
      input.checked = true;
      input.dispatchEvent(new Event('change', {bubbles:true}));
    }
    page.dataset.welcome = 'no';
    intro.hidden = true;
    heading.hidden = form.hidden = false;
    choosing = false;
    personalize(!skip);
    if (skip) listen(null);
    window.scrollTo(0,0);
    if (!skip) settleGuide(from);
    heading.querySelector('h1').focus({preventScroll:true});
  }
  function welcome() {
    clearTimeout(pending);
    choosing = false;
    const from = guideBox.getBoundingClientRect();
    replies.forEach(button => button.classList.remove('chosen'));
    form.hidden = heading.hidden = true;
    intro.hidden = false;
    page.dataset.welcome = 'yes';
    updateLanguage();
    window.scrollTo(0,0);
    settleGuide(from);
    intro.querySelector('h1').focus({preventScroll:true});
    greet();
  }
  function choose(button) {
    const selected = button.dataset.choice;
    clearTimeout(pending);
    choosing = true;
    replies.forEach(item => item.classList.toggle('chosen',item === button));
    if (reduced.matches) return showForm(selected);
    sequence++;
    guide?.play('pointing', {target:button});
    pending = setTimeout(() => showForm(selected), 180);
  }
  for (const button of replies) {
    button.addEventListener('click', () => choose(button));
    button.addEventListener('focus', () => listen(button));
    button.addEventListener('pointerenter', event => {
      if (event.pointerType === 'mouse' && !choosing) {
        guide?.lookAt(button);
        animateObject(button.querySelector('.join-object'));
      }
    });
  }
  intro.querySelector('[data-skip]').addEventListener('click', () => showForm(role(), true));
  back.addEventListener('click', () => {
    if (history.state?.registration === 'form') history.back();
    else {
      history.replaceState({registration:'welcome'}, '');
      welcome();
    }
  });
  window.addEventListener('popstate', event => {
    if (event.state?.registration === 'form') showForm(role(), true, false);
    else if (event.state?.registration === 'welcome') welcome();
  });
  form.addEventListener('change', event => {
    if (event.target.name === 'Role' && intro.hidden) personalize();
  });
  form.addEventListener('focusin', event => {
    if (event.target.matches('input:not([type=radio]),select')) listen(event.target);
  });
  form.addEventListener('registration:advanced', () => {
    if (!reduced.matches) guide?.play('success');
  });
  form.addEventListener('registration:saving', () => {
    sequence++;
    guide?.setMessage(null);
    guide?.play('thinking');
  });
  window.addEventListener('pageshow', event => {
    if (event.persisted) listen(null);
  });
  if (!intro.hidden) {
    history.replaceState({registration:'welcome'}, '');
    updateLanguage();
    greet(true);
  } else {
    personalize(false);
    listen(null);
  }
})();
