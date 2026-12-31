(() => {
    const page = document.querySelector("main.teacher-plan");
    if (!page) return;
    const reduced = matchMedia("(prefers-reduced-motion: reduce)");

    // Keep the server value readable by assistive technology while the visible number counts up.
    if (!reduced.matches && !document.hidden) {
        const counters = [];
        for (const el of page.querySelectorAll("[data-count]")) {
            const value = Number(el.textContent);
            if (!Number.isInteger(value) || value <= 0) continue;
            const final = document.createElement("span");
            final.className = "o-sr-only";
            final.textContent = el.textContent;
            const visible = document.createElement("span");
            visible.setAttribute("aria-hidden", "true");
            el.replaceChildren(final, visible);
            counters.push({ el, visible, value });
        }
        const start = performance.now();
        function tick(now) {
            const t = reduced.matches ? 1 : Math.min(1, Math.max(0, now - start) / 600);
            for (const { el, visible, value } of counters) {
                if (t === 1) el.textContent = String(value);
                else visible.textContent = String(Math.round(value * (1 - (1 - t) ** 3)));
            }
            if (t < 1) requestAnimationFrame(tick);
        }
        requestAnimationFrame(tick);
    }

    // The shared stepper owns the quantity and price. Animate only its completed updates.
    for (const step of page.querySelectorAll(".tp-step")) {
        const input = step.querySelector("input");
        const total = step.querySelector(".o-stepper-price");
        let previous = Number(input.value);
        let feedback;
        function showChange() {
            const next = Number(input.value);
            const direction = Math.sign(next - previous);
            previous = next;
            if (!direction || reduced.matches || !total.animate) return;
            feedback?.cancel();
            feedback = total.animate([
                { transform: "translateY(" + (direction * 4) + "px)", opacity: .55 },
                { transform: "none", opacity: 1 }
            ], { duration: 160, easing: "ease-out" });
        }
        step.addEventListener("click", showChange);
        step.addEventListener("change", showChange);
    }
})();
