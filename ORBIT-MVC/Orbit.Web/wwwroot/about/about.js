// The story, links and role descriptions are already available in the server-rendered page.
(() => {
  'use strict';
  const story = document.querySelector('.story');
  if (!story) return;
  const reduced = matchMedia('(prefers-reduced-motion: reduce)');
  const calm = () => reduced.matches || document.body.dataset.mood === 'calm';

  // The native disclosure controls keep keyboard support even without enhancement.
  const roles = story.querySelectorAll('[data-device]');
  const previews = story.querySelectorAll('[data-preview]');
  function selectRole(selected) {
    for (const role of roles) {
      if (role !== selected) role.open = false;
    }
    for (const image of previews) image.hidden = image.dataset.preview !== selected.dataset.device;
  }
  for (const role of roles) {
    role.addEventListener('toggle', () => {
      if (role.open) selectRole(role);
    });
  }

  if ('IntersectionObserver' in window && !calm()) {
    const observer = new IntersectionObserver(entries => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue;
        observer.unobserve(entry.target);
        if (!calm()) entry.target.animate(
          [{ opacity: .55, transform: 'translateY(12px)' }, { opacity: 1, transform: 'none' }],
          { duration: 350, easing: getComputedStyle(story).getPropertyValue('--ds-ease').trim() || 'ease-out' }
        );
      }
    }, { threshold: .12 });
    story.querySelectorAll('[data-story-reveal]').forEach(el => observer.observe(el));
  }

  // An illustrative Newton's cradle. A swing reaches the centre before the other end moves.
  const demo = story.querySelector('.story-demo');
  const balls = demo.querySelectorAll('.story-ball');
  const release = demo.querySelector('button');
  let frame;
  let reversed = false;
  function pose(angle) {
    balls[0].setAttribute('transform', 'rotate(' + Math.max(angle, 0) + ')');
    balls[4].setAttribute('transform', 'rotate(' + Math.min(angle, 0) + ')');
  }
  function finish() {
    cancelAnimationFrame(frame);
    pose(36);
    reversed = false;
    release.removeAttribute('aria-disabled');
  }
  release.hidden = false;
  release.addEventListener('click', () => {
    if (release.hasAttribute('aria-disabled')) return;
    if (calm()) {
      reversed = !reversed;
      pose(reversed ? -36 : 36);
      return;
    }
    release.setAttribute('aria-disabled', 'true');
    const started = performance.now();
    function swing(now) {
      const cycles = (now - started) / 1550;
      if (cycles >= 2) return finish();
      pose(36 * Math.cos(cycles * Math.PI * 2));
      frame = requestAnimationFrame(swing);
    }
    frame = requestAnimationFrame(swing);
  });
  reduced.addEventListener('change', finish);
  window.addEventListener('pagehide', finish);
})();
