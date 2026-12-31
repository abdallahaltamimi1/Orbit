using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// How a question ends here. Without an answer it is a question about learning. With <paramref name="SearchSchool"/> the approved documents of the person's own
/// school are searched first, and the answer is only used when they do not have it.
/// </summary>
public sealed record AssistantOutcome(PlatformAnswer? Answer, ChatStatus Status = ChatStatus.Answered, ReadIntent? Intent = null, bool Understood = true, bool SearchSchool = false)
{
    public static readonly AssistantOutcome Learning = new((PlatformAnswer?)null);
    /// <summary>For a question that was only taken for a lesson because no model could sort it. It replaces "no approved sources", which would hide the real reason.</summary>
    public PlatformAnswer? Otherwise { get; init; }
}

/// <summary>What the conversation holds for the next question.</summary>
public sealed record AssistantMemory(IReadOnlyList<string> Earlier, ReadIntent? Last, RecordQuery? List = null, AnalysisMemory? Analysis = null, ChatContext? Context = null);

/// <summary>
/// Decides who answers a question:
/// <code>
/// certain without a model (greeting, refusal, an offered question) -> a clear question about the school (its documents) -> intent from the hosted model -> the service of ORBIT that has the facts
/// an analytical question                                          -> the engine of the AI Reports (ChatAnalytics)
/// no model, or no usable reply                                     -> the rules by words (PlatformAssistant), only when they cover the whole question
/// a question about the person's school, or one nobody understood     -> the approved documents of that school (students, teachers and managers of that school)
/// still no answer                                                  -> an honest "not found" or "not understood" with links
/// </code>
/// The model only names an entry of a list. Every fact comes from a query that checks this person again.
/// </summary>
public sealed partial class AssistantRouter(PlatformAssistant platform, AssistantIntentReader reader, ChatRecords records, RecordToolRegistry tools, ChatAnalytics analytics, ChannelFacts channels, ChatNavigator navigator, NavigationRegistry navigation,
    SchoolDocumentAnswer documents, WhoseData whose, ReportService? reports = null)
{
    /// <summary>Whether a model can be asked what a message means.</summary>
    public bool CanAsk => reader.On;

    private static readonly string[] Comparisons = ["compare", "comparison", "versus", "قارن", "مقارنة"];

    public async Task<AssistantOutcome> AnswerAsync(AiPrincipal who, string question, ChatPage? page, AssistantMemory memory, CancellationToken ct)
    {
        var last = memory.Last;
        if (!Guid.TryParse(who.UserId, out var userId)) return AssistantOutcome.Learning;
        var asked = reader.On;
        // The person chose one of the answers to a question back.
        if (ChatAnalytics.Chosen(memory.Analysis, question) is not null && await AnalysisAsync(who, userId, question, false, memory, asked, null, ct) is { } chosen)
            return new(chosen, Intent: last);
        if (await platform.CertainAsync(who, question, page, asked, ct) is { } certain) return new(certain, Intent: Behind(certain));

        var words = new ChatWords(question);
        // Whose data is asked for is read from the words, so no reading of a model can turn it into the person's own data.
        var beyond = OutOfReach.Read(who.Role, words);
        async Task<OutOfReach.Limit?> OfOthersAsync(string? entry, PlatformAnswer? answer) => beyond ?? (await whose.FindAsync(who, question, words, entry, ct) is { } named && !Holds(answer, named.Names) ? named.Limit : null);
        // A clear question about the school does not wait for the model, which can sort it wrongly or be unavailable.
        if (SchoolQuestions.IsClear(words) && AboutSchool(who, question) is { } aboutSchool) return await OwnSchoolOnlyAsync(aboutSchool);

        // A question the school's own documents may answer is checked against them next, before any model is asked to sort it.
        if (await documents.ConcernsSchoolAsync(who, question, ct) && AboutSchool(who, question) is { } inDocuments) return await OwnSchoolOnlyAsync(inDocuments);
        // The documents are those of the own school, so they do not answer a question about another one.
        async Task<AssistantOutcome> OwnSchoolOnlyAsync(AssistantOutcome found) => await whose.OfOtherSchoolAsync(who, question, words, ct) is { } limit ? new(new(limit.Text, []), Intent: Refused) : found;

        // "شو جدولي اليوم؟" has one meaning, so it does not wait for the model either.
        if (beyond is null && OwnTimetable.Read(who.Role, words, last) is { } timetable && await whose.FindAsync(who, question, words, timetable.Id, ct) is null && await records.AnswerAsync(who, ChatRecords.Query(timetable), null, ct) is { } lessons)
            return new(lessons, Intent: timetable, Understood: false);   // where the records assistant is on, it may still word this answer itself

        var aboutOrbit = words.Has(PlatformAssistant.AboutOrbit);
        // "Explain Newton's second law" needs nobody to sort it.
        if (last is null && !aboutOrbit && words.Has(PlatformAssistant.SubjectWords) && !(asked && words.Has(PlatformAssistant.Reasons))) return AssistantOutcome.Learning;

        var (read, state) = asked ? await reader.ReadAsync(who, question, memory.Earlier, last, ct, memory.Context?.Reply) : (null, IntentState.Off);
        if (read is not null)
        {
            var intent = Settle(read);
            // "Compare the classes" is more than the one figure of a prepared question such as "which class submits least".
            if (intent.Id.StartsWith(AssistantIntents.Question, StringComparison.Ordinal) && words.Has(Comparisons))
                intent = new ReadIntent(AssistantIntents.Reports, new Dictionary<string, string>()) { Also = intent.Also, Partial = intent.Partial };
            if (beyond is not null && MayHoldData(intent, words)) return await RefuseAsync(who, userId, beyond, intent, question, words, page, memory, ct);
            if (intent.Id == AssistantIntents.Learning) return AssistantOutcome.Learning;
            // Both groups of a comparison are in the question, also when the model named only one.
            var groups = AskedGroups.Complete(who.Role, intent, tools.Find(who.Role, intent.Id), question);
            intent = groups.Intent;
            if (intent.Id == AssistantIntents.SchoolInformation && AboutSchool(who, question) is { } school) return await OwnSchoolOnlyAsync(school);
            var given = await AllAsync(who, userId, intent, question, page, memory, ct, groups);
            // The names in the question are checked against ORBIT itself, whatever the model made of them.
            if (MayHoldData(intent, words) && (await OfOthersAsync(intent.Id, given) ?? (OutOfReach.IsOnlyAboutOthers(who.Role, words) && Personal.Contains(intent.Id) ? OutOfReach.Others(false) : null)) is { } others)
                return await RefuseAsync(who, userId, others, intent, question, words, page, memory, ct);
            // "Ahmad's marks" asked by a student: the name is no title in their own records, so it is somebody else.
            if (reader.On && MayHoldData(intent, words) && !(intent.Unproven.Count > 0 && HasRows(given)) && OutOfReach.OfSomebody(who.Role, words, Actions.ActionReader.Hide(Actions.ActionReader.Mask(), question)) is { } somebody)
                return new(new(somebody.Text, []), Intent: Refused);
            var answer = (given is null ? null : WithDropped(who, given, intent, question))
                ?? new PlatformAnswer(Say("لا تتوفر هذه البيانات لحسابك حاليًا.", "This is not available for your account right now."), navigator.Match(who, question));
            // "Unclear" often means a question that only the school's own documents can answer.
            return new(answer, Intent: Verified(intent, answer), SearchSchool: intent.Id == AssistantIntents.Unclear && AssistantIntents.MayAskAboutSchool(who));
        }

        if (beyond is not null) return new(new(beyond.Text, []), Intent: Refused);
        // The reply could not be used, but the words say what somebody needs. The person then chooses, instead of having to write it again.
        if (ChatSubjects.Needed(question) is { Count: > 0 } needed)
            return new(new(Say("لست متأكدًا مما تحتاجه بالضبط. إن كان أحد هذه الإجراءات يناسبك فاختره وسأجهّزه معك، أو اكتب ما تريد أن تراه.", "I am not sure what exactly you need. If one of these actions fits, choose it and I will prepare it with you, or write what you would like to see."),
                navigator.Match(who, question)) { Offer = true, OfferFor = needed });
        if (await ByWordsAsync(who, userId, words, question, page, memory, asked, ct) is { } byWords)
        {
            // The rules by words read no names at all, so the same check stands behind them. Steps hold no data.
            if ((byWords.Records is not null || !words.Has(PlatformAssistant.HowTo)) && await OfOthersAsync(byWords.Query?.Tool, byWords) is { } others) return new(new(others.Text, []), Intent: Refused);
            return new(asked ? WithDropped(who, byWords, Behind(byWords) ?? Nothing, question) : byWords, Intent: Behind(byWords));
        }
        // A short follow-up of an ORBIT question belongs to ORBIT as well.
        if (!aboutOrbit && (last is null || words.Has(PlatformAssistant.SubjectWords)))
            return AssistantOutcome.Learning with { Otherwise = asked && !words.Has(PlatformAssistant.SubjectWords) ? NotRead(who, question, state) : null };
        var links = await LikelyPagesAsync(who, question, ct);
        return asked
            ? new(NotRead(who, question, state), ChatStatus.Unavailable, last, false)
            : new(NotUnderstood(who, question, links), Intent: last, Understood: false, SearchSchool: AssistantIntents.MayAskAboutSchool(who));
    }

    /// <summary>
    /// The model says what should happen and what it is about. When both do not fit together, what should happen wins: "add channels" must never be answered with a list of
    /// channels, only because the word "channels" fits that entry. Nothing is carried out here; a change still needs an action of the role, a card and a confirmation.
    /// </summary>
    public static ReadIntent Settle(ReadIntent intent)
    {
        var shows = !intent.Id.StartsWith(AssistantIntents.HowTo, StringComparison.Ordinal) && intent.Id is not (AssistantIntents.Change or AssistantIntents.Unclear or AssistantIntents.Learning or AssistantIntents.Help
            or AssistantIntents.NotAllowed or AssistantIntents.Reports or AssistantIntents.SchoolInformation or AssistantIntents.TakeBack);
        ReadIntent As(string id, string? page = null) => new(id, page is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [AssistantIntents.OnPage] = page }) { Operation = intent.Operation };
        return intent.Operation switch
        {
            Operations.Create or Operations.Edit or Operations.Delete when shows => As(AssistantIntents.Change, intent.Id.StartsWith(AssistantIntents.Page, StringComparison.Ordinal) ? intent.Id[AssistantIntents.Page.Length..] : null),
            Operations.Create or Operations.Edit or Operations.Delete when intent.Id.StartsWith(AssistantIntents.HowTo, StringComparison.Ordinal) =>
                new(AssistantIntents.Change, new Dictionary<string, string> { [Guide] = intent.Id[AssistantIntents.HowTo.Length..] }) { Operation = intent.Operation },
            Operations.Cancel when shows => As(AssistantIntents.TakeBack),
            Operations.Correct when shows => As(AssistantIntents.Unclear),
            _ => intent
        };
    }

    /// <summary>Whether the rows really are about one of these names. Then the query, which checks the person, had them to give.</summary>
    private static bool Holds(PlatformAnswer? answer, IReadOnlyList<string> names) => answer?.Records is { } records && records.Parts.Append(records).SelectMany(r => r.Rows).SelectMany(r => r).Select(RecordArgs.Key) is var cells
        && names.Select(RecordArgs.Key).Any(name => cells.Any(cell => cell.Contains(name, StringComparison.Ordinal)));

    /// <summary>What ORBIT keeps about one student. In a question about "my friend" these entries would show the person's own.</summary>
    private static readonly HashSet<string> Personal = ["student.attendance", "student.progress", "student.achievements", "student.report_cards", "student.submission_rate", "student.assignments"];
    private static readonly ReadIntent Nothing = new(AssistantIntents.Unclear, new Dictionary<string, string>());
    private static readonly ReadIntent Refused = new(AssistantIntents.NotAllowed, new Dictionary<string, string>());

    /// <summary>Whether an answer to this could show data. Steps, a page, a change (which has its own checks) and a lesson question show none.</summary>
    private static bool MayHoldData(ReadIntent intent, ChatWords words) => !intent.Id.StartsWith(AssistantIntents.HowTo, StringComparison.Ordinal) && !intent.Id.StartsWith(AssistantIntents.Page, StringComparison.Ordinal)
        && intent.Id is not (AssistantIntents.Change or AssistantIntents.TakeBack or AssistantIntents.Help or AssistantIntents.SchoolInformation) && !(intent.Id == AssistantIntents.Learning && words.Has(PlatformAssistant.SubjectWords));

    /// <summary>The refusal. When the question also asks for the person's own data ("my marks and my friend's"), that part is answered below it and named as such.</summary>
    private async Task<AssistantOutcome> RefuseAsync(AiPrincipal who, Guid userId, OutOfReach.Limit limit, ReadIntent intent, string question, ChatWords words, ChatPage? page, AssistantMemory memory, CancellationToken ct)
    {
        if (limit.WithOwn && tools.Find(who.Role, intent.Id) is not null && await AnswerAsync(who, userId, intent, question, page, memory, ct) is { } own)
            return new(own with { Text = limit.Text + "\n" + WithDropped(who, own, intent, question).Text }, Intent: Verified(intent, own));
        return new(new(limit.Text, []), Intent: Refused);
    }

    private static bool HasRows(PlatformAnswer? answer) => answer?.Records is { Rows.Count: > 0 };

    /// <summary>What the next message may build on. The words of a hidden label count only when records really had them, and an answer from a table is remembered as that table.</summary>
    internal static ReadIntent Verified(ReadIntent intent, PlatformAnswer answer)
    {
        if (intent.Id.StartsWith(AssistantIntents.Question, StringComparison.Ordinal) && answer.Query is not null) return Behind(answer)! with { Also = intent.Also, Operation = intent.Operation };
        // The answer left a searched word out, so it is no limit for the next message either.
        if (answer.Query is { } ran && ran.Arguments["search"] is null && intent["search"] is not null) intent = intent with { Values = intent.Values.Where(v => v.Key != "search").ToDictionary() };
        return intent.Unproven.Count == 0 || HasRows(answer) ? intent : intent with { Values = intent.Values.Where(v => !intent.Unproven.Contains(v.Key)).ToDictionary(), Unproven = new HashSet<string>() };
    }

    /// <summary>The table an answer came from, for an answer that needed no model.</summary>
    private static ReadIntent? Behind(PlatformAnswer answer) => answer.Query is { } query ? new ReadIntent(query.Tool, query.Arguments.Values) : null;

    /// <summary>A value the server itself sets: the steps that belong to a change.</summary>
    private const string Guide = "guide";

    /// <summary>
    /// A question about the person's school. A student, teacher or manager of one verified school: that school's documents are searched, and the text here is only
    /// used when they do not have it. Without one clear school nothing is searched and the person is told why. Null for a role that has no school.
    /// </summary>
    private AssistantOutcome? AboutSchool(AiPrincipal who, string question)
    {
        if (AssistantIntents.MayAskAboutSchool(who))
            return new(new(Say("لم أجد هذا في وثائق مدرستك المعتمدة المتاحة لك.", "I could not find this in the approved documents of your school that are available to you."), navigator.Match(who, question)),
                ChatStatus.NoSources, new ReadIntent(AssistantIntents.SchoolInformation, new Dictionary<string, string>()), SearchSchool: true);
        if (AssistantIntents.HasSchoolRole(who))
            return new(new(Say("أجيب عن أسئلة المدرسة من وثائقها فقط عندما يكون حسابك مرتبطًا بمدرسة واحدة مؤكدة.",
                "I answer questions about a school from its documents only when your account belongs to one verified school."), []), ChatStatus.NoSources);
        return null;
    }

    /// <summary>
    /// The rules by words, for a question no model has read. They know subjects and not sentences, so they may answer only when nothing in the question limits it in a way they would drop:
    /// "how many assignments last month" must not get the assignments of the year.
    /// </summary>
    /// <param name="failed">A model should have read the question and did not. Then only a plain count or the follow-up list may still come from a report.</param>
    private async Task<PlatformAnswer?> ByWordsAsync(AiPrincipal who, Guid userId, ChatWords words, string question, ChatPage? page, AssistantMemory memory, bool failed, CancellationToken ct)
    {
        var known = ReportAssistant.AudienceOf(who.Role) is { } audience && ReportQuestions.Match(question, audience) is not null;
        var (timed, limited) = (words.Has(PlatformAssistant.Periods), words.Has(PlatformAssistant.Limits));
        if (timed && known || limited && (failed || !known))
        {
            // The analysis uses every word or says that it cannot, so it may be asked without a model.
            if (await AnalysisAsync(who, userId, question, false, memory, false, null, ct) is { Records: not null } figures) return figures;
        }
        var answer = await platform.AnswerAsync(who, question, page, ct);
        // A list of records had its period, and steps or a page have no figures.
        var figure = answer is { Kind: ChatKinds.Report or ChatKinds.ReportWritten } or { OfReport: true } || answer is { Kind: ChatKinds.Platform } && words.Has(PlatformAssistant.Limits) && !known;
        if (figure && failed && !PlatformAssistant.IsPlainCount(words) && !ReportQuestions.AsksForFollowUp(question)) return null;
        return figure && (timed || limited && !known || words.Has(PlatformAssistant.NotInReports) || DropsANumber(question, answer!.Text)) ? null : answer;
    }

    /// <summary>"How many students are in 9A" answered with the whole school: the 9 of the question is nowhere in the answer, so the rule did not use it.</summary>
    private static bool DropsANumber(string question, string answer) => Numbers(question).Except(Numbers(answer)).Any();
    private static IEnumerable<string> Numbers(string text) => System.Text.RegularExpressions.Regex.Matches(Orbit.Ai.Text.ArabicText.Normalize(text), "[0-9]+").Select(m => m.Value);

    /// <summary>Why the question was not read. The person is never told that sources are missing when only the reading failed.</summary>
    private PlatformAnswer NotRead(AiPrincipal who, string question, IntentState state) => new(state switch
    {
        IntentState.Busy => Say("المساعد مشغول بأسئلة كثيرة الآن، فلم يقرأ سؤالك. أعد إرساله بعد لحظات.", "The assistant is busy with many questions, so yours was not read. Send it again in a moment."),
        IntentState.Unusable => Say("تعذّر عليّ قراءة سؤالك بشكل موثوق، لذلك لم أعرض أرقامًا. أعد صياغته بجملة واحدة واضحة.", "I could not read your question reliably, so I show no figures. Please put it in one clear sentence."),
        _ => Say("تعذّر عليّ قراءة سؤالك الآن، لذلك لم أبحث عن إجابة. حاول بعد قليل، أو افتح الصفحة المناسبة.", "I could not read your question right now, so I did not look for an answer. Try again shortly, or open the page you need.")
    }, navigator.Match(who, question));

    /// <summary>
    /// The message names somebody or something, and the reading of the model left that out: "what did Sara get" became "my marks". The figures are then not an answer about that name, so the reply
    /// says whose they are. This needs no list of phrases, so it also covers the wordings that <see cref="OutOfReach"/> does not know.
    /// </summary>
    private PlatformAnswer WithDropped(AiPrincipal who, PlatformAnswer answer, ReadIntent intent, string question)
    {
        if (!reader.On || answer.Records is null or { Rows.Count: 0, Facts.Count: 0 } || intent.Unproven.Count > 0) return answer;
        var mask = Actions.ActionReader.Mask();
        var hidden = System.Text.RegularExpressions.Regex.Matches(Actions.ActionReader.Hide(mask, question), @"\[N\d+\]").Select(m => mask.Reveal(m.Value))
            // The mask also hides ordinary words it does not know. Only what is most likely a name is worth a remark, or half of the answers would carry one.
            .Where(h => QuestionMask.LooksLikeName(h, true)).Concat(NamedSchool().Matches(question).Select(m => m.Value)).Distinct().ToList();
        // A name that a limit or a row of the answer holds was not lost.
        var shown = RecordArgs.Key(answer.Text + answer.Records.Scope + string.Join(' ', intent.Values.Values) + string.Join(' ', intent.Also.SelectMany(a => a.Values.Values)) + string.Join(' ', answer.Records.Parts.Append(answer.Records).SelectMany(r => r.Rows).SelectMany(r => r)));
        hidden = hidden.Where(h => !shown.Contains(RecordArgs.Key(h), StringComparison.Ordinal)).ToList();
        if (hidden.Count == 0) return answer;
        // A first and a family name that no record fits: figures about everybody are no answer to a question about one person, so the person is asked.
        if (who.Role is AiRole.Teacher or AiRole.SchoolAdmin && !OutOfReach.AsksForOwn(who.Role, new ChatWords(question)) && hidden.Where(h => !NamedSchool().IsMatch(question) && h.Split(' ').Count(w => QuestionMask.LooksLikeName(w, true)) > 1).ToList() is { Count: > 0 } unknown)
            return new(Say($"لم أستطع تحديد من تقصد بـ {string.Join("، ", unknown.Select(h => "«" + h + "»"))}، لذلك لم أعرض أي بيانات. اكتب الاسم كما هو مسجّل في أوربت، أو اسأل من دون اسم.",
                $"I could not tell who you mean by {string.Join(", ", unknown.Select(h => "«" + h + "»"))}, so I am not showing any data. Write the name as it is registered in ORBIT, or ask without a name."), []);
        var (names, own) = (string.Join(Say("، ", ", "), hidden.Select(h => "«" + h + "»")), who.Role switch
        {
            AiRole.Student => Say("هذه بياناتك أنت فقط", "These are only your own records"), AiRole.Teacher => Say("هذه بيانات شعبك وعملك أنت فقط", "These are only your own classes and work"),
            AiRole.SchoolAdmin => Say("هذه بيانات مدرستك فقط", "This is only your own school's data"), _ => Say("هذه بيانات المنصة عمومًا", "This is about the platform in general")
        });
        return answer with { Text = own + Say($"، ولم آخذ {names} في الحساب. ", $", and {names} was not taken into account. ") + "\n" + answer.Text };
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\bSchool [A-Z]\w*|(?<!^)\b[A-Z]\w+ School\b")] private static partial System.Text.RegularExpressions.Regex NamedSchool();

    /// <summary>Somebody in need of something that an action can make. The answer to the reading of the model stays, and the actions stand next to it.</summary>
    private static PlatformAnswer? WithChoices(PlatformAnswer? answer, ReadIntent intent, string question) =>
        answer is { Offer: false, OfferFor.Count: 0 } && intent.Id is not (AssistantIntents.Change or AssistantIntents.TakeBack or AssistantIntents.NotAllowed) ? answer with { OfferFor = ChatSubjects.Needed(question) } : answer;

    /// <summary>Every part of the question, one after the other: each part checks the person again, and they share one database connection.</summary>
    private async Task<PlatformAnswer?> AllAsync(AiPrincipal who, Guid userId, ReadIntent intent, string question, ChatPage? page, AssistantMemory memory, CancellationToken ct, AskedGroups.Found? groups = null)
    {
        var words = new ChatWords(question);
        var first = await AnswerAsync(who, userId, intent, question, page, memory, ct);
        PlatformAnswer? Headed(PlatformAnswer? answer, IReadOnlyList<PlatformAnswer?> parts) => answer is null || groups is null || (groups.Labels.Count + groups.Lacking.Count == 0 ? answer.Records is { Rows.Count: > 0 } ? AskedGroups.OneSideOnly(intent, words) : null : AskedGroups.Heading(who.Role, groups, parts, words)) is not { Length: > 0 } heading
            ? answer : answer with { Text = heading + "\n" + answer.Text };
        if (intent.Also.Count == 0 && !intent.Partial) return WithChoices(Headed(first, [first]), intent, question);
        var answers = new List<PlatformAnswer>();
        if (first is not null) answers.Add(first);
        var all = new List<PlatformAnswer?> { first };
        foreach (var part in intent.Also)
        {
            all.Add(await AnswerAsync(who, userId, part, question, page, memory, ct));
            if (all[^1] is { } next) answers.Add(next);
        }
        if (answers.Count == 0) return null;
        var missing = intent.Partial || answers.Count < 1 + intent.Also.Count ? Say("\nلم أستطع تطبيق جزء من سؤالك، فاقرأ الأرقام على أنها أعمّ منه.", "\nI could not apply a part of your question, so read these figures as broader than it.") : "";
        var views = answers.Where(a => a.Records is not null).ToList();
        return Headed(new(string.Join('\n', answers.Select(a => a.Text)) + missing, answers.SelectMany(a => a.Links).DistinctBy(l => l.Href).Take(MostLinks).ToList(), views.Count > 0 ? ChatKinds.Records : answers[0].Kind,
            views.Count == 0 ? null : views[0].Records! with { Parts = views.Skip(1).Select(v => v.Records!).ToList() })
        {
            // "Show more" can continue one list only: the first.
            Query = views.FirstOrDefault()?.Query
        }, all);
    }

    private const int MostLinks = 5;

    private async Task<PlatformAnswer?> AnswerAsync(AiPrincipal who, Guid userId, ReadIntent intent, string question, ChatPage? page, AssistantMemory memory, CancellationToken ct)
    {
        switch (intent.Id)
        {
            case AssistantIntents.ChannelAssignments:
                return await channels.AssignmentsAsync(who, userId, intent["show"], intent["search"], navigator.Link(who, who.Role == AiRole.Teacher ? "Nav.EducationalChannels" : "Nav.SchoolChannels"), ct);
            case AssistantIntents.Channels: return await platform.ChannelsAsync(who, userId, ct);
            case AssistantIntents.Credits: return await platform.PlanAsync(who, userId, ct);
            case AssistantIntents.Reports:
                return await AnalysisAsync(who, userId, question, string.Equals(intent[AssistantIntents.Changes], "yes", StringComparison.OrdinalIgnoreCase), memory, true, intent["report"], ct)
                    ?? await ReportPageAsync(who, userId, intent["report"], ct);
            case AssistantIntents.Change: return await platform.RefuseAsync(who, new ChatWords(question), question, ct, intent[AssistantIntents.OnPage], intent[Guide], memory.Context?.Subject, intent.Operation is Operations.Edit or Operations.Delete);
            case AssistantIntents.TakeBack: return new(Say("حسنًا، لم يتغير شيء. اكتب لي ما تريده الآن.", "All right, nothing was changed. Tell me what you would like now."), []);
            case AssistantIntents.Help: return PlatformAssistant.Capabilities(who);
            case AssistantIntents.NotRecorded: return new(Say("هذه المعلومة ليست من البيانات التي أستطيع قراءتها في أوربت، لذلك لا أعرض رقمًا بديلًا عنها.", "This is not among the data I can read in ORBIT, so I do not show another figure in its place."), navigator.Match(who, question));
            case AssistantIntents.NotAllowed: return new(OutOfReach.General(who.Role).Text, []);
            case AssistantIntents.Unclear when intent.Operation == Operations.Correct:
                return new(Say("يبدو أن ردي السابق لم يكن ما تقصده. ماذا تريد بالضبط: عرض معلومات، أم إضافة أو تعديل شيء، أم فتح صفحة؟", "It seems my last reply was not what you meant. What would you like: to see information, to add or change something, or to open a page?"), []) { Offer = true };
            case AssistantIntents.Unclear: return NotUnderstood(who, question, intent[AssistantIntents.OnPage] is { } likely && await navigation.LinkAsync(who, likely, ct) is { } likelyPage ? [likelyPage] : await LikelyPagesAsync(who, question, ct));
        }
        if (intent.Id.StartsWith(AssistantIntents.HowTo, StringComparison.Ordinal)) return await platform.HowToAsync(who, intent.Id[AssistantIntents.HowTo.Length..], ct);
        if (intent.Id.StartsWith(AssistantIntents.Page, StringComparison.Ordinal))
            return await PageAsync(who, intent.Id[AssistantIntents.Page.Length..], question, ct);
        if (intent.Id.StartsWith(AssistantIntents.Question, StringComparison.Ordinal)) return await FigureAsync(who, intent, question, page, ct);
        var asks = new ChatWords(question);
        intent = AskedRows.WithRows(intent, asks);
        var tool = tools.Find(who.Role, intent.Id);
        var columns = tool?.Columns ?? [];
        var query = ChatRecords.Query(AskedRows.WithPeriod(AskedRows.Complete(intent, columns, asks), tool?.Parameters ?? [], asks));
        var answer = await records.AnswerAsync(who, query, memory.List, ct, intent.Unproven);
        // "How many teachers work here" searched for "work". Nothing has that name, and the question does not call anything so.
        if (answer?.Records is { Rows.Count: 0, Options.Count: 0 } && intent["search"] is { } searched && !intent.Unproven.Contains("search") && AskedRows.IsNoName(searched, question)
            && await records.AnswerAsync(who, query with { Arguments = new RecordArguments(query.Arguments.Values.Where(v => v.Key != "search").ToDictionary()) }, memory.List, ct) is { Records.Rows.Count: > 0 } all)
            return all with { Text = Say($"لا يوجد سجل باسم «{searched}»، لذلك تشمل الإجابة الكل.\n", $"No record is called \"{searched}\", so the answer covers all of them.\n") + all.Text };
        // A question about money must not be answered with other figures as if they were the answer.
        if (answer?.Records is { Columns.Count: > 0 } && AskedRows.LacksMoney(columns, asks))
            return answer with { Text = Say("هذه السجلات لا تتضمن مبالغ مالية، لذلك لا أعرض مبلغًا.\n", "These records hold no amounts of money, so I show none.\n") + answer.Text };
        return answer;
    }

    /// <summary>
    /// The page the model found. "Take me there" and "where is it" want exactly that. "I need a place for my lessons" says neither: a page may be meant, or something new that makes such a
    /// place, so the answer also offers the actions for the things that the message names.
    /// </summary>
    private async Task<PlatformAnswer?> PageAsync(AiPrincipal who, string key, string question, CancellationToken ct)
    {
        var link = await navigation.LinkAsync(who, key, ct);
        var about = ChatSubjects.Needed(question);
        if (link is null)
            return new(Say("هذه الصفحة غير متاحة لحسابك حاليًا.", "This page is not available for your account right now."), navigator.Match(who, question)) { OfferFor = about };
        return new(Say("تجد ذلك في الصفحة التالية:", "You will find it on this page:"), [link]) { OfferFor = about };
    }

    /// <summary>Figures of the AI Reports. Null when this person has no reports, so that the caller can offer something else.</summary>
    private async Task<PlatformAnswer?> AnalysisAsync(AiPrincipal who, Guid userId, string question, bool changes, AssistantMemory memory, bool mayAsk, string? report, CancellationToken ct)
    {
        var link = (await ReportPageAsync(who, userId, report, ct))?.Links.FirstOrDefault();
        return await analytics.AnswerAsync(who, question, changes, memory.Analysis, mayAsk, link, ct) is { } done ? done.Answer with { Analysis = done.Memory } : null;
    }

    /// <summary>One of the questions whose answer is a report figure. The person's own wording is kept when the report rules know it, because it may name a class.</summary>
    private async Task<PlatformAnswer?> FigureAsync(AiPrincipal who, ReadIntent intent, string question, ChatPage? page, CancellationToken ct)
    {
        if (!int.TryParse(intent.Id[AssistantIntents.Question.Length..], out var number) || AssistantIntents.Questions(who.Role).ElementAtOrDefault(number - 1) is not { En: not null } known) return null;
        var audience = ReportAssistant.AudienceOf(who.Role)!.Value;
        var report = (ReportQuestions.Match(known.Ar, audience) ?? ReportQuestions.Match(known.En, audience))?.Key;
        var own = report is not null && ReportQuestions.Match(question, audience)?.Key == report;
        // A hidden word is only the name of a class when there is such a class. "Give me [N1] of the numbers" would otherwise limit the answer to a class that nobody named.
        var (place, note) = (intent["section"], "");
        if (place is not null && intent.Unproven.Contains("section") && !await records.IsClassAsync(who, place, ct))
        {
            // Right behind "class" it was meant as one, so the person is told that there is none.
            if (OutOfClass(question, place)) note = Say($"لم أجد شعبة باسم «{place}»، لذلك تشمل الإجابة كل الشعب.\n", $"I found no class called \"{place}\", so the answer covers all classes.\n");
            place = null;
        }
        var (asks, words) = (new ChatWords(known.En), new ChatWords(question));
        var specific = AskedRows.PerWhat(words) is not null || AskedRows.Ranking(words) is not null;
        var wording = own || specific ? question : known.En + " " + question;
        // The prepared question may rank the other way round ("the lowest" for "who has the most"), or not at all.
        var values = AskedRows.Ranking(words) is { } rank && rank != AskedRows.Ranking(asks) ? intent.Values.Append(new(RecordRefine.Order, rank)).DistinctBy(v => v.Key).ToDictionary() : intent.Values;
        if (report is not null && AskedRows.ForReport(who.Role, report, new ChatWords(wording), values) is { } rows && await platform.RowsAsync(who, rows, wording, place, page, ct, asks) is { } table) return table with { Text = note + table.Text };
        var answer = await platform.ReportAsync(who, own ? question : Say(known.Ar, known.En) + (place is null ? "" : " " + place), page, ct);
        return answer is null || note.Length == 0 ? answer : answer with { Text = note + answer.Text };
    }

    private static bool OutOfClass(string question, string place) => System.Text.RegularExpressions.Regex.IsMatch(ChatWords.Clean(question), @"(شعبه|الشعبه|الصف|صف|class|section|grade) " + System.Text.RegularExpressions.Regex.Escape(ChatWords.Clean(place)));

    private async Task<PlatformAnswer?> ReportPageAsync(AiPrincipal who, Guid userId, string? key, CancellationToken ct)
    {
        if (navigator.Link(who, who.Role == AiRole.PlatformAdmin ? "Nav.AdminReports" : "Nav.Reports") is not { } link) return null;
        if (reports is not null && key is not null && ReportAssistant.AudienceOf(who.Role) is { } audience)
        {
            Guid? school = who.Role == AiRole.SchoolAdmin && Guid.TryParse(who.SchoolId, out var own) ? own : null;
            if ((await reports.ListAsync(userId, school, ct, audience))?.FirstOrDefault(r => r.Key == key) is { } report)
                link = new(report.Title, link.Href.Split('?')[0].TrimEnd('/') + "/" + report.Key + (school is { } id ? $"?school={id}" : ""));
        }
        return new(Say("هذا سؤال تحليلي، والتقرير أنسب له: فيه الرسوم والمقارنات والخيارات.", "This is an analytical question. The report answers it better, with its charts, comparisons and filters."), [link]);
    }

    /// <summary>The page the words name, or else the page where the thing in the message is managed. Only pages of this account.</summary>
    private async Task<IReadOnlyList<ChatLink>> LikelyPagesAsync(AiPrincipal who, string question, CancellationToken ct)
    {
        // "حساب" is also a word of the profile page, so the page of the one thing that is named comes first.
        var about = ChatSubjects.Wanted(new ChatWords(question));
        if (about.Count != 1 && navigator.Match(who, question) is { Count: > 0 } named) return named;
        foreach (var page in about.SelectMany(s => s.Pages))
            if (await navigation.LinkAsync(who, page, ct) is { } link) return [link];
        return navigator.Match(who, question);
    }

    private static PlatformAnswer NotUnderstood(AiPrincipal who, string question, IReadOnlyList<ChatLink> links)
    {
        var all = AssistantIntents.Questions(who.Role);
        var about = ChatSubjects.Wanted(new ChatWords(question));
        var fitting = all.Where(q => ChatSubjects.In(new ChatWords(q.Ar)).Intersect(about).Any()).Take(3).ToList();
        if (about.Count > 0)
            return new(string.Join('\n', [Say("لم أفهم المطلوب تمامًا، وأستطيع مساعدتك في هذا بأكثر من طريقة. ماذا تريد؟", "I did not fully understand that. I can help with this in more than one way. What would you like?"), .. fitting.Select(q => "• " + Say(q.Ar, q.En)),
                Say("• أو اكتب: عرض القائمة، أو العدد، أو إضافة جديد.", "• Or write: show the list, how many, or add a new one.")]), links) { OfferFor = about.Select(s => s with { PlaceActions = [] }).ToList() };   // where such a thing is put was not asked
        var examples = all.Take(2).Select(q => Say(q.Ar, q.En));
        return new(string.Join('\n', [Say("لم أفهم المطلوب تمامًا. جرّب سؤالًا أوضح، مثل:", "I did not fully understand that. Try a clearer question, such as:"), .. examples,
            Say("واذكر إن كنت تريد عرض شيء، أو إضافته، أو تعديله، أو فتح صفحته.", "Say whether you want to see something, add it, change it or open its page.")]), links);
    }
}
