(() => {
  const form = document.querySelector('[data-exchange-form]');
  if (!form) return;

  function updateType() {
    const selected = form.querySelector('input[name="type"]:checked')?.value;
    for (const group of form.querySelectorAll('[data-exchange-type]')) {
      const active = group.dataset.exchangeType === selected;
      group.hidden = !active;
      for (const field of group.querySelectorAll('input')) field.disabled = !active;
    }
  }
  form.addEventListener('change', event => {
    if (event.target.name === 'type') updateType();
  });
  updateType();

  const contact = form.elements.contact;
  const consent = form.elements.contactConsent;
  function requireConsent() {
    consent.required = contact.value.trim() !== '';
  }
  contact.addEventListener('input', requireConsent);
  requireConsent();

  const input = form.querySelector('#ex-images');
  const preview = form.querySelector('[data-exchange-preview]');
  let urls = [];
  input?.addEventListener('change', () => {
    for (const url of urls) URL.revokeObjectURL(url);
    urls = [];
    preview.replaceChildren();
    const files = [...input.files];
    const invalid = files.length > 3 || files.some(file =>
      file.size > 5 * 1024 * 1024 || !['image/jpeg', 'image/png', 'image/webp'].includes(file.type));
    input.setCustomValidity(invalid ? form.dataset.imageError : '');
    if (invalid) {
      input.reportValidity();
      return;
    }
    for (const file of files) {
      const url = URL.createObjectURL(file);
      urls.push(url);
      const image = document.createElement('img');
      image.src = url;
      image.alt = file.name;
      preview.append(image);
    }
  });
  window.addEventListener('pagehide', () => {
    for (const url of urls) URL.revokeObjectURL(url);
  }, { once: true });
})();
