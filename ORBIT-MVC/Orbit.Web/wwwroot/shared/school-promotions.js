// Student promotion: each decision shows only the sections that fit it, and one decision can be applied to every selected student.
// It only fills in the form. The server checks every choice again in the preview and before anything is saved.
(() => {
  // Only a valid server preview contains the signed ticket and the final form.
  const confirmation = document.querySelector('[data-promo-confirm]');
  if (confirmation) {
    const review = document.querySelector('[data-promo-review]');
    const steps = document.querySelectorAll('.promo-steps li');
    const next = review.querySelector('[data-promo-next]');
    const back = confirmation.querySelector('[data-promo-back]');
    const showConfirmation = final => {
      confirmation.reset();
      review.hidden = final;
      confirmation.hidden = !final;
      steps[2].classList.toggle('complete', final);
      steps[final ? 2 : 3].removeAttribute('aria-current');
      steps[final ? 3 : 2].setAttribute('aria-current', 'step');
      (final ? confirmation : review).querySelector('h2').focus();
    };
    confirmation.hidden = true;
    next.hidden = back.hidden = false;
    next.addEventListener('click', () => showConfirmation(true));
    back.addEventListener('click', () => showConfirmation(false));
  }
  const form = document.querySelector('[data-promo-form]');
  if (!form) return;
  const rows = [...form.querySelectorAll('[data-promo-row]')].map(row => {
    const section = row.querySelector('[data-promo-section]');
    return { pick: row.querySelector('[data-promo-pick]'), outcome: row.querySelector('[data-promo-outcome]'), section, groups: [...section.querySelectorAll('optgroup')] };
  });

  // wanted: the section to select. Without it the suggested one is used.
  function fit(row, wanted) {
    const group = row.groups.find(g => g.dataset.outcome === row.outcome.value);
    const { choose, none, missing } = row.section.dataset;
    const has = !!group?.children.length;
    row.section.replaceChildren(new Option(!group ? none : has ? choose : missing, ''), ...(has ? [group] : []));
    // "readonly" does not exist for a list, and a disabled list sends nothing, which is right here: no section.
    row.section.disabled = !has;
    if (has) row.section.value = wanted ?? group.dataset.suggested ?? '';
  }
  for (const row of rows) {
    fit(row, row.section.value);
    row.outcome.addEventListener('change', () => fit(row));
  }

  const all = form.querySelector('[data-promo-all]');
  const selected = form.querySelector('[data-promo-selected]');
  const count = () => {
    const picked = rows.filter(r => r.pick.checked).length;
    selected.textContent = selected.dataset.format.replace('{0}', picked);
    all.checked = picked === rows.length; all.indeterminate = picked > 0 && picked < rows.length;
  };
  all.addEventListener('change', () => { for (const row of rows) row.pick.checked = all.checked; count(); });
  for (const row of rows) row.pick.addEventListener('change', count);
  count();

  const bulk = form.querySelector('[data-promo-bulk]');
  const outcome = bulk.querySelector('[data-promo-bulk-outcome]'), section = bulk.querySelector('[data-promo-bulk-section]'), status = bulk.querySelector('[data-promo-bulk-status]');
  bulk.hidden = false;
  bulk.querySelector('[data-promo-bulk-apply]').addEventListener('click', () => {
    const picked = rows.filter(r => r.pick.checked);
    let done = 0;
    for (const row of picked) {
      const decision = outcome.value || row.outcome.dataset.suggested;
      const group = row.groups.find(g => g.dataset.outcome === decision);
      // A decision or section that does not fit this student leaves the row as it was.
      if (![...row.outcome.options].some(o => o.value === decision)) continue;
      if (section.value && ![...(group?.children ?? [])].some(o => o.value === section.value)) continue;
      row.outcome.value = decision;
      fit(row, section.value || undefined);
      done++;
    }
    status.textContent = status.dataset.text.replace('{0}', done).replace('{1}', picked.length);
  });
})();
