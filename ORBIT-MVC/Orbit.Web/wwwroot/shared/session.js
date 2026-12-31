(() => {
  "use strict";
  const A = OrbitAuth,
    u = A.current(),
    here = location.pathname,
    publicPage = here === "/" ||
      /^\/(account\/(login|school-login|register|school-register)|pricing|lessons|lesson|lab|car-lab|channels|channel|jobs|school\/teachers|teachers|lesson-planner|exchange)(\/|$)/.test(
        here,
      );
  if (publicPage) return;
  if (u?.role === "admin") {
    location.replace("/admin/school-reviews");
    return;
  }
  const roleHome = (role) => "/" + (role === "teacher" || role === "school" ? role : "student") + "/dashboard";
  if (!u?.email || !["student", "teacher", "school"].includes(u.role)) {
    location.replace(
      "/account/login?next=" + encodeURIComponent(location.pathname + location.search),
    );
    return;
  }
  const teacherOnly = /^\/(teacher|lesson-planner|jobs|applications)(\/|$)/.test(here),
    studentOnly = /^\/(student|exchange)(\/|$)/.test(here),
    schoolOnly = /^\/school\/(dashboard|management)(\/|$)/.test(here);
  if (
    (teacherOnly && u.role !== "teacher") ||
    (studentOnly && u.role !== "student") ||
    (schoolOnly && u.role !== "school") ||
    (/^\/notifications(\/|$)/.test(here) && u.role === "student")
  ) {
    location.replace(roleHome(u.role));
    return;
  }
  const p = A.get("orbit.student.v1", {});
  const appearance = A.get("orbit.settings.appearance", null);
  if (["light", "dark", "auto"].includes(appearance)) {
    p.theme = appearance === "auto"
      ? matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light"
      : appearance;
    A.set("orbit.student.v1", p);
    localStorage.setItem("orbitTheme", p.theme);
  }
  p.mood = localStorage.getItem("orbit.motion.preference") || "fun";
  A.set("orbit.student.v1", p);
  localStorage.setItem("orbitMood", p.mood);
  const db = A.get("orbit.channels.v2", {});
  db.role = u.role;
  db.joined = A.get("orbit.memberships.v3", {})[u.email] || [];
  A.set("orbit.channels.v2", db);
  document.addEventListener("DOMContentLoaded", () => {
    document.body.dataset.theme = p.theme || "light";
    document.body.dataset.mood = p.mood;
    document
      .querySelectorAll('.demo-role,.student-preview,[data-action="student-view"]')
      .forEach((el) => el.remove());
  });
})();
