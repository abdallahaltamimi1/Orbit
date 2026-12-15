// Progressive enhancement for the shared .o-stepper component (see orbit-components.css for the markup
// contract). Server-rendered markup already has a working <input type="number" min max value> plus two
// <button> elements with data-step="-1"/"1" - this script only adds live +/- clicking, clamping with an
// inline error, and a live price readout. Without this script the stepper still submits a typed quantity.
(function () {
  function clamp(stepper, raw) {
    const input = stepper.querySelector('input[type="number"]');
    const min = Number(input.min || 0);
    const max = Number(input.max);
    const errEl = stepper.parentElement.querySelector('.o-stepper-err-msg');
    let value = Math.round(Number(raw));
    if (!Number.isFinite(value)) value = min;
    const outOfRange = value > max || value < min;
    value = Math.min(max, Math.max(min, value));
    stepper.classList.toggle('err', outOfRange);
    if (errEl) {
      errEl.classList.toggle('show', outOfRange);
      if (outOfRange) errEl.textContent = errEl.dataset.template.replace('{max}', String(max));
    }
    return value;
  }

  function apply(stepper, value) {
    const input = stepper.querySelector('input[type="number"]');
    input.value = value;
    const unitPriceCents = Number(stepper.dataset.unitPriceCents || 0);
    const priceEl = stepper.querySelector('.o-stepper-price');
    if (priceEl) {
      const total = (value * unitPriceCents / 100).toFixed(2);
      priceEl.textContent = stepper.dataset.currency ? `${stepper.dataset.currency} ${total}` : total;
    }
    const decrease = stepper.querySelector('[data-step="-1"]');
    const increase = stepper.querySelector('[data-step="1"]');
    if (decrease) decrease.disabled = value <= Number(input.min || 0);
    if (increase) increase.disabled = value >= Number(input.max);
  }

  document.querySelectorAll('.o-stepper').forEach((stepper) => {
    const input = stepper.querySelector('input[type="number"]');
    apply(stepper, clamp(stepper, input.value));
    stepper.querySelectorAll('button[data-step]').forEach((button) => {
      button.addEventListener('click', () => {
        const next = Number(input.value) + Number(button.dataset.step);
        apply(stepper, clamp(stepper, next));
      });
    });
    input.addEventListener('change', () => apply(stepper, clamp(stepper, input.value)));
  });
})();
