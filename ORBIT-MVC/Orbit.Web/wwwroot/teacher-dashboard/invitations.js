// A decision is sent only from the school-specific confirmation dialog.
document.querySelectorAll('dialog[id^="invite-"] form').forEach(form => {
  const submit = form.querySelector('[type="submit"]');
  form.addEventListener('submit', event => {
    if (submit.disabled) event.preventDefault();
    else submit.disabled = true;
  });
  window.addEventListener('pageshow', () => { submit.disabled = false; });
});
