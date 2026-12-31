// The two small activities a visitor can try. Everything is worked out here in the browser: no account, no server, no AI.
(() => {
  const balance = document.querySelector("[data-balance]");
  if (balance) {
    const slider = balance.querySelector("input");
    const scale = balance.querySelector("[data-scale]");
    slider.addEventListener("input", () => {
      const x = Number(slider.value), left = 2 * x + 3, right = 11;
      balance.querySelector("[data-balance-value]").textContent = x;
      balance.querySelector("[data-left-text]").textContent = `2×${x}+3 = ${left}`;
      scale.dataset.tilt = left < right ? "low" : left > right ? "high" : "level";
      balance.querySelector("[data-balance-result]").textContent =
        balance.dataset[left < right ? "low" : left > right ? "high" : "equal"];
    });
  }

  const motion = document.querySelector("[data-motion]");
  if (motion) {
    const force = motion.querySelector("[data-force]"), mass = motion.querySelector("[data-mass]");
    const cart = motion.querySelector("[data-cart]");
    let frame = 0;
    const acceleration = () => Number(force.value) / Number(mass.value);   // Newton's second law, no friction
    const update = () => {
      cancelAnimationFrame(frame);
      cart.style.transform = "";
      motion.querySelector("[data-force-value]").textContent = force.value;
      motion.querySelector("[data-mass-value]").textContent = mass.value;
      motion.querySelector("[data-acceleration]").textContent = Math.round(acceleration() * 100) / 100;
    };
    force.addEventListener("input", update);
    mass.addEventListener("input", update);
    motion.querySelector("[data-run]").addEventListener("click", () => {
      update();
      const track = cart.parentElement.clientWidth - cart.offsetWidth;
      const a = acceleration(), metres = 10;                     // the track stands for ten metres
      const seconds = Math.sqrt((2 * metres) / a);               // s = a t² / 2
      if (matchMedia("(prefers-reduced-motion: reduce)").matches) { cart.style.transform = `translateX(${track}px)`; return; }
      let start = null;
      const move = (now) => {
        start ??= now;
        const t = Math.min((now - start) / 1000, seconds);
        cart.style.transform = `translateX(${(a * t * t) / 2 / metres * track}px)`;
        if (t < seconds) frame = requestAnimationFrame(move);
      };
      frame = requestAnimationFrame(move);
    });
  }
})();
