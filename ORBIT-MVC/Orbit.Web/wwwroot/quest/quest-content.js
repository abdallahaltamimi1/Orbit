/* Bilingual interface and offline design-preview samples. Student questions come from QuestDeck. */
(() => {
  'use strict';
  const Q = window.Quest = {};
  Q.lang = document.documentElement.lang === 'ar' ? 'ar' : 'en';

  // A bilingual value is [arabic, english]; a plain string is shown as it is in both languages.
  // Sums inside an Arabic sentence are isolated left-to-right, so "9 × 4 = 36" is not shown back to front.
  const sum = /[0-9x]+(?:\.[0-9]+)?(?: ?[×÷+−=] ?[0-9x]+(?:\.[0-9]+)?)+/g;
  Q.tx = (value) => {
    if (!Array.isArray(value)) return String(value);
    return Q.lang === 'ar' ? value[0].replace(sum, '\u2066$&\u2069') : value[1];
  };

  const words = {
    sample: ['معاينة تجريبية · بيانات وهمية', 'Design preview · sample data'],
    practiceOnly: ['تدريب تجريبي: لا يُحفظ في حسابك', 'Practice preview: not saved to your account'],
    record: ['سجلّك في ORBIT', 'Your ORBIT record'], recorded: ['من نشاطك المسجّل', 'From your recorded activity'],
    recordText: ['محسوب من دروسك وواجباتك المسجّلة.', 'Counted from your recorded lessons and assignments.'],
    realWeek: ['تحدّيات أسبوعك المسجّلة', 'Your recorded weekly challenges'],
    realBadges: ['أوسمتك في ORBIT', 'Your ORBIT badges'], practiceBadges: ['أوسمة التدريب التجريبي', 'Practice preview badges'],
    leagueClosed: ['الدوري لم يبدأ بعد', 'The league has not started'],
    leagueText: ['يُفتح الدوري بعد اعتماد قواعد المنافسة. لا يوجد ترتيب لأحد حالياً.', 'The league opens once the competition rules are approved. Nobody is ranked yet.'],
    brandSub: ['رحلة التعلم', 'The learning journey'],
    continue: ['تابع رحلتك', 'Continue journey'],
    galaxy: ['المجرّة', 'Galaxy'], league: ['دوري النجوم', 'Star league'], hangar: ['المرآب', 'Hangar'],
    badges: ['الأوسمة', 'Badges'], practice: ['تدرّب على أخطائك', 'Practice mistakes'],
    level: ['المستوى', 'Level'], xp: ['نقاط', 'XP'], streak: ['أيام متتالية', 'day streak'],
    daily: ['تحدّي اليوم', 'Daily challenge'], weekly: ['تحدّي الأسبوع', 'Weekly challenge'],
    dailyText: ['أكمل مهمة واحدة', 'Finish one mission'], weeklyText: ['اجمع 200 نقطة', 'Earn 200 XP'],
    reward: ['الجائزة', 'Reward'], claimed: ['تم!', 'Done!'],
    land: ['اهبط على الكوكب', 'Land on planet'], done: ['مكتمل', 'complete'],
    hello: ['أهلاً أيها المستكشف! أي كوكب نزور اليوم؟', 'Hello, explorer! Which planet shall we visit today?'],
    flying: ['تمسّك جيداً… ننطلق!', 'Hold on tight… here we go!'],
    arrived: ['وصلنا! اتبع المسار المضيء.', 'We made it! Follow the glowing route.'],
    lockedMsg: ['هذه المنطقة مغلقة. أكمل المهمة المضيئة أولاً.', 'Still locked. Finish the glowing mission first.'],
    back: ['الكواكب', 'Planets'], mission: ['المهمة', 'Mission'], gate: ['بوابة النجمة', 'Star gate'],
    locked: ['مغلقة', 'Locked'], available: ['متاحة', 'Available'], completed: ['مكتملة', 'Completed'],
    learn: ['تعلّم', 'Learning'], challenge: ['تحدٍّ', 'Challenge'],
    learnText: ['محاولات غير محدودة مع الشرح', 'Unlimited tries, with explanations'],
    challengeText: ['3 قلوب ونقاط مضاعفة', '3 hearts, double XP'],
    start: ['ابدأ', 'Start'], close: ['إغلاق', 'Close'], quit: ['مغادرة المهمة', 'Leave mission'],
    check: ['تحقّق', 'Check'], next: ['التالي', 'Continue'], retry: ['حاول مجدداً', 'Try again'],
    right: [['أحسنت!', 'Nicely done!'], ['رائع، استمر!', 'Brilliant, keep going!'], ['إجابة نجمية!', 'Stellar answer!']],
    wrong: [['ليست بعد… أنت قريب!', 'Not yet… you are close!'], ['لا بأس، الخطأ خطوة للأمام.', 'That is fine, mistakes move you forward.']],
    answerIs: ['الإجابة الصحيحة:', 'Correct answer:'],
    think: ['فكّر على مهلك.', 'Take your time.'],
    listen: ['استمع', 'Listen'], listenSlow: ['ببطء', 'Slow'], noVoice: ['الصوت غير متاح في هذا المتصفح.', 'Audio playback is unavailable in this browser.'],
    stopRecord: ['إيقاف التسجيل', 'Stop speaking'], micUnavailable: ['التعرّف الصوتي غير متاح. يمكنك المتابعة دون تقييم صوتي.', 'Speech recognition is unavailable. You can continue without a speech score.'],
    heard: ['سمعت:', 'Heard:'],
    deleteDigit: ['حذف الرقم', 'Delete digit'], clearDigits: ['مسح الأرقام', 'Clear numbers'],
    loadingRound: ['نحضّر التحدّي…', 'Preparing your challenge…'], checkingAnswer: ['نتحقّق من الإجابة…', 'Checking your answer…'], roundUnavailable: ['تعذّر الاتصال بالجولة. تحقّق من الاتصال ثم حاول مجدداً.', 'The round could not connect. Check your connection and try again.'],
    typeHere: ['اختر الكلمة المناسبة', 'Pick what fits'],
    dragHint: ['اسحب كل قطعة إلى مكانها، أو اضغطها ثم اضغط المكان.', 'Drag each piece home, or click it and then click the place.'],
    orderHint: ['اضغط القطع بالترتيب الصحيح.', 'Click the pieces in the right order.'],
    matchHint: ['صل كل عنصر بما يناسبه.', 'Connect each item with its partner.'],
    missionDone: ['اكتملت المهمة!', 'Mission complete!'], accuracy: ['الدقة', 'Accuracy'],
    bonus: ['مكافأة', 'Bonus'], backMap: ['العودة إلى الخريطة', 'Back to the map'], nextMission: ['المهمة التالية', 'Next mission'],
    outOfHearts: ['نفدت القلوب', 'Out of hearts'],
    outText: ['كل رائد فضاء يعيد المحاولة. جرّب وضع التعلّم ثم عُد أقوى!', 'Every astronaut tries again. Warm up in Learning and come back stronger!'],
    newRegion: ['اكتشفت منطقة جديدة!', 'New region discovered!'], explore: ['استكشفها', 'Explore it'],
    levelUp: ['ترقّيت مستوى!', 'Level up!'], newBadge: ['وسام جديد', 'New badge'],
    platform: ['منصة أوربت', 'ORBIT platform'], school: ['المدرسة', 'School'], klass: ['الصف', 'Class'],
    thisWeek: ['نقاط هذا الأسبوع', 'XP this week'], endsIn: ['ينتهي بعد 3 أيام', 'Ends in 3 days'], you: ['أنت', 'You'],
    independent: ['عرض كطالب مستقل', 'View as an independent student'],
    independentText: ['الطالب المستقل ينافس على مستوى المنصة فقط.', 'Independent students compete on the platform board only.'],
    privacy: ['أسماء مستعارة خيالية. لا تظهر أي هوية حقيقية.', 'Fictional nicknames. No real identities are shown.'],
    ship: ['سفينتك', 'Your ship'], paint: ['لون السفينة', 'Ship paint'], earnedOnly: ['تُكتسب بالتعلّم فقط، لا شراء.', 'Earned by learning only. Nothing is for sale.'],
    wear: ['استخدم', 'Use'], wearing: ['مستخدم', 'In use'], atLevel: ['المستوى', 'Level'],
    noMistakes: ['لا توجد أخطاء للمراجعة. ممتاز!', 'No mistakes to review. Excellent!'],
    review: ['ابدأ المراجعة', 'Start review'], waiting: ['أسئلة تنتظر المراجعة', 'questions waiting for review'],
    reset: ['إعادة ضبط المعاينة', 'Reset preview'], sound: ['الصوت', 'Sound'], theme: ['الوضع الليلي/النهاري', 'Light or dark'],
    otherLang: ['English', 'العربية'],
    tap: [['هيّا بنا!', 'Let us go!'], ['أنا معك خطوة بخطوة.', 'I am with you every step.'], ['ذلك دغدغني!', 'That tickles!'], ['جاهز لمغامرة جديدة؟', 'Ready for a new adventure?']],
    combo: ['ثلاث إجابات متتالية! أنت مشتعل!', 'Three in a row! You are on fire!'], comeback: ['رأيت؟ عرفتها هذه المرة!', 'See? You got it this time!'],
    idleHint: ['خذ وقتك، أنا هنا.', 'No rush, I am right here.'], inARow: ['متتالية', 'in a row'],
    newPart: ['قطعة جديدة لسفينتك!', 'A new part for your ship!'], great: ['رائع!', 'Awesome!'],
    chestTap: ['اضغط الصندوق لتفتحه', 'Tap the chest to open it'], parts: ['قطع السفينة', 'Ship parts'],
    fitted: ['مركّبة', 'Fitted'], removed: ['اضغط للتركيب', 'Click to fit'],

    home: ['تعلّم', 'Learn'], quests: ['التحديات', 'Quests'], choose: ['أي كوكب تستكشف اليوم؟', 'Which planet will you explore today?'],
    nextUpgrade: ['الترقية القادمة', 'Next upgrade'], allUpgrades: ['سفينتك مكتملة!', 'Your ship is complete!'], seeAll: ['عرض الكل', 'See all'],
    rank: ['ترتيبك', 'Your place'], unit: ['المنطقة', 'Region']
  };
  Q.t = (key) => Q.tx(words[key]);
  Q.pick = (key) => Q.tx(words[key][Math.floor(Math.random() * words[key].length)]);

  // ----- Planets and regions -----
  Q.planets = {
    math: { name: ['نوميريا', 'Numeria'], subject: ['الرياضيات', 'Mathematics'], tag: ['كوكب البلّورات والأنماط', 'The planet of crystals and patterns'],
      regions: [
        ['numbers', ['وادي الأعداد', 'Number Valley']], ['addsub', ['جسر الجمع والطرح', 'Plus & Minus Bridge']],
        ['muldiv', ['مزارع الضرب والقسمة', 'Multiply Farms']]] },
    lang: { name: ['ليكسيا', 'Lexia'], subject: ['اللغة الإنجليزية', 'English Language'], tag: ['كوكب الحكايات والكلمات', 'The planet of stories and words'],
      regions: [
        ['vocabulary', ['حديقة المفردات', 'Word Orchard']], 
        ['sentences', ['جسر الجُمَل', 'Sentence Bridge']], ['listening', ['خليج الأصداف', 'Echo Bay']],
        ['spelling', ['خلية التهجئة', 'Spelling Hive']]] }
  };
  if (document.getElementById('q-config')) {
    Q.planets.math.regions = [
      ['numbers', ['وادي العدّ', 'Counting Valley']], ['addsub', ['جسر الجمع والطرح', 'Plus & Minus Bridge']],
      ['muldiv', ['الضرب والقسمة · ١–١٢', 'Times Tables & Division · 1–12']], ['mixed', ['مدار العمليات الأربع', 'Mixed Orbit']]
    ];
    Q.planets.lang.regions = [
      ['listening', ['خليج الاستماع', 'Listening Bay']], ['writing', ['ورشة الكتابة', 'Writing Workshop']],
      ['speaking', ['مرصد المحادثة', 'Speaking Observatory']]
    ];
    Object.assign(words, {
      practiceOnly: ['رحلتك في ORBIT', 'Your ORBIT journey'], practiceBadges: ['أوسمة الرحلة', 'Quest badges'],
      recordText: ['يشمل نقاط المهمات المكتملة.', 'Includes XP from completed missions.'],
      learnText: ['تدرّب مع الشرح وكرّر المحاولة', 'Get hints and try again'],
      challengeText: ['٣ قلوب · محاولة واحدة لكل سؤال', '3 hearts · One try per question'],
      passed: ['أكملت المهمة سابقاً · تدريب بلا نقاط إضافية', 'Mission already cleared · Practice without extra XP'],
      target: ['أجب عن ٦٠٪ من الأسئلة من أول محاولة لفتح المهمة التالية.', 'Get 60% right on your first try to unlock the next mission.'],
      timed: ['سباق اختياري · حاول إنهاء الجولة خلال ٩٠ ثانية', 'Optional sprint · Aim for 90 seconds'],
      warmup: ['لنتمرّن مرة أخرى', 'Let’s practice again'],
      expired: ['انتهت الجولة. ابدأ جولة جديدة.', 'This round ended. Start a new round.'],
      session: ['تُتاح مراجعة الأخطاء خلال جلسة اللعب.', 'Missed questions are available during this play session.'],
      reviewDone: ['اكتملت المراجعة', 'Review complete'],
      sync: ['نحفظ النتيجة…', 'Saving your result…'],
      replay: ['أعد المهمة', 'Replay mission']
    });
  }
  Q.MISSIONS_PER_REGION = 4;

  // ----- Sample questions -----
  const mc = (q, options, a, why, extra) => ({ type: 'mc', q, options, a, why, ...extra });
  const fill = (q, before, after, choices, a, why) => ({ type: 'fill', q, before, after, choices, a, why });
  const order = (q, pieces, why) => ({ type: 'order', q, pieces, why });
  const match = (q, pairs, why) => ({ type: 'match', q, pairs, why });
  const drag = (q, bins, items, why) => ({ type: 'drag', q, bins, items, why });
  const visual = (kind, q, data, why) => ({ type: 'visual', kind, q, why, ...data });
  const choose = ['اختر الإجابة', 'Choose the answer'];

  Q.bank = {
    numbers: [
      mc(['أي عدد هو الأكبر؟', 'Which number is the largest?'], ['4 089', '4 809', '4 098', '4 890'], 3, ['قارن المئات أولاً: 8 مئات ثم 9 عشرات.', 'Compare hundreds first: 8 hundreds, then 9 tens.']),
      order(['رتّب من الأصغر إلى الأكبر', 'Order from smallest to largest'], ['17', '71', '107', '170', '701'], ['كلما زادت المنازل كبر العدد.', 'More places usually means a bigger number.']),
      visual('line', ['ضع المركبة على العدد 7', 'Land the pod on number 7'], { max: 10, a: 7 }, ['ابدأ من الصفر وعدّ سبع خطوات.', 'Start at zero and count seven steps.']),
      drag(['صنّف الأعداد', 'Sort the numbers'], [['زوجي', 'Even'], ['فردي', 'Odd']], [['12', 0], ['7', 1], ['30', 0], ['45', 1]], ['العدد الزوجي ينتهي بـ 0 أو 2 أو 4 أو 6 أو 8.', 'Even numbers end in 0, 2, 4, 6 or 8.']),
      fill(['أكمل النمط', 'Finish the pattern'], '5, 10, 15,', '', ['18', '20', '25'], '20', ['نضيف 5 في كل مرة.', 'We add 5 each time.'])],
    addsub: [
      visual('balance', ['وازن الميزان', 'Balance the scale'], { left: '9 + 6', base: 8, choices: [5, 6, 7, 9], a: 7 }, ['الطرفان متساويان: 9 + 6 = 8 + 7.', 'Both sides are equal: 9 + 6 = 8 + 7.']),
      mc(choose, ['62', '72', '63', '53'], 0, ['35 + 27: اجمع 35 + 25 ثم أضف 2.', '35 + 27: do 35 + 25, then add 2.'], { expr: '35 + 27 = ?' }),
      fill(['أكمل المعادلة', 'Complete the equation'], '50 −', '= 18', ['22', '32', '42'], '32', ['50 − 18 = 32.', '50 − 18 = 32.']),
      match(['صل العملية بناتجها', 'Match each sum'], [['14 + 9', '23'], ['40 − 15', '25'], ['8 + 8', '16'], ['31 − 4', '27']], ['احسب كل عملية ثم طابقها.', 'Work out each one, then match.']),
      mc(['كان مع سلمى 20 نجمة وأعطت 6. كم بقي؟', 'Salma had 20 stars and gave away 6. How many are left?'], ['26', '14', '16', '12'], 1, ['«أعطت» تعني الطرح.', '"Gave away" means subtract.'])],
    muldiv: [
      visual('array', ['كوّن حقلاً فيه 3 صفوف × 4 أعمدة', 'Grow a field with 3 rows × 4 columns'], { rows: 3, cols: 4 }, ['3 × 4 تعني ثلاثة صفوف في كل منها أربعة.', '3 × 4 means three rows of four.']),
      mc(choose, ['48', '54', '56', '64'], 2, ['7 × 8 = 56.', '7 × 8 = 56.'], { expr: '7 × 8 = ?' }),
      fill(['أكمل', 'Complete'], '36 ÷', '= 9', ['3', '4', '6'], '4', ['لأن 9 × 4 = 36.', 'Because 9 × 4 = 36.']),
      match(['صل العملية بناتجها', 'Match each one'], [['6 × 6', '36'], ['45 ÷ 5', '9'], ['4 × 7', '28'], ['24 ÷ 2', '12']], ['القسمة عكس الضرب.', 'Division undoes multiplication.']),
      mc(['وزّع 18 قلماً على 3 طلاب بالتساوي. كم لكل طالب؟', 'Share 18 pens between 3 students. How many each?'], ['5', '6', '7', '9'], 1, ['18 ÷ 3 = 6.', '18 ÷ 3 = 6.'])],
    vocabulary: [
      match(['صل الكلمة بالصورة', 'Match word and picture'], [['sun', 'img:sun'], ['tree', 'img:tree'], ['fish', 'img:fish'], ['moon', 'img:moon']], ['اربط الكلمة بشكلها.', 'Link the word with what you see.']),
      mc(['ما معنى هذه الكلمة؟', 'What is the opposite?'], ['cold', 'tall', 'soft', 'late'], 0, ['عكس hot هو cold.', 'The opposite of hot is cold.'], { expr: 'hot ↔ ?' }),
      drag(['حيوان أم طعام؟', 'Animal or food?'], [['حيوان', 'Animal'], ['طعام', 'Food']], [['lion', 0], ['bread', 1], ['rabbit', 0], ['cheese', 1]], ['صنّف حسب المعنى.', 'Group by meaning.']),
      fill(['أكمل الجملة', 'Complete the sentence'], 'I drink', 'every morning.', ['milk', 'chair', 'road'], 'milk', ['نشرب الحليب.', 'Milk is something we drink.']),
      mc(['أي كلمة تعني «مكتبة»؟', 'Where do you borrow books?'], ['kitchen', 'library', 'garden', 'station'], 1, ['Library هي المكتبة.', 'A library lends books.'])],
    sentences: [
      order(['كوّن الجملة', 'Build the sentence'], ['My', 'sister', 'reads', 'a', 'book'], ['الفاعل ثم الفعل ثم المفعول.', 'Subject, then verb, then object.']),
      order(['كوّن السؤال', 'Build the question'], ['Where', 'do', 'you', 'live', '?'], ['كلمة السؤال أولاً.', 'The question word comes first.']),
      fill(['اختر أداة الربط', 'Pick the joining word'], 'I stayed home', 'it was raining.', ['because', 'but', 'or'], 'because', ['because تعطي السبب.', '"because" gives the reason.']),
      match(['صل بداية الجملة بنهايتها', 'Join the two halves'], [['The cat', 'is sleeping.'], ['Birds', 'can fly.'], ['We', 'are students.'], ['It', 'looks great!']], ['انتبه للمفرد والجمع.', 'Watch singular and plural.']),
      order(['كوّن الجملة', 'Build the sentence'], ['We', 'are', 'going', 'to', 'the', 'park'], ['am/is/are ثم الفعل مع ing.', 'be + verb-ing shows a plan.'])],
    listening: [
      mc(['استمع واختر الصورة المناسبة', 'Listen and choose the matching picture'], ['img:sun', 'img:tree', 'img:fish', 'img:moon'], 2, ['الكلمة المسموعة fish.', 'The spoken word is fish.'], { say: 'fish' }),
      { type: 'write', q: ['استمع واكتب ما سمعته', 'Listen and type what you heard'], say: 'The stars are bright tonight', answers: ['The stars are bright tonight'], why: ['قارن الكلمات التي كتبتها بما سمعته.', 'Check what you typed against what you heard.'] },
      mc(['استمع إلى المحادثة: أين سارة؟', 'Listen to the conversation: where is Sara?'], ['at the library', 'at the park', 'at home', 'at school'], 0, ['قالت إنها تنتظر قرب المكتبة.', 'She says she is waiting by the library.'], { say: 'Hi, Sara. Where are you? I am waiting by the library. Great, I will meet you there.' }),
      order(['استمع ثم كوّن الجملة', 'Listen, then build the sentence'], ['The', 'stars', 'are', 'bright', 'tonight'], ['استمع أكثر من مرة.', 'Replay as often as you like.']),
      mc(['استمع واختر الكلمة التي سمعتها', 'Listen and choose the word you heard'], ['green', 'grey', 'gold', 'great'], 0, ['الكلمة المسموعة هي green.', 'The spoken word is green.'], { say: 'green' })],
    spelling: [
      order(['تهجّأ ما تراه في الصورة', 'Spell what you see'], ['p', 'l', 'a', 'n', 'e', 't'], ['planet = plan + et.', 'planet = plan + et.']),
      mc(['أي تهجئة صحيحة؟', 'Which spelling is right?'], ['freind', 'friend', 'frend', 'firend'], 1, ['i قبل e في friend.', 'In "friend", i comes before e.']),
      fill(['أكمل الكلمة', 'Finish the word'], 'beauti', '', ['full', 'ful', 'fule'], 'ful', ['اللاحقة ful بحرف l واحد.', 'The ending "-ful" has one l.']),
      order(['تهجّأ ما تراه في الصورة', 'Spell what you see'], ['r', 'o', 'c', 'k', 'e', 't'], ['ck تعطي صوت k.', '"ck" makes one k sound.']),
      drag(['صحيحة أم خاطئة؟', 'Right or wrong spelling?'], [['صحيحة', 'Right'], ['خاطئة', 'Wrong']], [['because', 0], ['becaus', 1], ['school', 0], ['skool', 1]], ['تذكّر شكل الكلمة.', 'Remember how the word looks.'])]
  };
  // Listening questions that are not multiple choice still play a voice.
  Q.bank.spelling[0].picture = 'planet-math';
  Q.bank.spelling[3].picture = 'ship-teal-0';
  Q.bank.listening[3].say = 'The stars are bright tonight';
  Object.entries(Q.bank).forEach(([region, list]) => list.forEach((question, i) => { question.id = region + '-' + i; }));
  Q.question = (id) => Q.bank[id.slice(0, id.lastIndexOf('-'))][Number(id.slice(id.lastIndexOf('-') + 1))];

  // ----- Rewards and league (all fictional) -----
  Q.badges = [
    ['liftoff', ['أول إقلاع', 'First lift-off'], ['أكمل أول مهمة', 'Finish your first mission']],
    ['flawless', ['بلا خطأ', 'Flawless'], ['أنهِ مهمة دون أي خطأ', 'Finish a mission with no mistakes']],
    ['brave', ['قلب شجاع', 'Brave heart'], ['اربح مهمة في وضع التحدّي', 'Win a mission in Challenge mode']],
    ['pathfinder', ['مكتشف المناطق', 'Pathfinder'], ['افتح منطقة جديدة', 'Unlock a new region']],
    ['bilingual', ['بين كوكبين', 'Two worlds'], ['أكمل مهمة على كل كوكب', 'Finish a mission on each planet']],
    ['comeback', ['عودة قوية', 'Comeback'], ['صحّح خطأً في وضع المراجعة', 'Fix a mistake in Practice']]
  ];
  // Ship paint colours, each unlocked at a level.
  Q.paints = [
    ['teal', ['تركواز أوربت', 'ORBIT teal'], 1], ['coral', ['مرجاني', 'Coral'], 3], ['violet', ['بنفسجي', 'Violet'], 5], ['gold', ['ذهبي', 'Gold'], 7]];
  Q.upgrades = [
    ['wings', ['أجنحة شمسية', 'Solar wings'], 3], ['ring', ['حلقة مدارية', 'Orbit ring'], 5], ['boost', ['محرّك نيزكي', 'Meteor boost'], 6]];
  // [nickname, weekly XP, rank change]
  Q.league = {
    platform: [['NovaFox', 940, 2], ['قمر_الشمال', 905, -1], ['PixelOwl', 870, 1], ['Zed-17', 655, 0], ['نيزك', 610, 3], ['LunaByte', 540, -2], ['CometKid', 388, 1], ['Orion_9', 300, -3], ['سديم', 214, 0]],
    school: [['PixelOwl', 870, 1], ['ندى★', 505, 0], ['AstroBee', 470, 2], ['Vega', 395, -1], ['شهاب', 280, 1], ['Quark', 150, -2]],
    klass: [['Vega', 395, 1], ['Quark', 270, 2], ['غيمة', 205, -1], ['Rover', 180, 0], ['Echo', 95, -2]]
  };
})();
