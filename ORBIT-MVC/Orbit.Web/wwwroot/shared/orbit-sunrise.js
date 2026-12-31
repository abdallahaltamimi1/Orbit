/* ORBIT sunrise and sunset. A visual subscriber to the theme that ORBIT resolved.
   No preference reads/writes, mode decisions, click handlers or keyboard shortcuts. */
(() => {
  "use strict";
  if (window.OrbitSunriseMounted || !Element.prototype.animate ||
      !Element.prototype.attachShadow || !CSS.supports("width", "1cqw")) return;
  window.OrbitSunriseMounted = true;

  const selector = 'button[data-orbit-theme-toggle], button#orbit-theme-toggle, button[data-action="theme"]';
  const root = document.documentElement;
  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  const duration = 640;
  const curve = "cubic-bezier(.33,0,.67,1)";
  const instances = new Map();

  // This template is entirely static. A private SVG namespace keeps the same IDs
  // and gradient references valid even if two navigation bars share a document.
  const template = document.createElement("template");
  template.innerHTML = `
<style>
:host { border-radius: inherit; }
.dial {
  --span: 640ms;
  --curve: cubic-bezier(.33,0,.67,1);
  position:absolute;inset:0;border-radius:inherit;
  isolation:isolate;direction:ltr;container-type:inline-size;
}
.aura {
  position:absolute;inset:0;border-radius:inherit;z-index:-1;
  box-shadow:0 0 8px color-mix(in srgb,var(--ds-twilight-sun) 40%,transparent);
  opacity:0;pointer-events:none;
}
.aura.cool {box-shadow:0 0 8px color-mix(in srgb,var(--ds-aqua) 24%,transparent)}
.case {display:block;position:absolute;inset:0;border-radius:inherit;scale:var(--sunrise-press,1)}
.well,.sky,.well::after {position:absolute;inset:0;border-radius:inherit;pointer-events:none}
.well {
  overflow:hidden;
  background:linear-gradient(180deg,var(--ds-twilight-day-top),var(--ds-twilight-day-horizon) 80%);
  box-shadow:0 2px 4px color-mix(in srgb,var(--ds-twilight-edge) 12%,transparent);
}
.sky {background:linear-gradient(180deg,var(--ds-twilight-night-top),var(--ds-twilight-night-horizon) 84%);opacity:0}
.dark .sky {opacity:1}
.well::after {
  content:"";
  box-shadow:inset 0 0 0 1px color-mix(in srgb,var(--ds-twilight-edge) 14%,transparent);
}
/* Both bodies disappear behind the same stationary horizon. */
.window {display:block;position:absolute;inset:0 0 24%;overflow:hidden;clip-path:inset(0);isolation:isolate}
.horizon {
  position:absolute;top:76%;left:0;right:0;bottom:0;
  background:linear-gradient(180deg,color-mix(in srgb,var(--ds-twilight-water) 45%,transparent),var(--ds-twilight-water));
}
.horizon::before,.horizon::after {
  content:"";position:absolute;top:0;left:0;width:100%;height:1px;
  background:linear-gradient(90deg,transparent,color-mix(in srgb,var(--ds-white) 55%,transparent),transparent);
}
.horizon::after {width:24%;left:38%;top:3px;opacity:.4}
.shine {
  position:absolute;top:76%;left:30%;width:40%;height:9cqw;
  background:radial-gradient(ellipse,var(--ds-twilight-sun-light),transparent 72%);opacity:0;
}
.emblem {position:absolute;width:46cqw;height:46cqw;left:calc(50% - 23cqw);top:calc(50% - 23cqw);display:block;overflow:visible}
#sun {filter:drop-shadow(0 1px 1px color-mix(in srgb,var(--ds-twilight-sun-edge) 28%,transparent))}
#rays {transform-origin:50% 50%;transform-box:view-box}
#moon {transform:translate(48%,180%);filter:drop-shadow(0 1px 1px color-mix(in srgb,var(--ds-twilight-edge) 35%,transparent))}
.clouds,.stars {position:absolute;inset:0;width:100%;height:100%;fill:var(--ds-white);pointer-events:none}
.clouds {opacity:.55}
.stars {opacity:0;fill:var(--ds-twilight-moon)}
:host(:dir(rtl)) .case {transform:scaleX(-1)}
:host(:dir(rtl)) #crescent-art {transform:translateX(100%) scaleX(-1)}
.case {transition:scale 140ms ease}
@media (prefers-reduced-motion:reduce) {
  *,*::before,*::after {transition:none!important;scale:none!important}
}
</style>
<span class="dial">
      <span class="aura warm" aria-hidden="true"></span>
      <span class="aura cool" aria-hidden="true"></span>
      <span class="case" aria-hidden="true">
        <span class="well">
          <span class="sky"></span>
          <svg class="stars" viewBox="0 0 100 100" aria-hidden="true">
            <circle cx="20" cy="20" r="1.35"/><circle cx="76" cy="18" r="1"/>
            <circle cx="84" cy="43" r="1.2"/><path d="M27 39v5m-2.5-2.5h5" fill="none" stroke="var(--ds-twilight-moon)" stroke-width="1.1" stroke-linecap="round"/>
          </svg>
          <span class="window">
            <svg id="sun" class="emblem" viewBox="0 0 100 100">
              <defs>
                <radialGradient id="gold" cx=".33" cy=".21" r=".82">
                  <stop stop-color="var(--ds-twilight-sun-light)"/><stop offset=".48" stop-color="var(--ds-twilight-sun)"/><stop offset=".85" stop-color="var(--ds-twilight-sun)"/><stop offset="1" stop-color="var(--ds-twilight-sun-edge)"/>
                </radialGradient>
                <linearGradient id="ray" x1="0" y1="0" x2="1" y2="1">
                  <stop stop-color="var(--ds-twilight-sun-light)"/><stop offset=".55" stop-color="var(--ds-twilight-sun)"/><stop offset="1" stop-color="var(--ds-twilight-sun-edge)"/>
                </linearGradient>
                <g id="beam"><rect x="46.3" y="4" width="7.4" height="15.7" rx="3.7" fill="url(#ray)"/><path d="M48.4 14V8q0-2 2-2" stroke="var(--ds-twilight-sun-light)" opacity=".6" stroke-linecap="round" fill="none"/></g>
              </defs>
              <g id="rays"><use href="#beam"/><use href="#beam" transform="rotate(45 50 50)"/>
              <use href="#beam" transform="rotate(90 50 50)"/><use href="#beam" transform="rotate(135 50 50)"/>
              <use href="#beam" transform="rotate(180 50 50)"/><use href="#beam" transform="rotate(225 50 50)"/>
              <use href="#beam" transform="rotate(270 50 50)"/><use href="#beam" transform="rotate(315 50 50)"/>
              </g><circle cx="50" cy="50.8" r="24.5" fill="var(--ds-twilight-sun-edge)"/>
              <circle cx="50" cy="50" r="24.5" fill="url(#gold)"/>
              <path d="M29 45a22 22 0 0 1 23-17" stroke="var(--ds-twilight-sun-light)" stroke-width="2" fill="none" opacity=".62" stroke-linecap="round"/>
            </svg>
            <svg id="moon" class="emblem" viewBox="0 0 100 100">
              <defs>
                <linearGradient id="silver" x1=".28" y1="0" x2=".66" y2="1">
                  <stop stop-color="var(--ds-white)"/><stop offset=".57" stop-color="var(--ds-twilight-moon)"/><stop offset=".91" stop-color="var(--ds-twilight-moon)"/><stop offset="1" stop-color="var(--ds-twilight-water)"/>
                </linearGradient>
                <path id="crescent" d="M43 10.5C22 14 8.5 33.8 11.2 55.4A40 40 0 0 0 88.8 62Q90.3 57 85 59A35.4 35.4 0 0 1 46.3 15Q48 9.5 43 10.5Z"/>
              </defs>
              <g id="crescent-art"><use href="#crescent" fill="var(--ds-twilight-water)" transform="translate(0 2)"/>
              <use href="#crescent" fill="url(#silver)"/>
              <path d="M14 53C12 36 23 17 43 13M47 37Q57 65 85 62" fill="none" stroke="var(--ds-white)" stroke-width="2" stroke-linecap="round" opacity=".73"/>
              </g>
            </svg>
          </span>
          <svg class="clouds" viewBox="0 0 100 100" aria-hidden="true">
            <path d="M-8 54h34a4 4 0 0 0 0-8h-3a7 7 0 0 0-13-3 5 5 0 0 0-7 3H-8Z"/>
            <path d="M76 29h29v8H72a3 3 0 0 1 0-6h2a5 5 0 0 1 9-3Z" opacity=".65"/>
          </svg>
          <span class="horizon"></span><span class="shine"></span>
        </span>
      </span>
</span>`;

  function arc(isSun) {
    return Array.from({length:61}, (_, i) => {
      const t = isSun ? i / 60 : 1 - i / 60;
      const angle = t * 2.22;
      const x = (isSun ? -1 : 1) * 65 * Math.sin(angle);
      const y = 104 * (1 - Math.cos(angle));
      const tilt = isSun ? 0 : -24 * t;
      return { transform:'translate3d(' + x + '%, ' + y + '%,0) rotate(' + tilt + 'deg)' };
    });
  }

  function mount(button, dark) {
    const host = document.createElement("span");
    host.className = "orbit-sunrise";
    host.setAttribute("aria-hidden", "true");
    // CSS reveals the replacement and hides the original in the same paint.
    host.hidden = true;
    const shadow = host.attachShadow({ mode: "open" });
    shadow.append(template.content.cloneNode(true));
    const dial = shadow.querySelector(".dial");
    dial.classList.toggle("dark", dark);
    // Older quiz buttons render a text glyph instead of an SVG.
    for (const child of [...button.childNodes]) {
      if (child.nodeType !== Node.TEXT_NODE || !child.textContent.trim()) continue;
      const original = document.createElement("span");
      original.className = "orbit-sunrise-original";
      child.replaceWith(original);
      original.append(child);
    }
    button.append(host);
    button.setAttribute("data-orbit-sunrise", "");

    const tracks = [];
    function track(selector, frames) {
      const animation = shadow.querySelector(selector).animate(frames, {duration, easing:curve, fill:"both"});
      animation.pause();
      animation.currentTime = dark ? duration : 0;
      tracks.push(animation);
    }
    track('#sun',arc(true));
    track('#moon',arc(false));
    // Retract the rays into the disk at sunset and unfurl them after first light.
    track('#rays',[
      {offset:0,transform:'rotate(0deg) scale(1)',opacity:1},
      {offset:.13,transform:'rotate(-5deg) scale(1.025)',opacity:1},
      {offset:.32,transform:'rotate(-19deg) scale(.82)',opacity:.94},
      {offset:.47,transform:'rotate(-30deg) scale(.5)',opacity:0},
      {offset:1,transform:'rotate(-30deg) scale(.5)',opacity:0}
    ]);
    track('.shine',[
      {offset:0,opacity:.12,transform:'translate(0,-50%)'},
      {offset:.28,opacity:.36,transform:'translate(-27%,-50%)'},
      {offset:.48,opacity:.4,transform:'translate(-42%,-50%)'},
      {offset:.65,opacity:0,transform:'translate(-48%,-50%)'},
      {offset:1,opacity:0,transform:'translate(-48%,-50%)'}
    ]);
    track('.sky',[{opacity:0},{offset:.25,opacity:.09},{offset:.5,opacity:.56},{offset:.78,opacity:.95},{opacity:1}]);
    track('.clouds',[{opacity:.65,transform:'translateX(0)'},{offset:.55,opacity:0,transform:'translateX(-5%)'},{opacity:0,transform:'translateX(-5%)'}]);
    track('.stars',[{opacity:0},{offset:.5,opacity:0},{opacity:.8}]);
    track('.warm',[{opacity:0},{offset:.35,opacity:.18},{offset:.59,opacity:0},{opacity:0}]);
    track('.cool',[{opacity:0},{offset:.46,opacity:0},{offset:.70,opacity:.16},{opacity:0}]);

    function sync(dark, instant) {
      dial.classList.toggle("dark", dark);
      const end = dark ? duration : 0;
      for (const animation of tracks) {
        if (instant || animation.currentTime === end) {
          animation.pause();
          animation.currentTime = end;
        } else {
          // Keep the current orbital position when the user reverses mid-flight.
          animation.playbackRate = dark ? 1 : -1;
          animation.play();
        }
      }
    }
    instances.set(button, {host, sync});
  }

  function resolved() {
    return root.dataset.theme || document.body?.dataset.theme;
  }

  let previous;
  let lightingTimer;
  function syncTheme() {
    const next = resolved();
    if (next !== "dark" && next !== "light") return;
    if (next === previous) return;
    const instant = !previous || reduced.matches || document.hidden || document.readyState === "loading";
    previous = next;
    if (!instant && instances.size) {
      root.dataset.orbitTwilight = next;
      clearTimeout(lightingTimer);
      lightingTimer = setTimeout(() => root.removeAttribute("data-orbit-twilight"), duration + 50);
    }
    for (const view of instances.values()) view.sync(next === "dark", instant);
  }

  function scan() {
    for (const [button, view] of instances) {
      if (!view.host.isConnected || !button.contains(view.host)) instances.delete(button);
    }
    for (const button of document.querySelectorAll(selector)) {
      if (!instances.has(button)) mount(button, resolved() === "dark");
    }
  }

  function start() {
    previous = resolved();
    scan();
    const themeObserver = new MutationObserver(syncTheme);
    const options = {attributes:true, attributeFilter:["data-theme"]};
    themeObserver.observe(root, options);
    themeObserver.observe(document.body, options);

    // About and the legacy practice views construct or replace their navigation
    // after page load. Ignore icon repaints and unrelated text mutations.
    new MutationObserver(records => {
      for (const view of instances.values()) {
        if (!view.host.isConnected) return scan();
      }
      for (const record of records) {
        for (const node of record.addedNodes) {
          if (node.nodeType !== Node.ELEMENT_NODE || node instanceof SVGElement) continue;
          if (node.matches(selector) || (node.childElementCount && node.querySelector(selector))) return scan();
        }
      }
    }).observe(document.body, {childList:true, subtree:true});

    reduced.addEventListener("change", () => {
      clearTimeout(lightingTimer);
      root.removeAttribute("data-orbit-twilight");
      for (const view of instances.values()) view.sync(resolved() === "dark", true);
    });
  }
  if (document.body) start();
  else document.addEventListener("DOMContentLoaded", start, {once:true});
})();
