(() => {
  const password = document.getElementById('password');
  const toggle = document.getElementById('passwordToggle');
  const showLabel = toggle.getAttribute('aria-label');
  const hideLabel = toggle.dataset.hideLabel || 'إخفاء كلمة المرور';
  toggle.addEventListener('click', () => {
    const reveal = password.type === 'password';
    password.type = reveal ? 'text' : 'password';
    toggle.setAttribute('aria-pressed', String(reveal));
    toggle.setAttribute('aria-label', reveal ? hideLabel : showLabel);
  });
})();
