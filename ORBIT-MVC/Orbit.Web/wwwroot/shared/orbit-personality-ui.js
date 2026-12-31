// Decorate only known UI outcomes. Never change a server answer, validation or decision.
(() => {
  "use strict";
  const service = window.OrbitPersonality;
  if (!service || service.show) return;
  function show(host, event, name) {
    if (!host || host.querySelector(":scope > .op-line")) return;
    const text = service.phrase(event);
    if (!text) return;
    const line = document.createElement("span");
    line.className = "op-line";
    line.dataset.event = event;
    line.dir = "auto";
    line.textContent = text;
    if (name) line.append(" ", name);
    host.prepend(line);
    return line;
  }
  service.show = show;

  function preferences() {
    const settings = document.querySelector('#appearance, .settings-world');
    if (!settings) return;
    const label = document.createElement("label");
    label.className = "op-preference";
    const en = document.documentElement.lang.startsWith("en");
    label.append(en ? "Communication style" : "أسلوب التواصل");
    const select = document.createElement("select");
    select.add(new Option("العربية الأردنية", "jo"));
    select.add(new Option("العربية الفصحى", "ar"));
    select.add(new Option("English", "en"));
    select.value = service.style;
    const address = document.createElement("label");
    const male = document.createElement("input");
    male.type = "checkbox";
    male.checked = service.masculine;
    address.append(male, en ? " Use masculine Jordanian expressions" : " استخدم عبارات المخاطبة بالمذكّر");
    address.hidden = service.style !== "jo";
    male.onchange = () => {
      service.setMasculine(male.checked);
      sample.textContent = service.phrase("greeting");
    };
    const sample = document.createElement("span");
    sample.dir = "auto";
    sample.setAttribute("role", "status");
    select.onchange = () => {
      service.setStyle(select.value);
      address.hidden = service.style !== "jo";
      sample.textContent = service.phrase("welcome");
    };
    label.append(select, sample);
    settings.append(label, address);
  }

  function init() {
    preferences();
    const greeting = document.querySelector(".sd-greeting, .th-welcome h1");
    const name = greeting?.querySelector("bdi");
    if (name) {
      greeting.replaceChildren();
      show(greeting, "greeting", name);
    }
    // Keep the school's name, workspace label and year status intact.
    show(document.querySelector(".school-welcome .o-eyebrow"), "greeting");
    const hero = document.querySelector('#community-title, [data-orbit-page="hompage"] #hero h1');
    if (hero) show(hero, "welcome");

    // The visitor guide has a separate, local directory search. Leave its answers alone.
    const guide = document.querySelector("#pa-panel");
    if (guide) {
      new MutationObserver(() => {
        if (!guide.hidden && guide.dataset.view === "searching")
          show(guide.querySelector("[data-message]"), "ack");
      }).observe(guide, { attributes:true, attributeFilter:["data-view"] });
    }

    const chat = document.querySelector("#oc-messages");
    if (chat) {
      const launcher = document.getElementById("oc-launcher");
      document.querySelector('#orbit-chat [data-oc="close"]')?.addEventListener("click", () => {
        if (!launcher) return;
        const line = show(launcher, "farewell");
        if (line) setTimeout(() => line.remove(), 2000);
      });
      const decorate = message => {
        if (!message.matches(".oc-msg.ai:not(.error)")) return;
        if (message.hasAttribute("data-typing")) {
          const line = show(message, "ack");
          if (line) setTimeout(() => {
            if (line.isConnected) line.textContent = service.phrase("processing");
          }, 1600);
        } else if (message.querySelector(".oc-choice")) show(message, "unclear");
        else if (message === chat.firstElementChild && !chat.querySelector(".user")) show(message, "welcome");
      };
      chat.querySelectorAll(".oc-msg.ai").forEach(decorate);
      new MutationObserver(records => {
        for (const record of records) for (const node of record.addedNodes)
          if (node.nodeType === 1) decorate(node);
      }).observe(chat, {childList:true});
    }

    // Late-rendered feedback includes the new tutor on the integration branch.
    const targets = {
      ".sl-feedback.is-right": "correct", ".sl-feedback.is-wrong": "incorrect",
      ".sl-end": "complete", ".student-earned-achievements:has(.is-earned)": "achievement",
      ".learn-streak": "achievement"
    };
    const informal = /^(?:\/(?:student-dashboard|student-ai|student|learn|practice|quiz|achievements|lessons?|lab|teacher-dashboard|settings)(?:\/|$)|\/$)/i.test(location.pathname);
    if (informal) targets[".o-toast.success .o-toast-text"] = "success";
    const selector = [...Object.keys(targets), ".q-verdict > b"].join(",");
    function decorate(host) {
      if (host.matches(".q-verdict > b")) {
        const footer = host.closest(".q-play footer");
        const event = footer?.classList.contains("is-right") ? "correct"
          : footer?.classList.contains("is-wrong") ? "incorrect" : null;
        if (event) {
          host.textContent = service.phrase(event);
          host.dataset.event = event;
          host.classList.add("op-line");
        }
        return;
      }
      for (const [key, event] of Object.entries(targets)) {
        if (host.matches(key)) { show(host,event); break; }
      }
    }
    document.querySelectorAll(selector).forEach(decorate);
    new MutationObserver(records => {
      for (const record of records) for (const node of record.addedNodes) {
        if (node.nodeType !== 1 || node.classList.contains("op-line")) continue;
        if (node.matches(selector)) decorate(node);
        if (node.childElementCount) node.querySelectorAll(selector).forEach(decorate);
      }
    }).observe(document.body, {childList:true, subtree:true});
  }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init, {once:true});
  else init();
})();
