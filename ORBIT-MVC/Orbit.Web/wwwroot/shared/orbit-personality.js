// Presentation-only phrase catalog. Never derive an outcome from assistant prose.
(function (scope) {
  "use strict";
  // Each row has neutral Jordanian, formal Arabic, English, then optional masculine variants.
  const catalog = {
    greeting: ["يا هلا فيك!|أهلين وسهلين!", "مرحباً بك!|أهلاً بك!", "Hello!|Good to see you!", "قوّك يا النشمي!"],
    welcome: ["يا هلا والله، نوّرت!|نورتنا، يا مية هلا!", "أهلاً وسهلاً!|مرحباً بعودتك!", "Welcome!|Glad you’re here!"],
    ack: ["من عيوني!|على راسي!", "وصل طلبك.|تلقّيت طلبك.", "Got it.|Request received.", "أبشر، من عيوني!"],
    processing: ["ثواني بس…|لحظة وبرجعلك…", "لحظة من فضلك…|جارٍ المعالجة…", "One moment…|Working on it…", "ثواني يا نشمي"],
    success: ["تمّت!|هيك تمام!", "تم بنجاح.|اكتملت العملية.", "Done!|All set!", "تمّت يا غالي!"],
    correct: ["والله كفو!|يا سلام، صح!", "إجابة صحيحة!|أحسنت!", "Correct!|Well done!"],
    achievement: ["قدّها وقدود!|يا سلام عالإنجاز!", "إنجاز رائع!|تقدّم مميّز!", "Great achievement!|Excellent progress!"],
    complete: ["يعطيك العافية، خلص الدرس!|هيك خلّصنا الدرس، كفو!", "اكتمل الدرس.|أتممت الدرس بنجاح.", "Lesson complete!|You finished the lesson!", "وحش والله، يعطيك العافية!"],
    incorrect: ["بسيطة، جرّب كمان مرة|ولا يهمك، في محاولة كمان", "لنحاول مجدداً.|حاول مرة أخرى.", "Try once more.|Let’s try again."],
    silent: ["ما وصلني صوت، ممكن نعيدها؟|ما سمعت إشي، نعيد؟", "لم أسمع صوتاً. هل نعيد المحاولة؟|لم يُلتقط صوت. حاول مجدداً.", "No speech detected. Try again.|I didn’t hear anything. Try again.", "يا زلمة مش سامعك، عيدها"],
    unclear: ["ممكن توضيح شوي؟|شو المقصود بالضبط؟", "يرجى توضيح الطلب.|هل يمكن إضافة تفاصيل؟", "Could you clarify?|Can you add a little detail?", "يا زلمة مش فاهم عليك، وضّحلي شوي"],
    retry: ["بسيطة، منجرّب كمان مرة|ولا يهمك، نعيدها؟", "يرجى إعادة المحاولة.|يمكن المحاولة مجدداً.", "Please retry.|Try again in a moment.", "بسيطة، جرّب مرة ثانية"],
    empty: ["لهسا ما في إشي هون|لسّا ما في إشي هون", "لا توجد عناصر بعد.|لا يوجد محتوى حالياً.", "Nothing here yet.|No items yet."],
    farewell: ["الله معك!|بنشوفك على خير!", "إلى اللقاء.|مع السلامة.", "See you soon!|Goodbye!", "الله معك يا نشمي"]
  };

  function create(culture, storage, session) {
    const key = "orbit.communication.v1";
    const styles = ["jo", "ar", "en"];
    let style = culture.startsWith("en") ? "en" : "jo";
    let addressMode = "neutral";
    try {
      const saved = storage?.getItem(key);
      if (styles.includes(saved)) style = saved;
      if (storage?.getItem(key + ".address") === "male") addressMode = "male";
    } catch { /* Private browsing may block preferences. */ }
    const counts = new Map();
    function phrase(event, address = addressMode) {
      if (!Object.hasOwn(catalog, event)) return "";
      const row = catalog[event];
      const variants = row[styles.indexOf(style)].split("|");
      if (style === "jo" && address === "male" && row[3]) variants.unshift(row[3]);
      const index = [key, style, address, event].join(".");
      let count = counts.get(index);
      if (count === undefined) {
        try { count = Number(session?.getItem(index)) || 0; } catch { count = 0; }
      }
      const next = (count + 1) % variants.length;
      counts.set(index, next);
      try { session?.setItem(index, String(next)); } catch { /* In-memory rotation still works. */ }
      return variants[count % variants.length];
    }
    return {
      phrase,
      get style() { return style; },
      get masculine() { return addressMode === "male"; },
      setMasculine(enabled) {
        addressMode = enabled ? "male" : "neutral";
        try { storage?.setItem(key + ".address", addressMode); } catch { /* This tab only. */ }
      },
      setStyle(value) {
        if (!styles.includes(value)) return;
        style = value;
        try { storage?.setItem(key, style); } catch { /* This tab only. */ }
      }
    };
  }
  if (typeof module !== "undefined" && module.exports) module.exports = create;
  else {
    let local, session;
    try { local = scope.localStorage; session = scope.sessionStorage; } catch { /* Optional. */ }
    const culture = document.querySelector('meta[name="orbit-culture"]')?.content || document.documentElement.lang;
    scope.OrbitPersonality = create(culture, local, session);
  }
})(globalThis);
