(() => {
  "use strict";
  const ar = () => document.documentElement.lang === "ar";
  const t = (en, arabic) => (ar() ? arabic : en);
  const root = () => document.getElementById("orbit-page");
  const user = () => window.OrbitAuth?.current();
  function dashboard() {
    if (
      location.pathname.startsWith("/car-lab") ||
      (location.pathname.includes("/lab/") &&
        new URLSearchParams(location.search).has("experiment"))
    )
      return "/lab";
    const role = user()?.role;
    return role === "teacher"
      ? "/teacher/dashboard"
      : role === "school"
        ? "/school/dashboard"
        : role === "student"
          ? "/student/dashboard"
          : "/";
  }
  // First part of every address that the Back button may return to.
  const routes = new Set(["", "about", "contact", "account", "student", "teacher", "school", "teachers", "lab", "car-lab", "lessons", "lesson",
    "channel-workspace", "exchange", "jobs", "applications", "notifications", "lesson-planner", "pricing"]);
  function safe(url) {
    try {
      const value = new URL(url, location.href),
        parts = value.pathname.split("/").filter(Boolean);
      if (
        value.origin !== location.origin ||
        !routes.has(parts[0] || "") ||
        value.pathname + value.search === location.pathname + location.search ||
        /^\/account\/(login|school-login|register|school-register|logout)(\/|$)/.test(value.pathname)
      )
        return null;
      const role = user()?.role;
      const restricted = {
        student: "student",
        exchange: "student",
        teacher: "teacher",
        "lesson-planner": "teacher",
        jobs: "teacher",
        applications: "teacher",
        school: "school",
        pricing: "professional",
      };
      if (
        restricted[parts[0]] &&
        (restricted[parts[0]] === "professional"
          ? !["teacher", "school"].includes(role)
          : restricted[parts[0]] !== role)
      )
        return null;
      return value.pathname + value.search;
    } catch {
      return null;
    }
  }
  function fallbackDestination() {
    const target = dashboard(),
      url = new URL(target, location.href);
    return url.pathname + url.search === location.pathname + location.search
      ? "/"
      : target;
  }
  function backDestination() {
    let prior = null;
    try {
      const marker = sessionStorage.getItem("orbit.back.arrival");
      if (marker === location.pathname + location.search) {
        sessionStorage.removeItem("orbit.back.arrival");
        return fallbackDestination();
      }
      prior = safe(document.referrer);
    } catch {}
    return prior || fallbackDestination();
  }
  const onLanding = () => location.pathname === "/";
  function mountBack() {
    if (!root() || onLanding() || location.pathname.startsWith("/contact")) return;
    const host =
      document.querySelector(".login-container") ||
      document.querySelector("#orbit-page .wrap") ||
      document.querySelector("#orbit-page main");
    if (!host) return;
    document.querySelectorAll(".orbit-return,.lab-back,#orbit-back").forEach((el) => el.remove());
    if (host.querySelector(":scope>.orbit-top-back")) return;
    const link = document.createElement("a");
    link.className = "orbit-top-back";
    link.href = backDestination();
    link.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 12H4m6-6-6 6 6 6"/></svg><span>${t("Back", "العودة")}</span>`;
    link.addEventListener("click", () => {
      try {
        sessionStorage.setItem(
          "orbit.back.arrival",
          new URL(link.href).pathname + new URL(link.href).search,
        );
      } catch {}
    });
    host.prepend(link);
  }
  function studentOrder() {
    if (user()?.role !== "student") return;
    const milestones = document.getElementById("milestones");
    if (milestones && milestones.parentElement.lastElementChild !== milestones)
      milestones.parentElement.append(milestones);
    const quick = document.querySelector(".quick-grid");
    const achievement = quick?.querySelector('a[href*="/student/achievements"]');
    if (achievement && quick.lastElementChild !== achievement) quick.append(achievement);
  }
  function imageFallback() {
    document.querySelectorAll(".experiment-image img").forEach((image) => {
      if (image.dataset.fallbackReady) return;
      image.dataset.fallbackReady = "true";
      image.addEventListener("error", () => {
        const fallback = document.createElement("div");
        fallback.className = "lab-image-fallback";
        fallback.setAttribute("role", "img");
        fallback.setAttribute("aria-label", t("Car motion diagram", "رسم لحركة السيارة"));
        fallback.innerHTML =
          '<svg viewBox="0 0 500 240" aria-hidden="true"><path d="M30 195H470M130 145l35-55h155l45 55h35v35H95v-35Z" fill="none" stroke="currentColor" stroke-width="5"/><circle cx="155" cy="180" r="20" fill="currentColor"/><circle cx="340" cy="180" r="20" fill="currentColor"/><path d="M380 80h70l-15-15m15 15-15 15" stroke="currentColor" stroke-width="5" fill="none"/></svg>';
        image.replaceWith(fallback);
      });
      if (image.complete && !image.naturalWidth) image.dispatchEvent(new Event("error"));
    });
  }
  function loginLanguage() {
    if (!/^\/account\/(login|school-login)$/.test(location.pathname)) return;
    const prefs = window.OrbitAuth?.get("orbit.student.v1", {});
    if (prefs?.lang) {
      document.documentElement.lang = prefs.lang;
      document.documentElement.dir = prefs.lang === "ar" ? "rtl" : "ltr";
    }
    if (!ar()) return;
    const set = (selector, text) => {
      const e = document.querySelector(selector);
      if (e) e.textContent = text;
    };
    set(".login-small-title", "أهلًا بعودتك");
    set(
      ".login-heading h2",
      location.pathname.includes("school-login") ||
        new URLSearchParams(location.search).get("role") === "school"
        ? "تسجيل دخول المدرسة"
        : "تسجيل الدخول إلى حسابك",
    );
    set(".login-heading p", "تابع من حيث توقفت.");
    set("label[for=email]", "البريد الإلكتروني");
    set("label[for=password]", "كلمة المرور");
    set(".login-button .button-text", "تسجيل الدخول");
    set(".visual-badge", "✦ تابع رحلتك");
    set(".visual-content p", "عُد إلى عالمك التعليمي وتابع الاستكشاف والتعليم والنمو.");
    set(".visual-footer", "تعلّم. علّم. اكتشف.");
    document.querySelector("#password").placeholder = "أدخل كلمة المرور";
    document.querySelector("#passwordToggle").setAttribute("aria-label", "إظهار كلمة المرور");
    const signup = document.querySelector(".signup-text"),
      signupLink =
        signup.querySelector("a")?.getAttribute("href") || "/account/register";
    signup.innerHTML = "جديد في ORBIT؟ <a>أنشئ حسابًا</a>";
    signup.querySelector("a").href = signupLink;
  }
  function scan() {
    mountBack();
    studentOrder();
    imageFallback();
  }
  document.addEventListener("DOMContentLoaded", () => {
    scan();
    let queued = false;
    new MutationObserver(() => {
      if (!queued) {
        queued = true;
        queueMicrotask(() => {
          queued = false;
          scan();
        });
      }
    }).observe(root() || document.body, { childList: true, subtree: true });
  });
  window.OrbitNavigation = { safe, backDestination };
})();
