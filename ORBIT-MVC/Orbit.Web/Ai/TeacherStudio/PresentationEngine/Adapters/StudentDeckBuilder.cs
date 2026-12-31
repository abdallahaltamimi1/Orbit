using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;

/// <summary>
/// The classroom presentation of a planned lesson: what the STUDENTS see. It explains, shows a solved example, runs the practical activity and
/// asks the questions, in the order of the teaching strategy. Roles, times, level notes and answers go to the speaker notes, and a copy that is
/// shared with students has no notes at all. No model is called: every scientific sentence comes from the canonical
/// lesson (<see cref="LessonDocument"/>); the fixed texts here are only classroom instructions.
/// The slides support the teacher, they do not repeat the whole lesson: related parts share a slide, and what goes over the number of slides that fits
/// the lesson's duration (<see cref="MaxSlides"/>) moves to the speaker notes of the slide before it. Explanations, definitions, the law, the diagram, the
/// first worked example, the activity with its results table and analysis, the questions and the summary never move: then the deck has a few more slides.
/// Lessons without a plan, and the video, keep <see cref="TeacherStudioDeckAdapter"/>.
/// </summary>
public static class StudentDeckBuilder
{
    private enum Part { Opening, Ideas, Law, Example, More, Activity }

    private sealed record Flow(Part[] Order, TwoLanguages Question, TwoLanguages Prediction, TwoLanguages Activity);

    // Investigate first, explain afterwards.
    private static readonly Part[] Discover = [Part.Opening, Part.Activity, Part.Ideas, Part.Law, Part.Example, Part.More];
    // Start from a problem or a discussion, learn what is needed, then work on it.
    private static readonly Part[] Problem = [Part.Opening, Part.Ideas, Part.Law, Part.Example, Part.Activity, Part.More];
    // Explain and show an example first, then practise. No opening question and no prediction: those belong to the strategies above.
    private static readonly Part[] Explain = [Part.Ideas, Part.Law, Part.Example, Part.More, Part.Activity];

    private static readonly TwoLanguages Expect = new("ماذا تتوقع؟", "What do you expect?");
    private static readonly Dictionary<string, Flow> Flows = new()
    {
        ["inq"] = new(Discover, new("سؤال الاستقصاء", "Investigation question"), new("توقعي وفرضيتي", "My prediction and hypothesis"), new("تجربة الاستقصاء", "Our investigation")),
        ["disc"] = new(Discover, new("ماذا سنكتشف؟", "What will we discover?"), Expect, new("نجرب ونلاحظ", "Try and observe")),
        ["pbl"] = new(Problem, new("المشكلة", "The problem"), new("ماذا نعرف وماذا نحتاج؟", "What do we know and what do we need?"), new("خطة الحل", "Working on the solution")),
        ["proj"] = new(Problem, new("تحدي المشروع", "The project challenge"), new("فكرتي الأولى", "My first idea"), new("مهمة المشروع", "The project task")),
        ["talk"] = new(Problem, new("سؤال للنقاش", "Discussion question"), new("رأيي قبل النقاش", "My opinion before the discussion"), new("نشاط الحوار", "Discussion activity")),
        ["brain"] = new(Problem, new("سؤال العصف الذهني", "Brainstorming question"), new("أفكاري", "My ideas"), new("نختبر أفكارنا", "Testing our ideas")),
        ["coop"] = new(Explain, new("سؤال المجموعة", "Group question"), Expect, new("مهمة المجموعة", "Group task")),
        ["game"] = new(Explain, new("سؤال التحدي", "Challenge question"), Expect, new("جولة اللعب", "Game round")),
        ["flip"] = new(Explain, new("سؤال التطبيق", "Application question"), Expect, new("نطبق في الصف", "Applying it in class"))
    };
    private static readonly Flow Guided = new(Explain, new("سؤال النشاط", "Activity question"), Expect, new("نشاط عملي", "Practical activity"));

    private static Regex Homework => Content.LessonParts.HomeworkLabel;

    /// <summary>The most slides that suit a lesson: 8 for 30 minutes, 12 for 45, 16 for 60, and in proportion between them. A short lesson may have fewer.</summary>
    public static int MaxSlides(int minutes) => Math.Clamp((int)Math.Round(8 + (minutes - 30) * 4 / 15.0), 6, 20);

    /// <param name="forStudents">A copy that students receive as a file: no speaker notes, so no answers and no teacher instructions.</param>
    /// <param name="sections">The keys of the sections the teacher chose to share. Null for the whole lesson.</param>
    /// <param name="includeQuestions">False leaves the questions out (the teacher did not share them).</param>
    public static LessonDeckSpec Build(TeacherStudioPage page, string subject, string grade, bool forStudents = false, bool includeQuestions = true, IReadOnlyCollection<string>? sections = null)
    {
        // A lesson without a teaching plan keeps the slides it always had.
        if (TeacherStudioService.PlanOf(page.Draft) is not { } plan) return TeacherStudioDeckAdapter.Build(
            sections is null ? page : page with { Sections = page.Sections.Where(x => sections.Contains(x.Key)).ToList() }, subject, grade, forStudents);
        return new Builder(page, LessonDocument.Of(page, forStudents ? LessonAudience.Students : LessonAudience.Teacher, sections), plan, subject, grade, forStudents, includeQuestions).Build();
    }

    private sealed class Builder(TeacherStudioPage page, LessonDocument lesson, LessonTeachingPlan plan, string subject, string grade, bool forStudents, bool includeQuestions)
    {
        private readonly bool _arabic = page.Draft.Language == "ar";
        private readonly TeachingContent _content = lesson.Teaching;
        // Slides are shown to students, so a question whose key waits for the teacher is never on them. A file for students is stricter (see ForStudents).
        private readonly TeacherAssessment _assessment = lesson.Assessment;
        private readonly Flow _flow = Flows.GetValueOrDefault(plan.LeadStrategy, Guided);
        // Extra is 0 for a slide the lesson needs. Of the others the ones with the highest number leave first when there are too many slides.
        private readonly List<(string Stage, SlideSpec Slide, int Extra)> _slides = [];
        private string _stage = "Engagement";

        private string Say(string ar, string en) => _arabic ? ar : en;

        public LessonDeckSpec Build()
        {
            Opening();
            foreach (var part in _flow.Order)
            {
                // The part of the official plan a slide belongs to decides which phase is described in its speaker notes.
                _stage = part switch
                {
                    Part.Opening => "Engagement",
                    Part.Ideas or Part.Law => "Explanation",
                    Part.Example or Part.More => "Elaboration",
                    _ => _flow.Order == Discover ? "Explanation" : "Elaboration"
                };
                Add(part);
            }
            _stage = "Closing";
            ClassActivities();
            Assessment();
            Summary();
            Shorten();
            Sources();
            var meta = new DeckMeta(page.Draft.Topic, subject, grade, page.Draft.Language, page.Draft.DurationMinutes, page.Draft.LessonSource);
            return new LessonDeckSpec(meta, forStudents ? _slides.Select(x => x.Slide with { Notes = new SlideNotes(0, []) }).ToList() : WithPhaseNotes());
        }

        // ---- Slides -------------------------------------------------------------------------------------------------------------------

        private void Opening()
        {
            var draft = page.Draft;
            // Only the teacher's notes name what the lesson does not have; the slides simply do not show those parts.
            var missing = LessonTeachingText.Missing(_content, plan.InvestigatesFirst, lesson.Has(LessonTeachingText.Investigation)).Select(x => x switch
            {
                "Explanation" => Say("شرح المفاهيم", "explanation of the concepts"), "Definitions" => Say("التعريفات", "definitions"),
                "Symbols" => Say("الرموز والوحدات", "symbols and units"), "WorkedExample" => Say("مثال محلول", "a worked example"),
                "Materials" => Say("مواد النشاط", "the materials of the activity"), "Procedure" => Say("خطوات النشاط", "the steps of the activity"),
                "Variables" => Say("متغيرات النشاط", "the variables of the activity"), "ResultsTable" => Say("جدول النتائج", "the results table"),
                "ActivityConsistency" => Say("ترابط سؤال النشاط مع متغيراته وخطواته", "a clear link between the activity's question, variables and steps"),
                _ => Say("نشاط عملي", "a practical activity")
            }).ToList();
            var notes = new List<string>();
            // Parts the teacher left out on purpose are not reported as missing.
            if (missing.Count > 0 && page.LeftOut.Count == 0) notes.Add(Say("محتوى غير موجود في هذا الدرس: ", "This lesson does not contain: ") + string.Join(Say("، ", ", "), missing) + ".");
            if (LessonOutcome.OpenFindings(page) is { Count: > 0 } doubted)
                notes.Add(Say($"راجع الدرس قبل عرضه: عدد النقاط التي تنتظر مراجعتك {doubted.Count}. ", $"Review the lesson before you show it: {doubted.Count} points wait for your review. ") +
                    string.Join(" / ", doubted.Where(x => x.Text.Length > 0).Take(5).Select(x => x.Text)));
            if (lesson.LeftOut.Count(x => x.Reason == LeftOutItem.Incomplete) is > 0 and var unusable)
                notes.Add(Say($"أجزاء غير مكتملة لم تُعرض في الشرائح، وهي باقية في صفحة الدرس: {unusable}.", $"Incomplete parts that are not on the slides and stay on the lesson page: {unusable}."));
            // Never a deck that looks complete without its assessment.
            if (_assessment.Questions.Count == 0 && !page.LeftOut.Contains(Content.LessonParts.Questions))
                notes.Add(Say("التقويم غير مكتمل: لا توجد أسئلة مؤكدة بعد. أنشئ الأسئلة أو أضفها من صفحة الدرس ثم نزّل العرض من جديد.",
                    "The assessment is not complete: there are no confirmed questions yet. Generate or add them on the lesson page and download the slides again."));
            var custom = draft.LessonSource == "Custom" ? Say(" · درس مخصص أدخله المعلم", " · Custom lesson entered by the teacher") : "";
            if (General.GeneralLesson.Is(draft))
            {
                custom += " · " + General.GeneralLesson.ShortLabel(_arabic);
                notes.Insert(0, General.GeneralLesson.Note(_arabic));
            }
            if (lesson.Lines("Introduction") is { Count: > 0 } known) notes.Add(Say("ذكّر الطلبة بما يعرفونه: ", "Remind the students of what they know: ") + string.Join(" ", known));
            var objectives = lesson.Objectives.Select(x => x.Text).ToList();
            var heading = Say("ماذا سنتعلم اليوم؟", "What will we learn today?");
            // About 75 characters fit in one line under the title. Objectives that need more than six lines get their own slide.
            var together = objectives.Count > 0 && objectives.Sum(x => (x.Length + 2) / 75 + 1) <= 6;
            Add(new SlideSpec(SlideLayout.Title, Notes(notes), Title: new TitleContent(draft.Topic, $"{grade} · {subject}{custom}",
                together ? string.Join('\n', objectives.Select(x => "• " + x).Prepend(heading)) : "", "book-open")));
            if (together) return;
            foreach (var group in Groups(objectives, 6, 900))
                Add(new SlideSpec(SlideLayout.ObjectivesGrid, Notes(), ObjectivesGrid: new(heading, group.Select(x => new Objective("target", x)).ToList())));
        }

        private void Add(Part part)
        {
            var work = _content.Investigation;
            switch (part)
            {
                case Part.Opening when work is not null:
                    // An expected result is for the teacher; the students write what they think.
                    Add(new SlideSpec(SlideLayout.Activity, Notes([Say("اقبل كل التوقعات الآن، وارجع إليها بعد النتائج.", "Accept every prediction now and return to them after the results."),
                            .. lesson.TeacherOnly.Select(x => Say("المتوقع، لا تعرضه قبل النتائج: ", "Expected, do not show it before the results: ") + x)]),
                        Activity: new(_flow.Question.In(_arabic), work.Question,
                            [_flow.Prediction.In(_arabic) + ": " + (work.Prediction.Length > 0 ? work.Prediction : Say("اكتب ما تتوقعه قبل أن نبدأ.", "Write what you expect before we start.")),
                             Say("أتوقع أن ... لأن ...", "I expect that ... because ..."), Say("أقارن توقعي بتوقع زميلي.", "I compare my prediction with a classmate's.")])));
                    break;
                case Part.Ideas: Ideas(); break;
                case Part.Law: Law(); break;
                case Part.Example: Examples(); break;
                case Part.More: More(); break;
                case Part.Activity when work is not null: Activity(work); break;
                // Without a described activity there is no activity slide. The tasks of the plan say what students do and teach nothing; they are in the notes.
            }
        }

        /// <summary>The ideas and the new terms, on one slide when they fit. A long law in words joins them, because it does not fit above its symbols.</summary>
        private void Ideas()
        {
            var ideas = new List<string>();
            // A lesson saved without explanations still states its facts in the summary; the title's notes say what it does not have.
            var explained = _content.Ideas.Count + _content.Terms.Count + _content.Laws.Count > 0 ? _content.Ideas : page.LeftOut.Contains("Concepts") ? [] : SummaryPoints();
            foreach (var idea in explained) if (!LessonTeachingText.Repeats(idea, [.. ideas, .. _content.Laws])) ideas.Add(idea);
            var terms = _content.Terms.Select(x => new[] { x.Name, x.Meaning }).ToList();
            var heading = Say("نفهم الفكرة", "Understanding the idea");
            List<string> all = [.. ideas, .. terms.Select(x => $"{x[0]}: {x[1]}")];
            // The law in words, when it is too long to stand above the table of its symbols.
            var law = string.Join(" ", _content.Laws);
            if (LongLaw && Fits([.. all, law])) { all.Add(law); _lawShown = true; }
            if (Fits(all))
            {
                Text(heading, all);
                return;
            }
            var groups = Groups(ideas, 5, 650).ToList();
            for (var i = 0; i < groups.Count; i++) Text(heading, groups[i]);
            Table(Say("مصطلحات مهمة", "Key terms"), [Say("المصطلح", "Term"), Say("التعريف", "Definition")], terms, 5);
        }

        private bool _lawShown;
        private bool LongLaw => _content.Symbols.Count > 0 && _content.Laws.Sum(x => x.Length + 1) > 150;

        private static bool Fits(IReadOnlyList<string> paragraphs) => paragraphs.Count <= 5 && paragraphs.Sum(x => x.Length) <= 650;

        /// <summary>Daily life and common mistakes. They leave first when the lesson has too many slides.</summary>
        private void More()
        {
            var mistakes = SharedMistakes ? [] : _content.Mistakes.Where(x => x.Right.Length > 0).Select(x => new[] { x.Wrong, x.Right }).ToList();
            Table(Say("انتبه: أخطاء شائعة", "Watch out: common mistakes"), [Say("الفكرة الخاطئة", "The wrong idea"), Say("الصواب", "The right idea")], mistakes, 4, extra: 60);
            Text(Say("من الحياة اليومية", "In daily life"), _content.Life, extra: 90);
        }

        /// <summary>A law without symbols is short text, so the common mistakes stand under it.</summary>
        private bool SharedMistakes => _content.Laws.Count > 0 && _content.Symbols.Count == 0 && Fits(LawAndMistakes());

        private List<string> LawAndMistakes() => [.. _content.Laws, .. _content.Formula.Length > 0 ? new[] { _content.Formula } : [], .. _content.OtherFormulas,
            .. _content.Mistakes.Where(x => x.Right.Length > 0).Select(x => Say("خطأ شائع: ", "Common mistake: ") + LessonFigures.Sentence(x.Wrong) + Say("الصواب: ", "The right idea: ") + x.Right)];

        private void Law()
        {
            var heading = Say("القانون", "The law");
            if (_content.Laws.Count + _content.Formula.Length == 0) return;
            var law = string.Join(" ", _content.Laws);
            if (_content.Symbols.Count == 0) Text(heading, SharedMistakes ? LawAndMistakes() : new[] { law, _content.Formula }.Concat(_content.OtherFormulas).Where(x => x.Length > 0).ToList());
            else
            {
                // Short forms of the same law (k = F / x) stand beside it. The line under the table holds about 60 characters.
                var all = string.Join("   |   ", _content.OtherFormulas.Prepend(_content.Formula).Where(x => x.Length > 0));
                var together = all.Length <= 60;
                var relations = together ? all : _content.Formula;
                // A long law gets its own slide, so the table of symbols stays readable.
                var own = LongLaw;
                if (own && !_lawShown) Text(heading, [law]);
                Table(own || law.Length == 0 ? Say("العلاقة والرموز", "The relation and its symbols") : heading, [Say("الرمز", "Symbol"), Say("الكمية", "Quantity"), Say("الوحدة", "Unit")],
                    _content.Symbols.Select(x => new[] { x.Symbol, x.Quantity, x.Unit }).ToList(), 5, own ? "" : law, relations);
                if (!together) Text(Say("علاقات أخرى", "More relations"), _content.OtherFormulas);
            }
            if (LessonFigures.Diagram(_content, page.Draft.SubjectCode, _arabic) is { } diagram) Add(new SlideSpec(SlideLayout.Diagram, Notes(), Diagram: diagram));
            if (LessonFigures.Chart(_content, page.Draft.SubjectCode, _arabic) is { } chart) Add(new SlideSpec(SlideLayout.Chart, Notes(), Chart: chart), 30);
        }

        /// <summary>The problem first, alone, so the students can try it; its solution is on the next slide. The first example is always shown.</summary>
        private void Examples()
        {
            foreach (var (problem, i) in _content.Examples.Select((x, i) => (x, i)))
            {
                var number = _content.Examples.Count > 1 ? $" {i + 1}" : "";
                Add(new SlideSpec(SlideLayout.Question, Notes([Say("امنح الطلبة وقتًا للمحاولة قبل عرض الحل.", "Give the students time to try before you show the solution.")]),
                    Question: new(Say("مثال: حاول أولًا", "Example: try it first") + number, LessonFigures.Sentence(problem.Given) + problem.Find, [])), i == 0 ? 0 : 80 + i);
                Add(new SlideSpec(SlideLayout.WorkedExample, Notes(), WorkedExample: new(Say("الحل خطوة بخطوة", "Step-by-step solution") + number, problem.Given, problem.Find,
                    problem.Steps.Select(x => new WorkedStep(x, x.Contains('=') && x.Length <= 60 && !x.Any(ch => ch is >= '\u0600' and <= '\u06FF'))).ToList(), problem.Answer)), i == 0 ? 0 : 80 + i);
            }
            Text(_content.Examples.Count > 0 ? Say("أمثلة أخرى", "More examples") : Say("أمثلة", "Examples"), _content.ExampleText, extra: _content.Examples.Count > 0 ? 95 : 0);
        }

        /// <summary>The task with its materials and steps, then one slide for the results and their analysis.</summary>
        private void Activity(ClassInvestigation work)
        {
            // Students and teacher see which activities are not from the textbook.
            var origin = work.Suggested ? Say("نشاط مقترح. ", "Suggested activity. ") : Say("نشاط من الكتاب. ", "Textbook activity. ");
            var materials = work.Materials.Count == 0 ? "" : Say("المواد: ", "Materials: ") + Joined(work.Materials);
            // Strategies with an opening slide have shown the question already.
            var question = plan.Predicts ? "" : work.Question;
            // The bar holds two lines. Materials that do not fit in it are the first thing to do.
            var inBar = origin.Length + question.Length + materials.Length <= 200;
            var bar = origin + LessonFigures.Sentence(question) + (inBar ? materials : "");
            List<string> steps = [.. !inBar && materials.Length > 0 ? new[] { materials } : [], .. work.Steps];
            var measured = work is { Independent.Count: > 0, Dependent.Count: > 0 };
            var variables = !measured ? "" : Say($"نغيّر: {Joined(work.Independent)}. نقيس: {Joined(work.Dependent)}.", $"We change: {Joined(work.Independent)}. We measure: {Joined(work.Dependent)}.") +
                (work.Controlled.Count == 0 ? "" : Say($" نُبقي ثابتًا: {Joined(work.Controlled)}.", $" We keep the same: {Joined(work.Controlled)}."));
            var withSteps = variables.Length > 0 && steps.Count % 5 != 0;
            Steps(_flow.Activity.In(_arabic), bar.Trim(), withSteps ? [.. steps, variables] : steps);

            var analysis = string.Join(" ", work.Analysis);
            var intro = withSteps ? "" : variables;
            // One line of text fits above the table.
            var sameSlide = work.Columns.Count > 0 && intro.Length + analysis.Length <= 150;
            var expected = new[] { work.Conclusion, work.Outcome.Length > 0 ? Say("بعد النشاط يستطيع الطلبة: ", "After the activity the students can: ") + work.Outcome : "" }.Where(x => x.Length > 0).ToList();
            SlideNotes AfterResults() => new(0, [Say("اطلب من الطلبة كتابة استنتاجهم من نتائجهم قبل عرض الخلاصة، ثم قارنوه بالاستنتاج المتوقع" + (plan.Predicts ? " وبتوقعاتهم." : "."),
                "Ask the students to write a conclusion from their own results before you show the summary, then compare it with the expected conclusion" + (plan.Predicts ? " and with their predictions." : "."))], ModelAnswers: expected);
            if (work.Columns.Count > 0)
            {
                // The cells stay empty: the students write their own measurements.
                // A slide holds five of them; more are shared evenly over the next slides, each with the number of the trial.
                var parts = work.Columns.Chunk((int)Math.Ceiling(work.Columns.Count / Math.Ceiling(work.Columns.Count / 5.0))).ToList();
                string[][] Rows(string[] columns) => Enumerable.Range(1, 4).Select(i => (string[])[i.ToString(), .. columns.Select(_ => "")]).ToArray();
                Table(sameSlide && analysis.Length > 0 ? Say("نسجل نتائجنا ونحللها", "Recording and analysing our results") : Say("نسجل نتائجنا", "Recording our results"), [Say("المحاولة", "Trial"), .. parts[0]],
                    Rows(parts[0]), 4,
                    sameSlide ? (intro + " " + analysis).Trim() : intro.Length <= 150 ? intro : "", notes: sameSlide ? AfterResults() : intro.Length > 150 ? Notes([intro]) : null);
                foreach (var more in parts.Skip(1)) Table(Say("نسجل نتائجنا (تابع)", "Recording our results (continued)"), [Say("المحاولة", "Trial"), .. more], Rows(more), 4);
            }
            if (sameSlide) return;
            Steps(Say("نحلل ونستنتج", "Analyse and conclude"), Say("انظر إلى نتائجك، ثم أجب وعلل.", "Look at your results, then answer and give a reason."),
                [.. work.Analysis, Say("أكتب استنتاجي بجملة واحدة.", "I write my conclusion in one sentence.")], notes: AfterResults());
        }

        /// <summary>The learning activities of the worksheet. One that only repeats a phase of the lesson is not shown again.</summary>
        private void ClassActivities()
        {
            if (forStudents && !includeQuestions) return;
            foreach (var activity in Content.LessonParts.OwnActivities(_assessment))
                Steps(activity.Title.Trim(), Say($"المدة: {activity.Minutes} دقيقة", $"Time: {activity.Minutes} minutes"),
                    activity.Steps.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());
        }

        /// <summary>
        /// The confirmed questions, several on one slide with their choices behind them. A long question, or a single one, gets its own slide.
        /// The answers are only in the speaker notes.
        /// </summary>
        private void Assessment()
        {
            var chosen = !forStudents || includeQuestions || lesson.Has("Assessment");
            if (!chosen) return;
            var incomplete = TeacherStudioService.AssessmentProblem(page) == "AssessmentIncomplete";
            var heading = Say("نختبر فهمنا", "Check your understanding");
            var group = new List<(TeacherQuestion Question, string Text)>();
            void Flush()
            {
                if (group.Count == 0) return;
                var (steps, answers) = (new List<string>(), new List<string>());
                if (incomplete) steps.Add(Say("تنبيه: بعض أهداف الدرس لا يقيسها أي سؤال مؤكد بعد.", "Note: some lesson objectives have no confirmed question yet."));
                incomplete = false;
                for (var i = 0; i < group.Count; i++)
                {
                    var q = group[i].Question;
                    var number = group.Count > 1 ? $"{i + 1}. " : "";
                    if (lesson.Objectives.FirstOrDefault(x => x.Number == q.Objective) is { } objective) steps.Add(number + Say($"يقيس الهدف {objective.Number}: ", $"Checks objective {objective.Number}: ") + objective.Text);
                    answers.Add(number + TeacherAssessment.AnswerText(q, _arabic));
                    if (!string.IsNullOrWhiteSpace(q.Explanation)) answers.Add(q.Explanation.Trim());
                }
                var notes = new SlideNotes(0, steps, ModelAnswers: answers);
                Add(group.Count == 1
                    ? new SlideSpec(SlideLayout.Question, notes, Question: new(heading, group[0].Question.Prompt.Trim(), Choices(group[0].Question)))
                    : new SlideSpec(SlideLayout.Assessment, notes, Assessment: new(heading, group.Select(x => new AssessmentQuestion(x.Text)).ToList())));
                group.Clear();
            }
            foreach (var q in _assessment.Questions)
            {
                var text = string.Join("   ", Choices(q).Prepend(q.Prompt.Trim()));
                // Two lines of this layout. Anything longer is shown alone, where the choices have their own lines.
                var alone = text.Length > 210;
                if (alone || group.Count == 5) Flush();
                group.Add((q, text));
                if (alone) Flush();
            }
            Flush();
        }

        private IReadOnlyList<string> Choices(TeacherQuestion q) => q.Type == "tf" ? [Say("صح", "True"), Say("خطأ", "False")] : TeacherAssessment.OptionLines(q, _arabic);

        private List<string> SummaryPoints() => lesson.Lines("Summary").TakeWhile(x => !Homework.IsMatch(x)).ToList();

        private void Summary()
        {
            var lines = lesson.Lines("Summary").ToList();
            var at = lines.FindIndex(x => Homework.IsMatch(x));
            var homework = at < 0 ? [] : lines[at..].Select(x => Homework.Replace(x, "")).Where(x => x.Length > 1).ToList();
            var points = new List<string>();
            // The conclusion of the activity belongs to the summary: it is shown after the students have written their own.
            foreach (var point in new[] { _content.Investigation?.Conclusion ?? "" }.Concat(at < 0 ? lines : lines[..at]).Where(x => x.Length > 0))
                if (!LessonTeachingText.Repeats(point, points)) points.Add(point);
            // A summary the teacher left out is not replaced by the conclusion of the activity.
            if (page.LeftOut.Contains(Content.LessonParts.Summary)) points.Clear();
            var task = homework.Count == 0 ? "" : Say("الواجب: ", "Homework: ") + string.Join(" ", homework);
            var withTask = task.Length is > 0 and <= 200;
            var groups = Groups(points, withTask ? 4 : 5, 700).ToList();
            for (var i = 0; i < groups.Count; i++)
                Add(new SlideSpec(SlideLayout.Summary, Notes(), Summary: new(Say("الخلاصة", "Summary"), i == 0 && withTask ? [.. groups[i], task] : groups[i])), i == 0 ? 0 : 70);
            if (homework.Count > 0 && (!withTask || groups.Count == 0)) Steps(Say("الواجب المنزلي", "Homework"), Say("حل المهمات الآتية في دفترك.", "Do these tasks in your notebook."), homework);
        }

        /// <summary>
        /// Moves the least needed slides into the notes of the slide before them until the deck fits the duration. Slides the lesson needs always stay,
        /// so a lesson with a lot of content may still have a few more. Slides of one group (a problem and its solution) leave together.
        /// </summary>
        private void Shorten()
        {
            var most = MaxSlides(page.Draft.DurationMinutes);
            while (_slides.Count + (SourcesNeedSlide ? 1 : 0) > most && _slides.Max(x => x.Extra) is > 0 and var extra)
            {
                // Of several slides of one kind the last one leaves first; an example is a pair of slides.
                for (var i = _slides.FindLastIndex(x => x.Extra == extra); i > 0 && _slides[i].Extra == extra; i--)
                {
                    var (stage, before, needed) = _slides[i - 1];
                    var removed = _slides[i].Slide;
                    var text = Spoken(removed);
                    _slides[i - 1] = (stage, before with { Notes = before.Notes with
                    {
                        TeachingSteps = [.. before.Notes.TeachingSteps, .. text.Length > 0 ? new[] { Say("يمكن ذكره شفهيًا: ", "You can add aloud: ") + text } : [], .. removed.Notes.TeachingSteps],
                        ModelAnswers = removed.Notes.ModelAnswers is { Count: > 0 } answers ? [.. before.Notes.ModelAnswers ?? [], .. answers] : before.Notes.ModelAnswers
                    } }, needed);
                    _slides.RemoveAt(i);
                    if (extra is <= 80 or >= 90) break;
                }
            }
        }

        /// <summary>The words of a slide that moves to the notes. A figure has none: its relation is on the slide of the law.</summary>
        private static string Spoken(SlideSpec slide) => slide.Layout switch
        {
            SlideLayout.Section => $"{slide.Section!.Heading}: {string.Join(" ", slide.Section.Paragraphs)}",
            SlideLayout.Activity => $"{slide.Activity!.Heading}: {string.Join(" ", slide.Activity.Steps)}",
            SlideLayout.Summary => string.Join(" ", slide.Summary!.Points),
            SlideLayout.Question => $"{slide.Question!.Heading}: {slide.Question.Text}",
            SlideLayout.WorkedExample => $"{slide.WorkedExample!.Heading}: {string.Join(" ", slide.WorkedExample.Steps.Select(x => LessonFigures.Sentence(x.Text)))}{slide.WorkedExample.Answer}",
            SlideLayout.ConceptTable => $"{slide.ConceptTable!.Heading}: {string.Join(" ", slide.ConceptTable.Rows.Skip(1).Select(x => LessonFigures.Sentence(string.Join(": ", x))))}",
            _ => ""
        };

        /// <summary>The teacher has the sources in the notes of the last slide. A copy for students has no notes, so there they are a slide.</summary>
        private void Sources()
        {
            var sources = SourceLines();
            if (sources.Count == 0) return;
            if (SourcesNeedSlide) Text(Say("المصادر", "Sources"), sources);
            else if (forStudents)
            {
                var (stage, slide, extra) = _slides[^1];
                _slides[^1] = (stage, slide with { Summary = slide.Summary! with { Points = [.. slide.Summary.Points, SourceLine(sources)] } }, extra);
            }
            else if (_slides.Count > 0)
            {
                var (stage, slide, extra) = _slides[^1];
                _slides[^1] = (stage, slide with { Notes = slide.Notes with { TeachingSteps = [.. slide.Notes.TeachingSteps, SourceLine(sources)] } }, extra);
            }
        }

        private string SourceLine(List<string> sources) => Say("المصادر: ", "Sources: ") + string.Join(Say("؛ ", "; "), sources);

        /// <summary>Short sources are the last line of the students' summary. Otherwise they need a slide, which counts for the length of the deck.</summary>
        private bool SourcesNeedSlide => forStudents && SourceLines() is { Count: > 0 } sources &&
            !(_slides.Count > 0 && _slides[^1].Slide.Summary is { Points.Count: <= 4 } && SourceLine(sources).Length <= 150);

        private List<string> SourceLines() => page.Sources.Select(x => x.PageStart == x.PageEnd ? Say($"{x.Title}، الصفحة {x.PageStart}", $"{x.Title}, page {x.PageStart}")
                : Say($"{x.Title}، الصفحات {x.PageStart} إلى {x.PageEnd}", $"{x.Title}, pages {x.PageStart} to {x.PageEnd}")).Distinct().ToList();

        // ---- Small helpers --------------------------------------------------------------------------------------------------------------

        private void Add(SlideSpec slide, int extra = 0) => _slides.Add((_stage, slide, extra));

        private static SlideNotes Notes(IReadOnlyList<string>? steps = null) => new(0, steps ?? []);

        private string Joined(IReadOnlyList<string> items) => string.Join(Say("، ", ", "), items);

        private void Text(string heading, IReadOnlyList<string> paragraphs, int extra = 0)
        {
            foreach (var group in Groups(paragraphs, 5, 650)) Add(new SlideSpec(SlideLayout.Section, Notes(), Section: new(heading, group)), extra);
        }

        private void Steps(string heading, string instructions, IReadOnlyList<string> steps, int extra = 0, SlideNotes? notes = null)
        {
            foreach (var group in Groups(steps, 5, 900)) Add(new SlideSpec(SlideLayout.Activity, notes ?? Notes(), Activity: new(heading, instructions, group)), extra);
        }

        private void Table(string heading, string[] header, IReadOnlyList<string[]> rows, int perSlide, string intro = "", string formula = "", int extra = 0, SlideNotes? notes = null)
        {
            for (var i = 0; i < rows.Count; i += perSlide)
                Add(new SlideSpec(SlideLayout.ConceptTable, notes ?? Notes(), ConceptTable: new(heading, i == 0 ? intro : "", [header, .. rows.Skip(i).Take(perSlide)],
                    formula.Length == 0 ? null : Say("العلاقة الرياضية", "Formula"), formula.Length == 0 ? null : formula, FollowsDirection: true)), extra);
        }

        /// <summary>Whole items only, split over more slides when there are too many or their text is too long.</summary>
        private static IEnumerable<List<string>> Groups(IReadOnlyList<string> items, int maxItems, int maxLength)
        {
            var group = new List<string>();
            foreach (var item in items)
            {
                if (group.Count > 0 && (group.Count == maxItems || group.Sum(x => x.Length) + item.Length > maxLength)) { yield return group; group = []; }
                group.Add(item);
            }
            if (group.Count > 0) yield return group;
        }

        /// <summary>Puts the plan's phases (time, both roles, level notes, check) into the speaker notes of the first slide of their stage.</summary>
        private List<SlideSpec> WithPhaseNotes()
        {
            var slides = _slides.Select(x => x.Slide).ToList();
            foreach (var stage in page.LeftOut.Contains(LessonPlanText.Activities) ? [] : LessonTeachingPlan.Stages)
            {
                var phases = plan.Phases.Where(x => x.Stage == stage).ToList();
                if (phases.Count == 0) continue;
                var at = _slides.FindIndex(x => x.Stage == stage);
                if (at < 0) at = slides.Count - 1;
                var lines = phases.SelectMany(x => new[]
                {
                    Say($"المرحلة: {x.Name} ({x.Minutes} د)", $"Phase: {x.Name} ({x.Minutes} min)"), Say("دور المعلم: ", "Teacher: ") + LessonCitations.ForExport(x.Teacher),
                    Say("دور الطلبة: ", "Students: ") + LessonCitations.ForExport(x.Students)
                }).ToList();
                if (stage == "Elaboration") lines.AddRange(lesson.Lines(LessonPlanText.Differentiation));
                var notes = slides[at].Notes;
                slides[at] = slides[at] with
                {
                    Notes = notes with
                    {
                        DurationMinutes = notes.DurationMinutes + phases.Sum(x => x.Minutes), TeachingSteps = [.. lines, .. notes.TeachingSteps],
                        CheckQuestion = stage == "Closing" && plan.Check.Length > 0 ? LessonCitations.ForExport(plan.Check) : notes.CheckQuestion
                    }
                };
            }
            if (lesson.Pictures.Count > 0 && _slides.FindIndex(x => x.Stage == "Explanation") is >= 0 and var drawn)
                slides[drawn] = slides[drawn] with { Notes = slides[drawn].Notes with { TeachingSteps = [.. slides[drawn].Notes.TeachingSteps, .. lesson.Pictures.Select(x => Say("ارسم على السبورة: ", "Draw on the board: ") + x)] } };
            // A mistake the lesson names without its correction is for the teacher only.
            if (_content.Mistakes.FirstOrDefault(x => x.Right.Length == 0) is { } mistake && _slides.FindIndex(x => x.Stage == "Explanation") is >= 0 and var first)
                slides[first] = slides[first] with { Notes = slides[first].Notes with { CommonMisconception = mistake.Wrong } };
            return slides;
        }
    }
}

/// <summary>
/// Diagrams and charts that ORBIT can draw correctly by itself. Each is tied to one exact relation printed in the lesson; for any other relation
/// there is no figure, because a drawing that may be wrong is worse than none.
/// </summary>
internal static class LessonFigures
{
    /// <summary>A text as its own finished sentence, so what follows it can be read alone.</summary>
    public static string Sentence(string text) => text.Length == 0 ? "" : ".!?؟:".Contains(text[^1]) ? text + " " : text + ". ";

    private static readonly Regex Relation = new(@"(?<![\p{L}\p{N}])(?:F(?:net)?|ΣF|a|WF?|w|Fg|v)\s*=\s*(?:m\s*[×·*.]?\s*[ag]|F(?:net)?\s*[×·*.]?\s*d|F(?:net)?\s*/\s*m|Δ?[dx]\s*/\s*Δ?t)(?![\p{L}\p{N}])", RegexOptions.Compiled);
    private static readonly Regex Operators = new(@"[\s×·*.]", RegexOptions.Compiled);
    private const string Value = @"(?<![\p{L}\p{N}.,])(?<value>[0-9]+(?:\.[0-9]+)?)\s*";
    private static readonly Regex Mass = new(Value + @"(?:kg|كغ|كيلوغرام)(?![\p{L}])", RegexOptions.Compiled);
    private static readonly Regex Force = new(Value + @"(?:N|نيوتن)(?![\p{L}])", RegexOptions.Compiled);
    private static readonly Regex Length = new(Value + @"(?:m|متر)(?![\p{L}/])", RegexOptions.Compiled);
    private static readonly Regex Time = new(Value + @"(?:s|ثانية|ثوان)(?![\p{L}])", RegexOptions.Compiled);

    private static DiagramKind? Kind(string formula, string subject)
    {
        // The same letters mean other things in other subjects.
        if (!subject.StartsWith("phy", StringComparison.OrdinalIgnoreCase) && !subject.Contains("science", StringComparison.OrdinalIgnoreCase)) return null;
        return Operators.Replace(formula, "") switch
        {
            "F=ma" or "ΣF=ma" or "Fnet=ma" or "a=F/m" or "a=Fnet/m" or "a=ΣF/m" => DiagramKind.NetForce,
            "W=Fd" or "WF=Fd" => DiagramKind.Work,
            "v=d/t" or "v=Δd/Δt" or "v=Δx/Δt" => DiagramKind.Speed,
            "W=mg" or "w=mg" or "Fg=mg" => DiagramKind.Weight,
            _ => null
        };
    }

    public static DiagramContent? Diagram(TeachingContent content, string subject, bool arabic)
    {
        // The relation may stand in its own line or inside the law in words.
        if (new[] { content.Formula }.Concat(content.OtherFormulas).Concat(content.Laws.SelectMany(x => Relation.Matches(x).Select(m => m.Value)))
            .Select(x => Kind(x, subject)).FirstOrDefault(x => x is not null) is not { } kind) return null;
        string Say(string ar, string en) => arabic ? ar : en;
        var heading = Say("نرسم الموقف", "Picturing it");
        var caption = content.Laws.Count > 0 && content.Laws[0].Length <= 200 ? content.Laws[0] : content.Formula;
        return kind switch
        {
            DiagramKind.NetForce => new(heading, kind, Say("الكتلة m", "mass m"), Say("القوة المحصلة F", "net force F"), Say("التسارع a", "acceleration a"), caption),
            DiagramKind.Work => new(heading, kind, Say("الجسم", "object"), Say("القوة F", "force F"), Say("المسافة d في اتجاه القوة", "distance d along the force"), caption),
            DiagramKind.Speed => new(heading, kind, Say("الجسم", "object"), Say("السرعة v", "speed v"), Say("المسافة d خلال الزمن t", "distance d in time t"), caption),
            _ => new(heading, kind, Say("الكتلة m", "mass m"), Say("الوزن نحو الأسفل", "weight, downwards"), "", caption)
        };
    }

    /// <summary>
    /// The straight line of the relation with the value of the lesson's own worked example. The points are calculated and the caption says so.
    /// Null when the example does not give exactly one such value.
    /// </summary>
    public static ChartContent? Chart(TeachingContent content, string subject, bool arabic)
    {
        if (content.Examples.Count == 0 || Kind(content.Formula, subject) is not { } kind) return null;
        string Say(string ar, string en) => arabic ? ar : en;
        var given = content.Examples[0].Given;
        double? One(Regex quantity) => quantity.Matches(given) is { Count: 1 } found && double.TryParse(found[0].Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
        string Text(double number) => number.ToString("0.###", CultureInfo.InvariantCulture);
        List<ChartPoint> Line(double x, double y) => Enumerable.Range(0, 5).Select(i => new ChartPoint(x * i, y * i)).ToList();
        string Caption(string constant) => Say($"نقاط محسوبة من العلاقة {content.Formula} عند {constant}، وليست نتائج تجربة.", $"Points calculated from {content.Formula} for {constant}; they are not measured results.");
        switch (kind)
        {
            case DiagramKind.NetForce when One(Mass) is { } mass:
                return new(Say("التسارع والقوة المحصلة", "Acceleration and net force"), Say("القوة المحصلة (N)", "Net force (N)"), Say("التسارع (m/s²)", "Acceleration (m/s²)"),
                    Line(mass, 1), Caption(Say($"كتلة ثابتة {Text(mass)} kg", $"a constant mass of {Text(mass)} kg")));
            case DiagramKind.Work when One(Force) is { } force:
                return new(Say("الشغل والمسافة", "Work and distance"), Say("المسافة (m)", "Distance (m)"), Say("الشغل (J)", "Work (J)"),
                    Line(1, force), Caption(Say($"قوة ثابتة {Text(force)} N في اتجاه الحركة", $"a constant force of {Text(force)} N along the motion")));
            case DiagramKind.Speed when One(Length) is { } length && One(Time) is { } time:
                return new(Say("المسافة والزمن", "Distance and time"), Say("الزمن (s)", "Time (s)"), Say("المسافة (m)", "Distance (m)"),
                    Line(time / 4, length / 4), Caption(Say($"سرعة ثابتة {Text(length / time)} m/s", $"a constant speed of {Text(length / time)} m/s")));
            default: return null;
        }
    }
}
