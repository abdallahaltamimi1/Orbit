// What the reading companion says by itself. Fixed sentences only: nothing here is sent anywhere or comes from the assistant.
// roles: the value of data-role on the chat. pages: tested against the address, and only for the roles that are named (all when none is).
window.OrbitCompanionLines = {
  hover: { ar: "كيف يمكنني المساعدة؟", en: "How can I help?" },
  all: [
    { ar: "ما أجمل منصة أوربت!", en: "What a beautiful platform ORBIT is!" },
    { ar: "أطمح أن تصبح أوربت أقوى منصة تعليمية في العالم!", en: "I dream of ORBIT becoming the strongest learning platform in the world!" }
  ],
  roles: {
    Student: [
      { ar: "هل أنت مستعد لتعلم شيء جديد اليوم؟", en: "Are you ready to learn something new today?" },
      { ar: "كل سؤال هو بداية اكتشاف.", en: "Every question is the start of a discovery." }
    ],
    Teacher: [
      { ar: "المعلم المتميز لا يتوقف عن التعلم.", en: "A great teacher never stops learning." },
      { ar: "درس جيد اليوم يصنع فرقًا كبيرًا غدًا.", en: "A good lesson today makes a big difference tomorrow." }
    ],
    SchoolAdmin: [
      { ar: "المدارس العظيمة تبدأ بمعلمين متميزين.", en: "Great schools begin with outstanding teachers." }
    ],
    PlatformAdmin: [
      { ar: "معاً نصنع تجربة تعليمية أفضل.", en: "Together we create a better learning experience." }
    ]
  },
  pages: [
    // A teacher who looks for a position or prepares the portfolio is an applicant
    { path: /^\/(applications|jobs|recruitment|vacancies|account\/(teaching-profile|teacher-invitations)|teachers\/)/i, roles: ["Teacher"], lines: [{ ar: "خبراتك تستحق أن يراها العالم!", en: "Your experience deserves to be seen by the world!" }] },
    { path: /recruitment|vacanc|applicants/i, roles: ["SchoolAdmin"], lines: [{ ar: "المعلم المناسب يغيّر مستقبل صف كامل.", en: "The right teacher changes the future of a whole class." }] },
    { path: /^\/(lab|car-lab)/i, lines: [{ ar: "في المختبر، التجربة هي أفضل معلم.", en: "In the lab, trying things out is the best teacher." }] },
    { path: /^\/exchange/i, lines: [{ ar: "كل كتاب يستحق قارئًا جديدًا.", en: "Every book deserves a new reader." }] },
    { path: /^\/learning-materials/i, lines: [{ ar: "كتب جديدة؟ هذه صفحتي المفضلة!", en: "New books? This is my favourite page!" }] },
    { path: /reports/i, lines: [{ ar: "خلف كل رقم قصة تستحق القراءة.", en: "Behind every number is a story worth reading." }] },
    { path: /academic|timetable|schedul/i, roles: ["SchoolAdmin"], lines: [{ ar: "التخطيط الجيد نصف النجاح.", en: "Good planning is half of success." }] },
    { path: /^\/(teacher\/(lesson|ai-studio)|lesson-planner)/i, roles: ["Teacher"], lines: [{ ar: "تحضير جيد يعني حصة رائعة.", en: "Good preparation makes a wonderful lesson." }] },
    { path: /channel/i, roles: ["Student", "Teacher"], lines: [{ ar: "نتعلم أكثر عندما نتعلم معًا.", en: "We learn more when we learn together." }] }
  ],
  // Nobody is interrupted during an exam or a quiz
  quiet: /quiz|exam|practice/i
};
