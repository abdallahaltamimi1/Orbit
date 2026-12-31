// Shared by the two dialogs of the job page: the comparison of one applicant and the comparison of all applicants.
export const still = matchMedia('(prefers-reduced-motion: reduce)');

// One JSON object per line. The network may cut a line in two, so the rest waits for the next piece.
export async function lines(response, each) {
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let rest = '';
  for (;;) {
    const { value, done } = await reader.read();
    if (done) return;
    const parts = (rest + value).split('\n');
    rest = parts.pop();
    for (const part of parts) if (part) each(JSON.parse(part));
  }
}

// Each part comes in when it is scrolled into view, one after the other. Without movement everything is simply there.
export function appear(view, root) {
  if (still.matches || document.hidden) return;
  const watcher = new IntersectionObserver(entries => entries.filter(entry => entry.isIntersecting).forEach(({ target }, at) => {
    watcher.unobserve(target);
    target.style.setProperty('--at', Math.min(at, 8));
    target.classList.replace('aa-wait', 'aa-in');
  }), { root });
  for (const part of view.querySelectorAll('[data-aa-part]')) { part.classList.add('aa-wait'); watcher.observe(part); }
}
