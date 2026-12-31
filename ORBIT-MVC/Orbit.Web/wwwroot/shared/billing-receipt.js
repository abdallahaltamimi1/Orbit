(() => {
  const receipt = document.querySelector("[data-receipt]");
  if (!receipt) return;

  const viewport = receipt.querySelector(".receipt-feed-viewport");
  const paper = receipt.querySelector(".receipt-paper");
  const actions = receipt.querySelector(".receipt-actions");
  const tearButton = receipt.querySelector("[data-receipt-tear]");
  const reprintButton = receipt.querySelector("[data-receipt-reprint]");
  const message = receipt.querySelector(".receipt-torn-message");
  const prefersReducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
  const printDuration = 6200;
  const paperDrift = 18;
  let frameId = 0;
  let returnFocusAfterPrint = false;

  function revealActions() {
    receipt.classList.remove("is-printing");
    receipt.classList.add("is-ready");
    receipt.setAttribute("aria-busy", "false");
    paper.style.willChange = "auto";
    viewport.removeAttribute("aria-hidden");
    actions.setAttribute("aria-hidden", "false");
    actions.querySelectorAll("button").forEach(button => { button.disabled = false; });
    if (returnFocusAfterPrint) reprintButton.focus();
    returnFocusAfterPrint = false;
  }

  function printFrame(startTime, paperHeight, now) {
    const progress = Math.min(1, (now - startTime) / printDuration);
    // A steady feed with a small eased settling drift keeps the paper moving while the clip reveals its text.
    const settle = 1 - Math.pow(1 - progress, 2);
    const height = paperHeight * progress + paperDrift * settle;
    const flutter = Math.sin(progress * Math.PI * 10) * (1 - progress) * 0.08;
    viewport.style.height = `${height}px`;
    paper.style.transform = `translateY(${paperDrift * settle}px) rotate(${flutter}deg)`;

    if (progress < 1) {
      frameId = window.requestAnimationFrame(nextFrame => printFrame(startTime, paperHeight, nextFrame));
      return;
    }

    viewport.style.height = `${paperHeight + paperDrift}px`;
    paper.style.transform = `translateY(${paperDrift}px)`;
    revealActions();
  }

  function startPrinting(restoreFocus = false) {
    window.cancelAnimationFrame(frameId);
    returnFocusAfterPrint = restoreFocus;
    receipt.classList.remove("is-ready", "is-torn");
    receipt.classList.add("is-printing");
    receipt.setAttribute("aria-busy", "true");
    viewport.setAttribute("aria-hidden", "true");
    actions.setAttribute("aria-hidden", "true");
    actions.querySelectorAll("button").forEach(button => { button.disabled = true; });
    if (message) {
      message.hidden = true;
      message.textContent = "";
    }

    viewport.style.height = "0px";
    paper.style.transform = "translateY(0px)";
    paper.style.willChange = "transform";
    void viewport.offsetHeight;
    const paperHeight = paper.scrollHeight;

    if (prefersReducedMotion.matches) {
      viewport.style.height = `${paperHeight}px`;
      paper.style.transform = "none";
      revealActions();
      return;
    }

    const startTime = performance.now();
    frameId = window.requestAnimationFrame(now => printFrame(startTime, paperHeight, now));
  }

  function openPrintDialog() {
    document.documentElement.classList.add("orbit-receipt-printing");
    const cleanPrintState = () => document.documentElement.classList.remove("orbit-receipt-printing");
    window.addEventListener("afterprint", cleanPrintState, { once: true });
    window.print();
  }

  tearButton.addEventListener("click", () => {
    receipt.classList.add("is-torn");
    tearButton.disabled = true;
    reprintButton.disabled = false;
    if (message) {
      message.hidden = false;
      message.textContent = receipt.dataset.tornLabel || "";
    }
  });

  reprintButton.addEventListener("click", () => startPrinting(true));
  receipt.querySelector("[data-receipt-print]").addEventListener("click", openPrintDialog);
  receipt.querySelector("[data-receipt-pdf]").addEventListener("click", openPrintDialog);

  // A verified invoice is only rendered after the server has issued it for a paid order.
  window.setTimeout(() => startPrinting(), prefersReducedMotion.matches ? 0 : 1120);
})();
