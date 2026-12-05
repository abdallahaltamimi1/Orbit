(() => {
  const dialog = document.querySelector('#sa-explorer');
  const open = document.querySelector('[data-sa-open]');
  if (!dialog || !open) return;
  open.addEventListener('click', () => dialog.showModal());
  dialog.querySelector('[data-sa-close]')?.addEventListener('click', () => dialog.close());
  dialog.querySelectorAll('[data-sa-node]').forEach(button => {
    button.addEventListener('click', () => {
      document.querySelector('#sa-node-id').value = button.dataset.saNode;
      document.querySelector('#sa-selected').textContent = button.dataset.saLabel;
      dialog.close();
      document.querySelector('#sa-topic')?.focus();
    });
  });
})();
