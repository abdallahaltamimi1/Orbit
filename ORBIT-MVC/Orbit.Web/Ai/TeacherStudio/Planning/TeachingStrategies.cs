namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>One text in both lesson languages.</summary>
public sealed record TwoLanguages(string Ar, string En)
{
    public string In(bool arabic) => arabic ? Ar : En;
}

/// <summary>What happens in one step of a strategy. Share is its part of the lesson time compared with the other steps.</summary>
public sealed record StrategyStep(int Share, TwoLanguages Name, TwoLanguages Teacher, TwoLanguages Students);

/// <summary>A teaching strategy: how the lesson opens, then two explanation steps and one step where students apply what they learned.</summary>
public sealed record TeachingStrategy(string Code, TwoLanguages Name, StrategyStep Opening, StrategyStep First, StrategyStep Main, StrategyStep Apply);

/// <summary>
/// The teaching strategies and the lesson structure each one produces. The structure is decided here, not by the model, so a chosen strategy
/// always changes the phases, their time and the roles. The texts are general classroom instructions without scientific facts: the model
/// writes the version that belongs to the lesson, and a phase that it leaves out keeps the text from here.
/// </summary>
public static class TeachingStrategies
{
    public const int MaxStrategies = 6;
    /// <summary>No phase is planned shorter than this.</summary>
    public const int MinPhaseMinutes = 2;
    public const string Custom = "custom";

    private static StrategyStep Step(int share, string nameAr, string nameEn, string teacherAr, string teacherEn, string studentsAr, string studentsEn) =>
        new(share, new(nameAr, nameEn), new(teacherAr, teacherEn), new(studentsAr, studentsEn));

    public static readonly IReadOnlyList<TeachingStrategy> All =
    [
        new("direct", new("التدريس المباشر", "Direct instruction"),
            Step(10, "مراجعة وهدف الدرس", "Review and lesson goal", "يراجع مع الطلبة ما يحتاجون إليه من الدرس السابق ويعرض أهداف الدرس.", "Reviews what students need from the previous lesson and shows the lesson objectives.",
                "يجيبون عن أسئلة المراجعة ويكتبون هدف الدرس بكلماتهم.", "Answer the review questions and write the lesson goal in their own words."),
            Step(35, "شرح ونمذجة", "Explanation and modelling", "يشرح الفكرة الرئيسة خطوة خطوة ويحل مثالًا من الكتاب بصوت مسموع.", "Explains the main idea step by step and works through a textbook example aloud.",
                "يسجلون الخطوات ويجيبون عن سؤال قصير بعد كل خطوة.", "Note the steps and answer a short question after each one."),
            Step(25, "تدريب موجه", "Guided practice", "يعرض مثالًا مشابهًا ويوجه الطلبة أثناء الحل ويصحح الأخطاء فورًا.", "Gives a similar example, guides students while they solve it and corrects errors at once.",
                "يحلون المثال مع المعلم ويشرح طالب كل خطوة.", "Solve the example with the teacher; one student explains each step."),
            Step(20, "تدريب مستقل", "Independent practice", "يعطي تدريبًا فرديًا ويتابع الطلبة في أماكنهم.", "Sets individual practice and checks students at their desks.",
                "يحل كل طالب التدريب وحده ثم يراجع إجابته.", "Each student solves the practice alone, then checks the answer.")),
        new("coop", new("التعلم التعاوني", "Cooperative learning"),
            Step(10, "تكوين المجموعات", "Forming groups", "يطرح سؤال الدرس ويوزع الطلبة في مجموعات صغيرة ولكل طالب دور.", "Asks the lesson question and forms small groups where each student has a role.",
                "يتفقون على الأدوار ويذكرون ما يعرفونه عن السؤال.", "Agree on the roles and say what they already know about the question."),
            Step(20, "توضيح المهمة", "Task briefing", "يشرح الفكرة الأساسية والمهمة ومعيار نجاحها.", "Explains the basic idea, the task and how success is judged.",
                "يقرؤون المهمة ويعيد أحد أعضاء المجموعة شرحها.", "Read the task; one member explains it back to the group."),
            Step(35, "عمل المجموعات", "Group work", "يتنقل بين المجموعات ويطرح أسئلة ويتأكد من مشاركة الجميع.", "Moves between the groups, asks questions and makes sure that everyone takes part.",
                "ينجزون المهمة معًا، ويسجل كاتب المجموعة النتيجة ويتحقق الجميع منها.", "Complete the task together; the writer records the result and everyone checks it."),
            Step(25, "عرض ومقارنة", "Presenting and comparing", "يدير عرض النتائج ويصحح الأفكار غير الدقيقة.", "Leads the presentations and corrects inaccurate ideas.",
                "تعرض كل مجموعة نتيجتها وتقارنها بنتيجة مجموعة أخرى.", "Each group presents its result and compares it with another group's.")),
        new("inq", new("التعلم بالاستقصاء", "Inquiry-based learning"),
            Step(10, "سؤال يثير البحث", "A question to investigate", "يعرض موقفًا أو سؤالًا دون أن يعطي الجواب.", "Presents a situation or question without giving the answer.",
                "يلاحظون الموقف ويطرحون أسئلتهم.", "Observe the situation and ask their own questions."),
            Step(20, "توقع وتخطيط", "Prediction and planning", "يساعد الطلبة على كتابة توقع وطريقة للتحقق منه.", "Helps students write a prediction and a way to check it.",
                "يكتبون توقعهم وسببه وخطوات التحقق.", "Write their prediction, its reason and the steps to check it."),
            Step(35, "بحث وتسجيل", "Investigating and recording", "يوفر المواد والمصدر ويوجه بالأسئلة دون إعطاء النتيجة.", "Provides the materials and the source, and guides with questions without giving the result.",
                "ينفذون خطواتهم ويسجلون ملاحظاتهم في جدول.", "Carry out their steps and record their observations in a table."),
            Step(25, "استنتاج وتطبيق", "Conclusion and application", "يقارن مع الطلبة استنتاجهم بما في الكتاب ويطرح حالة جديدة.", "Compares the students' conclusion with the textbook and gives a new case.",
                "يكتبون استنتاجهم ودليله ثم يطبقونه على الحالة الجديدة.", "Write their conclusion with its evidence, then apply it to the new case.")),
        new("pbl", new("التعلم القائم على حل المشكلات", "Problem-based learning"),
            Step(10, "عرض المشكلة", "Presenting the problem", "يعرض مشكلة واقعية ترتبط بموضوع الدرس.", "Presents a realistic problem linked to the lesson topic.",
                "يصفون المشكلة بكلماتهم.", "Describe the problem in their own words."),
            Step(20, "تحليل المشكلة", "Analysing the problem", "يوجه الطلبة إلى تحديد المعطيات والمطلوب وما يحتاجون إلى معرفته.", "Guides students to find what is given, what is asked and what they need to know.",
                "يكتبون المعطيات والمطلوب ويبحثون عن المعرفة اللازمة في الكتاب.", "Write what is given and asked, and find the knowledge they need in the textbook."),
            Step(35, "بناء الحل", "Building a solution", "يتابع المحاولات ويسأل عن سبب كل خطوة.", "Follows the attempts and asks for the reason behind each step.",
                "يقترحون حلًا في مجموعات ويجربونه ويعدلونه.", "Propose a solution in groups, try it and improve it."),
            Step(25, "مناقشة الحلول", "Discussing solutions", "يقارن بين الحلول ويلخص الطريقة الصحيحة.", "Compares the solutions and sums up the correct method.",
                "يعرضون حلولهم ويطبقون الطريقة على مشكلة مشابهة.", "Present their solutions and use the method on a similar problem.")),
        new("brain", new("العصف الذهني", "Brainstorming"),
            Step(10, "سؤال مفتوح", "An open question", "يكتب سؤالًا مفتوحًا على اللوح ويوضح قواعد طرح الأفكار.", "Writes an open question on the board and explains the rules for sharing ideas.",
                "يفكرون فرديًا ويكتبون فكرة واحدة.", "Think alone and write one idea."),
            Step(20, "جمع الأفكار", "Collecting ideas", "يسجل جميع الأفكار دون الحكم عليها.", "Records every idea without judging it.",
                "يطرحون أكبر عدد من الأفكار ويبنون على أفكار زملائهم.", "Offer as many ideas as they can and build on each other's."),
            Step(35, "تصنيف الأفكار والتحقق منها", "Sorting and checking ideas", "يصنف الأفكار مع الطلبة ويشرح الصحيح منها بالرجوع إلى الكتاب.", "Sorts the ideas with students and explains the correct ones from the textbook.",
                "يتحققون من كل فكرة في الكتاب ويصححون غير الدقيق منها.", "Check each idea in the textbook and correct the inaccurate ones."),
            Step(25, "تطبيق أفضل فكرة", "Using the best ideas", "يطلب تطبيق الأفكار المثبتة على سؤال جديد.", "Asks students to use the confirmed ideas on a new question.",
                "يجيبون عن السؤال الجديد ويذكرون الفكرة التي استخدموها.", "Answer the new question and name the idea they used.")),
        new("talk", new("الحوار والمناقشة", "Discussion"),
            Step(10, "سؤال للنقاش", "A question to discuss", "يطرح سؤالًا له أكثر من رأي ويوضح آداب الحوار.", "Asks a question that invites different opinions and sets the discussion rules.",
                "يختار كل طالب رأيًا أوليًا.", "Each student chooses a first opinion."),
            Step(20, "قراءة واستعداد", "Reading and preparing", "يحدد فقرة من الكتاب ويشرح ما فيها من مفاهيم.", "Selects a passage of the textbook and explains its concepts.",
                "يقرؤون الفقرة ويستخرجون دليلًا يدعم رأيهم.", "Read the passage and find evidence for their opinion."),
            Step(35, "مناقشة منظمة", "Structured discussion", "يدير الحوار ويطلب الدليل ويوزع فرص الكلام.", "Leads the discussion, asks for evidence and shares out the speaking time.",
                "يعرضون آراءهم بالدليل ويردون باحترام على رأي مختلف.", "Present their opinions with evidence and answer a different opinion respectfully."),
            Step(25, "صياغة الاستنتاج", "Agreeing on a conclusion", "يساعد الصف على صياغة استنتاج دقيق.", "Helps the class word an accurate conclusion.",
                "يكتبون الاستنتاج ويذكرون ما تغير في رأيهم.", "Write the conclusion and say what changed in their opinion.")),
        new("proj", new("التعلم القائم على المشاريع", "Project-based learning"),
            Step(10, "تقديم المشروع", "Introducing the project", "يعرض المنتج المطلوب ومعايير نجاحه.", "Shows the product to make and how it will be judged.",
                "يسألون عن المطلوب ويكونون فرق العمل.", "Ask about the task and form teams."),
            Step(20, "تخطيط المنتج", "Planning the product", "يشرح المفاهيم اللازمة ويراجع خطة كل فريق.", "Explains the concepts needed and reviews each team's plan.",
                "يكتبون خطة تحدد الخطوات والأدوار والمواد.", "Write a plan with the steps, roles and materials."),
            Step(35, "تنفيذ المنتج", "Making the product", "يتابع الفرق ويتحقق من صحة المحتوى.", "Follows the teams and checks that the content is correct.",
                "ينجزون نموذجًا أو ملصقًا يوضح فكرة الدرس.", "Make a model or poster that explains the lesson idea."),
            Step(25, "عرض وتحسين", "Showing and improving", "ينظم العرض ويقدم ملاحظات وفق المعايير.", "Organises the presentations and gives feedback by the agreed criteria.",
                "يعرضون المنتج ويحسنونه وفق الملاحظات.", "Present the product and improve it from the feedback.")),
        new("diff", new("التعليم المتمايز", "Differentiated instruction"),
            Step(10, "تحديد نقطة البداية", "Finding the starting point", "يطرح سؤالًا قصيرًا يكشف مستوى كل طالب.", "Asks a short question that shows each student's level.",
                "يجيبون فرديًا دون مساعدة.", "Answer alone and without help."),
            Step(20, "شرح مشترك", "Shared explanation", "يشرح الفكرة الأساسية بالكلام والرسم معًا.", "Explains the core idea in words and in a drawing.",
                "يلخصون الفكرة بالطريقة التي تناسبهم: كلمات أو رسم.", "Sum up the idea in the way that suits them: words or a drawing."),
            Step(35, "مهام بثلاثة مستويات", "Tasks at three levels", "يوزع مهمة مدعومة ومهمة أساسية ومهمة متقدمة ويساعد من يحتاج.", "Gives out a supported, a core and an advanced task, and helps where needed.",
                "ينجز كل طالب المهمة المناسبة لمستواه ثم ينتقل إلى الأعلى.", "Each student does the task that fits, then moves up a level."),
            Step(25, "تبادل بين المستويات", "Exchange between levels", "يكون ثنائيات من مستويات مختلفة ويطلب المقارنة.", "Pairs students from different levels and asks them to compare.",
                "يشرح كل طالب حله لزميله ويصححان معًا.", "Explain their solutions to each other and correct them together.")),
        new("game", new("التعلم القائم على الألعاب", "Game-based learning"),
            Step(10, "تحدي البداية", "Opening challenge", "يبدأ بتحد سريع يرتبط بموضوع الدرس.", "Starts with a quick challenge linked to the lesson topic.",
                "يجيبون عن التحدي في فرق.", "Answer the challenge in teams."),
            Step(20, "الأفكار وقواعد اللعبة", "Ideas and game rules", "يشرح الأفكار التي تحتاج إليها اللعبة ثم قواعدها.", "Explains the ideas that the game needs, then its rules.",
                "يعيدون شرح القواعد ويجربون جولة قصيرة.", "Explain the rules back and try a short round."),
            Step(35, "جولات اللعب", "Playing the rounds", "يدير جولات أسئلتها من محتوى الدرس ويوضح سبب كل إجابة.", "Runs rounds with questions from the lesson content and explains each answer.",
                "يتشاور الفريق ويجيب ويذكر السبب للحصول على النقطة.", "Teams discuss, answer and give the reason to earn the point."),
            Step(25, "مراجعة ما تعلمناه", "Reviewing what we learned", "يعود إلى الأسئلة التي أخطأت فيها الفرق.", "Goes back to the questions that teams got wrong.",
                "يصححون الإجابات ويكتب كل فريق سؤالًا جديدًا مع جوابه.", "Correct the answers; each team writes a new question with its answer.")),
        new("disc", new("التعلم بالاكتشاف", "Discovery learning"),
            Step(10, "ملاحظة أولى", "First observation", "يعرض أمثلة متنوعة دون أن يسمي الفكرة.", "Shows varied examples without naming the idea.",
                "يصفون ما يلاحظونه في الأمثلة.", "Describe what they notice in the examples."),
            Step(20, "استكشاف الأمثلة", "Exploring the examples", "يوجه الانتباه إلى أوجه الشبه والاختلاف.", "Draws attention to what is alike and what differs.",
                "يصنفون الأمثلة ويبحثون عن نمط.", "Sort the examples and look for a pattern."),
            Step(35, "صياغة القاعدة والتحقق منها", "Stating and checking the rule", "يساعد على صياغة القاعدة ثم يقارنها بنص الكتاب.", "Helps students word the rule, then compares it with the textbook.",
                "يكتبون القاعدة بكلماتهم ويصححونها من الكتاب.", "Write the rule in their own words and correct it from the textbook."),
            Step(25, "تجربة القاعدة", "Trying the rule", "يعطي أمثلة جديدة، بعضها لا تنطبق عليه القاعدة.", "Gives new examples, some of which do not fit the rule.",
                "يحددون الأمثلة التي تنطبق عليها القاعدة مع السبب.", "Decide which examples fit the rule and say why.")),
        // Only for lessons made by the older form, which could store this code.
        new("flip", new("التعلم المعكوس", "Flipped classroom"),
            Step(10, "مراجعة التحضير المنزلي", "Checking home preparation", "يسأل عما قرأه الطلبة في المنزل.", "Asks about what students read at home.",
                "يذكرون فكرة فهموها وسؤالًا لديهم.", "Give one idea they understood and one question."),
            Step(20, "توضيح الصعوبات", "Clearing up difficulties", "يشرح النقاط التي لم تتضح في التحضير.", "Explains the points that were not clear at home.",
                "يناقشون أسئلتهم ويصححون ملاحظاتهم.", "Discuss their questions and correct their notes."),
            Step(35, "تطبيق في الصف", "Working in class", "يعطي مهام تطبيقية ويتابع المجموعات.", "Gives practical tasks and follows the groups.",
                "يحلون المهام في مجموعات صغيرة.", "Solve the tasks in small groups."),
            Step(25, "عرض ومناقشة", "Sharing and discussion", "يناقش الحلول ويلخص الفكرة.", "Discusses the solutions and sums up the idea.",
                "يعرضون الحلول ويصححونها.", "Present and correct the solutions."))
    ];

    private static readonly StrategyStep Closing = Step(10, "غلق وتحقق من الفهم", "Closing and checking understanding",
        "يطرح سؤالًا ختاميًا عن كل هدف ويلخص الدرس مع الطلبة.", "Asks a final question about each objective and sums up the lesson with students.",
        "يجيب كل طالب كتابيًا عن السؤال الختامي ويذكر ما يحتاج إلى مراجعته.", "Each student answers the final question in writing and names what needs review.");

    /// <summary>In inquiry and discovery the explanation comes after the students' own investigation.</summary>
    public static bool InvestigatesFirst(string code) => code is "inq" or "disc";

    public static TeachingStrategy? Find(string code) => All.FirstOrDefault(x => x.Code == code);

    /// <summary>The teacher's own strategy. ORBIT does not know it, so its steps only say when it is explained, used and applied.</summary>
    private static TeachingStrategy OwnStrategy(string name) => new(Custom, new(name, name),
        Step(10, "تمهيد", "Introduction", "يمهد للدرس بسؤال يربطه بما يعرفه الطلبة.", "Introduces the lesson with a question linked to what students know.",
            "يجيبون عن السؤال ويذكرون ما يعرفونه.", "Answer the question and say what they know."),
        Step(20, "شرح الفكرة", "Explaining the idea", "يشرح الفكرة الأساسية وطريقة العمل.", "Explains the core idea and how the class will work.",
            "يسجلون الفكرة ويسألون عما لم يتضح.", "Note the idea and ask about what is unclear."),
        Step(35, "تنفيذ: " + name, "Using: " + name, $"ينفذ استراتيجية «{name}» على محتوى الدرس ويتابع الطلبة.", $"Uses the strategy \"{name}\" on the lesson content and follows the students.",
            "ينجزون نشاط الاستراتيجية ويسجلون النتيجة.", "Do the activity of the strategy and record the result."),
        Step(25, "تطبيق", "Application", "يعطي سؤالًا جديدًا يطبق فكرة الدرس.", "Gives a new question that applies the lesson idea.",
            "يجيبون عن السؤال ويشرحون السبب.", "Answer the question and explain why."));

    /// <summary>
    /// The phases of a lesson for the chosen strategies. One strategy gives five phases. Several are combined: the first one opens the lesson
    /// and each contributes its own work, so every chosen strategy is really used. The minutes always add up to the lesson duration, and the
    /// four stages of the official preparation (engagement, explanation, elaboration, closing) are always present.
    /// Null when the lesson is too short for so many strategies.
    /// </summary>
    public static List<LessonPhase>? Phases(IReadOnlyList<string> codes, string? customStrategy, int duration, bool arabic)
    {
        var chosen = codes.Select(Find).OfType<TeachingStrategy>().ToList();
        if (!string.IsNullOrWhiteSpace(customStrategy)) chosen.Add(OwnStrategy(customStrategy.Trim()));
        if (chosen.Count == 0) chosen.Add(Find("direct")!);
        // An investigation after the explanation would only confirm what students were told, so it always leads a combined lesson.
        chosen = [.. chosen.OrderBy(x => InvestigatesFirst(x.Code) ? 0 : 1)];
        var steps = new List<(string Stage, TeachingStrategy Strategy, StrategyStep Step)> { ("Engagement", chosen[0], chosen[0].Opening) };
        if (chosen.Count == 1) steps.Add(("Explanation", chosen[0], chosen[0].First));
        if (chosen.Count <= 2)
        {
            steps.AddRange(chosen.Select(x => ("Explanation", x, x.Main)));
            steps.AddRange(chosen.Select(x => ("Elaboration", x, x.Apply)));
        }
        else
        {
            var explaining = (chosen.Count + 1) / 2;
            steps.AddRange(chosen.Take(explaining).Select(x => ("Explanation", x, x.Main)));
            steps.AddRange(chosen.Skip(explaining).Select(x => ("Elaboration", x, x.Main)));
        }
        steps.Add(("Closing", chosen[0], Closing));
        if (Allocate(duration, steps.Select(x => x.Step.Share).ToList()) is not { } minutes) return null;
        return steps.Select((x, i) => new LessonPhase(x.Stage, x.Strategy.Code, x.Step.Name.In(arabic), minutes[i],
            x.Step.Teacher.In(arabic), x.Step.Students.In(arabic), General: true)).ToList();
    }

    /// <summary>
    /// Whole minutes in proportion to the shares that add up to <paramref name="total"/> exactly. Every phase first gets the minimum, the rest is
    /// divided by share, and the minutes lost by rounding go to the phases that lost most. Example: 45 with shares 10,20,35,25,10 gives 6,9,14,11,5.
    /// </summary>
    public static int[]? Allocate(int total, IReadOnlyList<int> shares)
    {
        var free = total - MinPhaseMinutes * shares.Count;
        if (shares.Count == 0 || free < 0) return null;
        var exact = shares.Select(share => free * share / (double)shares.Sum()).ToList();
        var minutes = exact.Select(x => MinPhaseMinutes + (int)Math.Floor(x)).ToArray();
        var left = total - minutes.Sum();
        foreach (var i in Enumerable.Range(0, shares.Count).OrderByDescending(i => exact[i] - Math.Floor(exact[i])).Take(left)) minutes[i]++;
        return minutes;
    }
}
