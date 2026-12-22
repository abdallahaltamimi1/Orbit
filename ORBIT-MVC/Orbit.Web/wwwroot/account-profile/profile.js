(() => {
  const page = document.querySelector(".pf-page");
  if (!page) return;

  // Request only the small profile fragment from the existing signed-in view.
  // Keep the dashboard link usable if the request fails or scripting is off.
  async function load(slot, retrying = false) {
    const link = slot.querySelector("a");
    slot.setAttribute("aria-busy", "true");
    if (link) slot.replaceChildren(slot.dataset.loading);
    else slot.replaceChildren();
    try {
      const response = await fetch(slot.dataset.pfLoad, {
        mode: "same-origin", cache: "no-store", redirect: "error", signal: AbortSignal.timeout(12000)
      });
      if (!response.ok) throw new Error();
      const doc = new DOMParser().parseFromString(await response.text(), "text/html");
      const result = doc.querySelector("[data-pf-result]");
      if (!result) throw new Error();
      if (!result.childElementCount) {
        if (link) slot.closest("section").hidden = true;
        else slot.hidden = true;
        return;
      }
      slot.replaceChildren(result);
      slot.hidden = false;
    } catch {
      slot.hidden = false;
      const retry = document.createElement("button");
      retry.type = "button";
      retry.textContent = slot.dataset.retry;
      retry.className = "o-btn secondary sm";
      retry.addEventListener("click", () => load(slot, true));
      const actions = document.createElement("div");
      actions.className = "pf-links";
      actions.append(retry);
      if (link) actions.append(link);
      slot.replaceChildren(slot.dataset.failed, actions);
    } finally {
      slot.setAttribute("aria-busy", "false");
      if (retrying && document.activeElement === document.body) {
        const target = slot.querySelector("button") || slot.closest(".pf-panel").querySelector("h2");
        if (target && !target.closest("[hidden]")) {
          if (target.tagName === "H2") target.tabIndex = -1;
          target.focus();
        }
      }
    }
  }
  page.querySelectorAll("[data-pf-load]").forEach(slot => load(slot));

  const confirm = page.querySelector("[data-mismatch]");
  if (confirm) {
    const password = confirm.form.elements.NewPassword;
    const compare = () => confirm.setCustomValidity(
      confirm.value && confirm.value !== password.value ? confirm.dataset.mismatch : "");
    confirm.addEventListener("input", compare);
    password.addEventListener("input", compare);
  }

  // The vacancy return fragment must survive the normal MVC redirect.
  const editor = page.querySelector("[data-profile-editor]");
  if (editor && !new URL(editor.action).hash) editor.setAttribute("data-o-async", "");

  // The original text field remains the only submitted source of skills.
  const skills = editor?.elements.Skills;
  const list = page.querySelector(".pf-skill-list");
  if (skills && list) {
    function renderSkills() {
      const values = skills.value.split(/[,،;؛\r\n]/u).map(s => s.trim()).filter(Boolean);
      const fragment = document.createDocumentFragment();
      values.forEach((value, index) => {
        const chip = document.createElement("li");
        const text = document.createElement("bdi");
        text.textContent = value;
        const remove = document.createElement("button");
        remove.type = "button";
        remove.textContent = "×";
        remove.setAttribute("aria-label", list.dataset.remove + " " + value);
        file.addEventListener("change", () => {
    byId("filename").textContent = file.files[0]?.name || "";
    photo.querySelector('[role="alert"]').textContent = "";
  });
  remove.addEventListener("click", () => {
          values.splice(index, 1);
          skills.value = values.join("\n");
          skills.dispatchEvent(new Event("input", { bubbles: true }));
          const next = list.children[index] || list.lastElementChild;
          (next?.querySelector("button") || skills).focus();
        });
        chip.append(text, remove);
        fragment.append(chip);
      });
      list.replaceChildren(fragment);
      list.hidden = !values.length;
    }
    skills.addEventListener("input", renderSkills);
    renderSkills();
  }

  const upload = editor?.elements.cv;
  if (upload) {
    const remove = editor.elements.removeCv;
    const selection = page.querySelector(".pf-selection");
    const error = page.querySelector("#cv-error");
    const check = () => {
      const file = upload.files[0];
      const invalid = file && (file.type !== "application/pdf" || !/\.pdf$/i.test(file.name) || !file.size || file.size > 5242880);
      const reason = invalid ? upload.dataset.invalid :
        file && remove?.checked ? upload.dataset.conflict : "";
      upload.setCustomValidity(reason);
      upload.setAttribute("aria-invalid", String(!!reason));
      error.textContent = reason;
      selection.hidden = !file;
      selection.querySelector("bdi").textContent = file?.name || "";
    };
    selection.querySelector("button").addEventListener("click", () => {
      upload.value = "";
      check();
      upload.focus();
    });
    upload.addEventListener("change", check);
    remove?.addEventListener("change", check);
    upload.closest(".pf-picker").classList.add("pf-enhanced");
    check();
  }
  page.querySelector(".validation-summary-errors")?.focus();
})();

// Only self-profile pages render the controls. A directory visitor must never
// see their own photo or title on somebody else's portfolio.
(() => {
  const details = document.getElementById("pf-details");
  if (!details) return;
  const byId = id => document.getElementById("pf-" + id);
  const photo = byId("photo"), title = byId("title");
  const file = byId("file"), headline = byId("headline");
  const remove = byId("remove"), retry = byId("retry"), refresh = byId("refresh");
  const editPhoto = byId("edit-photo"), editTitle = byId("edit-title");
  const image = byId("image"), outcome = details.querySelector(".pf-outcome");
  const token = details.querySelector('input[name="__RequestVerificationToken"]').value;
  const labels = details.dataset;
  let profile;

  function render() {
    const url = profile.photoUrl;
    if (!url || image.getAttribute("src") !== url) {
      image.hidden = true;
      if (url) image.src = url;
      else image.removeAttribute("src");
    }
    document.dispatchEvent(new CustomEvent("orbit:account-photo", { detail: url }));
    remove.hidden = !url;
    file.accept = profile.photoTypes.join(",");
    editPhoto.hidden = false;
    editTitle.hidden = !profile.canEditTitle;
    editTitle.setAttribute("aria-label", profile.title ? profile.title + " — " + editTitle.title : editTitle.querySelector("span").textContent);
    headline.maxLength = profile.titleMaxLength;
    byId("subtitle").textContent = profile.title || "";
  }
  image.onload = () => { image.hidden = !profile.photoUrl; };
  image.onerror = () => { image.hidden = true; };

  async function load() {
    retry.hidden = true;
    outcome.textContent = "";
    try {
      const response = await fetch("/account/profile-details", {
        cache: "no-store", redirect: "error", signal: AbortSignal.timeout(12000)
      });
      if (!response.ok) throw new Error();
      profile = await response.json();
      render();
    } catch {
      outcome.textContent = labels.failed;
      retry.hidden = false;
    }
  }

  function open(dialog) {
    outcome.textContent = "";
    dialog.querySelector('[role="alert"]').textContent = "";
    file.value = "";
    byId("filename").textContent = "";
    headline.value = profile.title || "";
    refresh.hidden = true;
    dialog.showModal();
  }

  async function save(dialog, path, body) {
    const error = dialog.querySelector('[role="alert"]');
    const controls = dialog.querySelectorAll("button, input");
    error.textContent = "";
    dialog.setAttribute("aria-busy", "true");
    controls.forEach(control => control.disabled = true);
    try {
      const response = await fetch(path, {
        method: "POST", body, redirect: "error", signal: AbortSignal.timeout(30000),
        headers: { RequestVerificationToken: token, "X-Requested-With": "XMLHttpRequest" }
      });
      if (response.status === 409 && dialog === title) {
        error.textContent = labels.conflict;
        refresh.hidden = false;
        return;
      }
      const data = await response.json();
      if (!response.ok) {
        error.textContent = data.error || labels.failed;
        return;
      }
      Object.assign(profile, data);
      render();
      dialog.close();
      outcome.textContent = labels.saved;
    } catch {
      error.textContent = labels.failed;
    } finally {
      dialog.removeAttribute("aria-busy");
      controls.forEach(control => control.disabled = false);
    }
  }

  for (const dialog of [photo, title]) {
    dialog.addEventListener("cancel", event => {
      if (dialog.hasAttribute("aria-busy")) event.preventDefault();
    });
    dialog.querySelector("form").addEventListener("submit", event => {
      event.preventDefault();
      if (dialog.hasAttribute("aria-busy")) return;
      const data = new FormData(event.target);
      if (dialog === title) data.set("Version", profile.version);
      else if (!file.files[0]?.size || file.files[0].size > profile.photoMaxBytes) {
        dialog.querySelector('[role="alert"]').textContent = labels.invalid;
        return;
      }
      save(dialog, event.target.action, data);
    });
  }
  remove.addEventListener("click", async () => {
    if (await window.OrbitUI.confirm({ message: remove.dataset.question, tone: "danger" })) save(photo, "/account/photo/delete");
  });
  editPhoto.addEventListener("click", () => open(photo));
  editTitle.addEventListener("click", () => open(title));
  retry.addEventListener("click", load);
  refresh.addEventListener("click", () => location.reload());
  // The shared workspace initializes the two account avatars on DOMContentLoaded.
  document.addEventListener("DOMContentLoaded", load, { once: true });
})();
