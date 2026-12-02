(() => {
  "use strict";
  window.OrbitMvcSubscriptions = {
    async startLab() {
      const schoolId = new URLSearchParams(location.search).get("schoolId") || "";
      const key = "orbit.mvc.lab.session." + (schoolId || "personal");
      const body = new FormData();
      const verification = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
      if (!verification) return false;
      body.set("__RequestVerificationToken", verification);
      if (schoolId) body.set("schoolId", schoolId);
      let token = sessionStorage.getItem(key);
      if (!token) {
        token = Array.from(crypto.getRandomValues(new Uint8Array(32)), byte =>
          byte.toString(16).padStart(2, "0")).join("").toUpperCase();
        sessionStorage.setItem(key, token);
      }
      body.set("token", token);
      try {
        const response = await fetch("/api/subscriptions/lab-session", {
          method: "POST", credentials: "same-origin", body
        });
        if (!response.ok) {
          if (response.status === 403) sessionStorage.removeItem(key);
          window.alert(response.status === 400
            ? "حدد المدرسة قبل تشغيل المختبر."
            : "لا تسمح الباقة بتشغيل جلسة مختبر جديدة حاليًا.");
          return false;
        }
        const result = await response.json();
        if (result.token) sessionStorage.setItem(key, result.token);
        return result.allowed === true;
      } catch {
        window.alert("تعذر التحقق من جلسة المختبر. حاول مجددًا.");
        return false;
      }
    }
  };
})();
