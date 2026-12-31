using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Jobs;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>
/// Prepares, shows, confirms and carries out the actions of the assistant.
/// <code>
/// asking (a detail is missing) -> ready (the card shows everything) -> the person presses confirm -> running -> done or failed
/// </code>
/// The rules that hold for every action:
///  - only <see cref="ConfirmAsync"/> carries something out, and only for the button of the card. A written "yes" never does;
///  - the confirmation names the revision of the card the person saw. The details are looked up again first; if anything reads differently now, the card is shown again;
///  - a plan can be confirmed once. A second press gets the same result and starts nothing;
///  - the confirmation is written to the audit trail before the action runs.
/// </summary>
public sealed partial class ActionAssistant(ActionRegistry registry, ActionPlanStore plans, ActionReader reader, ActionAudit audit, AiJobService jobs, IHttpContextAccessor accessor, TimeProvider clock,
    ILogger<ActionAssistant> log)
{
    private const int MaxDirectWords = 12;
    /// <summary>The message that the reader answered in this request, see <see cref="ReadAsync"/>.</summary>
    private string? readFor;
    [GeneratedRegex("[«\"“][^»\"”]*[»\"”]")] private static partial Regex Quoted();
    private static readonly string[] Yes = ["yes", "ok ", "okay", "confirm", "do it", "go ahead", "sure ", "نعم", "أكد", "أكيد", "موافق", "تمام", "نفذ", "أيوه", "ايوا", "ماشي", "أوكي"];
    // A message takes the request back only when it says nothing else. One more word is a wish: "لا بدي قناة عامة" corrects the card and must not close it.
    private static readonly HashSet<string> CancelWords = Words("ألغ ألغي ألغيه ألغيها ألغى إلغاء كنسل كنسلها بطل بطلت بطلنا تراجع تراجعت انسى انساه انساها انسي بلاش وقف أوقف cancel stop nevermind forget abort undo drop");
    private static readonly HashSet<string> No = Words("لا لأ لأه no nope خلص خلاص");
    private static readonly HashSet<string> Polite = Words("طيب معلش شكرا من فضلك لو سمحت هلأ هسا ok please thanks thank you");
    private static readonly HashSet<string> TheRequest = Words("الطلب طلبي العملية الموضوع البطاقة الإجراء هذا هذه هاد هاي كل شي شيء إياه إياها it this that the request action card");
    // "I do not want it" cancels, "I do not want to cancel" does not.
    private static readonly string[] NotWanted = ["ما بدي", "مابدي", "مابديش", "بديش", "مش لازم", "never mind", "i dont want", "dont want"];
    private static readonly string[] Refusal = ["لا ", "لأ ", "مش ", "no ", "not "];
    private static HashSet<string> Words(string list) => ChatWords.Clean(list).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    private static bool TakesBack(ChatWords message)
    {
        var text = message.Text;
        foreach (var phrase in NotWanted) text = text.Replace(ChatWords.Clean(phrase), "", StringComparison.Ordinal);
        var refused = text.Length != message.Text.Length;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!words.All(w => CancelWords.Contains(w) || No.Contains(w) || Polite.Contains(w) || TheRequest.Contains(w))) return false;
        var cancels = words.Any(CancelWords.Contains);
        if (refused || cancels) return refused != cancels;
        // A bare "no". "No, this one" points at something else and is left to the model.
        return words.Any(No.Contains) && !words.Any(TheRequest.Contains);
    }

    private static readonly string[] Protected = ["delete", "remove", "approve", "reject", "accept", "suspend", "reactivate", "activate", "deactivate", "pay ", "refund", "buy ", "subscribe", "upgrade", "downgrade", "archive", "reset", "grant",
        "احذف", "حذف", "تحذف", "امسح", "اعتمد", "تعتمد", "اعتماد", "اقبل", "تقبل", "ارفض", "ترفض", "علق ", "تعلق", "أوقف", "ادفع", "تدفع", "اشتر", "تشتري", "فعل ", "تفعل", "امنح", "أرشف", "شيل "];

    // Verbs that begin an order. Together with the words of an action they are enough to know that a change is wanted.
    private static readonly string[] Orders = ["register", "enroll", "enrol ", "import", "upload", "create", "make ", "prepare", "generate", "write", "post ", "publish", "announce", "schedule", "arrange", "set up", "add ", "assign", "allocate", "transfer", "move ", "join", "start ",
        "mark ", "ask ", "request", "new ", "i want to", "i need to", "i would like to", "سجل ", "تسجل ", "أسجل ", "نسجل ", "تسجيل ", "سجلي ", "استورد", "تستورد", "ارفع ", "ترفع ", "أنشئ", "تنشئ", "إنشاء ", "اعمل", "تعمل", "أعمل", "نعمل", "سوي", "تسوي", "أسوي", "جهز", "تجهز", "حضر ", "تحضر", "اكتب", "تكتب", "انشر",
        "تنشر", "نزل ", "تنزل", "أعلن", "تعلن", "عمم", "جدول ", "تجدول", "رتب", "ترتب", "حدد ", "أضف", "تضيف", "ضيف", "أضيف", "كلف", "تكلف", "وزع", "أسند", "عين ", "انقل", "تنقل", "حول ", "انضم", "ضمني", "تضمني", "اشترك في", "ابدأ", "علم ", "اطلب", "تطلب", "حط ", "بدي ", "بدنا ", "أريد ", "أبغى", "أبي "];
    /// <summary>"No, I want ...". In Jordan "ما بدي" is the refusal, and "لا بدي" says what is wanted instead.</summary>
    private static readonly string[] Instead = ["لا بدي ", "لأ بدي ", "لا بدنا ", "no i want ", "no i need "];
    private static readonly string[] NameWords = ["اسم", "سمي", "عنوان", "name", "call it", "title"];
    private static readonly string[] Again = ["and ", "also", "same", "another", "again", "one more", "كمان", "أيضا", "نفس", "مثل", "مرة أخرى", "مرة ثانية", "برضه", "برضو", "وكمان", "وأيضا", "ونفس"];

    /// <summary>Whether the message begins with an order. "حضرلي" is "حضر" with "for me" joined to it.</summary>
    private static bool BeginsOrder(ChatWords order)
    {
        if (order.StartsWith(Orders) || MeaningWords.WithPlainAdd(order).StartsWith(Orders)) return true;
        var first = order.Take(1).Text;
        return ForMe.FirstOrDefault(e => first.Length >= e.Length + 3 && first.EndsWith(e, StringComparison.Ordinal)) is { } end && new ChatWords(first[..^end.Length] + " " + order.Skip(1).Text).StartsWith(Orders);
    }
    private static readonly string[] ForMe = ["يلي", "يلنا", "لي", "لنا"];

    public IReadOnlyList<ActionChoice> Choices(AiRole role) => registry.For(role).Select(a => new ActionChoice(a.Id, a.Title, a.TakesFile)).ToList();

    /// <summary>The actions of this role that make these things, and the places they are put in. Empty when there is none: to hand over a channel is no answer to "add a channel".</summary>
    public IReadOnlyList<ActionChoice> Choices(AiRole role, IEnumerable<ChatSubject> about)
    {
        var fitting = about.SelectMany(s => s.Actions.Concat(s.PlaceActions)).ToHashSet();
        return Choices(role).Where(a => fitting.Contains(a.Id) && registry.Find(role, a.Id) is { ChangesExisting: false }).ToList();
    }

    /// <summary>The actions for the buttons of the assistant: those of the open page first.</summary>
    public IReadOnlyList<ActionChoice> Suggested(AiPrincipal who, string? path)
    {
        var here = ChatNavigator.KeyOf(who, path);
        return registry.For(who.Role).OrderByDescending(a => here is not null && a.Page == here).Select(a => new ActionChoice(a.Id, a.Title, a.TakesFile)).ToList();
    }

    // ---- Words ------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Reads one message. Null when it is not about an action; the ordinary assistant then answers.</summary>
    /// <param name="sure">True when the message is already known to ask for a change.</param>
    /// <param name="operation">What the first step found out (see <see cref="Operations"/>). This step only chooses the action for it and may not turn it into something else.</param>
    public async Task<ActionReply?> ReadAsync(AiPrincipal who, string conversationId, string question, string? pagePath, IReadOnlyList<string> earlier, bool sure, CancellationToken ct, ChatContext? context = null, string? operation = null)
    {
        var actions = registry.For(who.Role);
        if (Person(who) is null || actions.Count == 0) return null;
        var plan = plans.Of(conversationId, who);
        var open = plan is { IsOpen: true } && plan.Step.State != ActionState.Running ? plan : null;
        var words = new ChatWords(question);
        if (open is not null && TakesBack(words)) return await CancelAsync(who, open.Id, ct);
        if (open is not null && words.Count <= 4)
        {
            if (words.StartsWith(Yes))
                return new(open.Step.State == ActionState.Asking ? Say("بقيت تفاصيل ناقصة. أكملها في البطاقة ثم أكّد.", "Some details are still missing. Complete them on the card, then confirm.")
                    : Say("راجع البطاقة، ثم اضغط زر التأكيد فيها. لا أنفّذ شيئًا قبل ذلك.", "Check the card, then press its confirm button. Nothing runs before that."), Card(who, open), []);
        }
        // "No, I meant add a new one": the thing comes from the conversation, and from here on the message counts as if it had named it.
        var leftOut = context?.Subject is not null && ChatSubjects.LeavesOut(words) ? context.Subject : null;
        IReadOnlyList<ChatSubject> about = leftOut is null ? ChatSubjects.In(words) : [leftOut];
        if (leftOut is not null) words = new ChatWords(question + " " + leftOut.Words[0]);
        var plain = PlatformAssistant.WithoutPolite(words);
        var instead = plain.StartsWith(Instead);
        if (instead) plain = plain.Skip(1);
        if (plain.StartsWith(Protected)) return null;   // the ordinary assistant says where the protected page is
        // No action of the assistant deletes anything, so there is nothing to choose and no second request is needed.
        if (operation == Operations.Delete && open is null) return null;
        // The same holds for a change of something that exists, unless an action of the subject can do it.
        var edits = open is null && (operation == Operations.Edit || ChatSubjects.FirstChange(plain) == WantedChange.Edit);
        if (edits && about.Count > 0 && !actions.Any(a => a.ChangesExisting && about.Any(s => s.Actions.Contains(a.Id)))) return null;
        // "Create a summary of the lesson" is a question for the learning sources, not an order.
        // What stands in quotation marks is a title or a text of the person: "Schedule a meeting "Questions"" asks for no questions.
        var asked = PlatformAssistant.WithoutPolite(new ChatWords(Quoted().Replace(question, " ")));
        // "ضيفلي", "ضفلي" and "نضيف" are all "أضف", so an action has to know only that one.
        var known = MeaningWords.WithPlainAdd(words);
        var named = asked.Take(5).Has(PlatformAssistant.Material) ? [] : actions.Where(a => known.HasAll(a.Cues)).ToList();
        var order = sure || PlatformAssistant.AsksToChange(plain) || named.Count > 0 && BeginsOrder(plain);
        // "The same for class B", right after an action.
        var again = open is null && plan is { Step.State: ActionState.Done } && reader.On && words.Count <= MaxDirectWords && words.StartsWith(Again);
        if (open is null && !order && !again) return null;
        if (open is not null && !order && await FillAsync(who, open, question, words, ct) is { } filled) return filled;

        // The reader already looked at this message in the first pass and found no action. The words decide now; asking the same question again would only cost time.
        if (sure && readFor == question) return Proven(plain, words, named, about, question, false) is { } certain
            ? await StartAsync(who, conversationId, pagePath, [new ActionStep(certain.Id, new Dictionary<string, string>(), question)], ct) : leftOut is not null ? Offer(who, about) : null;
        if (reader.On)
        {
            var hints = context?.Reply + (leftOut is null ? "" : $"\nThe message leaves the thing out. It means another {leftOut.Key}.") + (operation is null ? "" : "\nEstablished operation: " + operation);
            var read = await reader.ReadAsync(who, question, earlier, plan?.Step, ct, hints.Length == 0 ? null : hints);
            if (read is not null)
            {
                readFor = question;
                if (read.Cancels && open is not null) return await CancelAsync(who, open.Id, ct);
                if (read.Protected is not null) return null;
                // The words of ORBIT prove the action: the model may add details to it, but it cannot replace it by nothing or by something else.
                if (Proven(plain, words, named, about, question, instead && open is not null) is { } proven && read.Steps.All(s => named.All(n => n.Id != s.Id)))
                    return await StartAsync(who, conversationId, pagePath, [new ActionStep(proven.Id, Carried(proven, open, read), question)], ct);
                if (read.Steps.Count == 0) return null;
                // "Add a new one" about channels, read as a lesson: the subject was settled before this step, so the person chooses among its actions.
                if (leftOut is not null && read.Steps.All(s => !leftOut.Actions.Contains(s.Id))) return Offer(who, about);
                // "I need a place for my lessons" can mean a lesson or a channel to share it in. Nothing in the message decides that.
                if (sure && open is null && ChatSubjects.NeedsAPlace(words) && about.Count > 0 && Offer(who, about) is { Choices.Count: > 1 } places) return places;
                // "Change the time of the meeting" must not schedule a second meeting.
                if (edits && read.Steps.All(s => registry.Find(who.Role, s.Id) is { ChangesExisting: false } && named.All(n => n.Id != s.Id))) return null;
                if (read.Updates && open is not null && read.Steps is [var change] && change.Id == open.Step.ActionId)
                    return change.Values.Count == 0 && words.StartsWith(Refusal) ? Unchanged(who, open) : await ChangeAsync(who, open, change.Values, null, ct);
                // "The same for class B" after a finished action: its details stay, except for what the message changes.
                if (read.Updates && open is null && plan is not null && read.Steps is [var repeat] && repeat.Id == plan.Step.ActionId)
                    return await StartAsync(who, conversationId, pagePath, [new ActionStep(repeat.Id, plan.Step.Values.Concat(repeat.Values).GroupBy(v => v.Key).ToDictionary(v => v.Key, v => v.Last().Value), null)], ct);
                return await StartAsync(who, conversationId, pagePath, read.Steps.Select(s => new ActionStep(s.Id, new Dictionary<string, string>(s.Values), null)).ToList(), ct);
            }
        }
        // "No, ..." about the open card, and nobody could read what is wanted instead. Closing the card would be a guess.
        if (open is not null && !sure && !order && words.StartsWith(Refusal)) return Unchanged(who, open);
        if (!order) return null;
        // Without a usable answer of a model: the words that name an action, otherwise the list to choose from.
        var sureOf = Proven(plain, words, named, about, question, instead && open is not null) ?? named.OrderByDescending(a => about.Count > 0 && about[0].Actions.Contains(a.Id)).FirstOrDefault();
        return sureOf is not null ? await StartAsync(who, conversationId, pagePath, [new ActionStep(sureOf.Id, new Dictionary<string, string>(), question)], ct)
            : Offer(who, about) ?? new(Which, null, [], Choices(who.Role));
    }

    private static string Which => Say("أي إجراء تريد؟ اختر واحدًا وسأجهّزه معك.", "Which action do you mean? Choose one and I will prepare it with you.");

    private ActionReply Unchanged(AiPrincipal who, ActionPlan open) =>
        new(Say("لم ألغِ البطاقة. عدّل التفاصيل فيها مباشرة، أو اكتب «إلغاء» لإغلاقها.", "I did not close the card. Change its details directly, or write \"cancel\" to close it."), Card(who, open), []);

    /// <summary>The actions for these things to choose from. Null when this role has none.</summary>
    private ActionReply? Offer(AiPrincipal who, IReadOnlyList<ChatSubject> about) => Choices(who.Role, about) is { Count: > 0 } fitting ? new(Which, null, [], fitting) : null;

    /// <summary>
    /// The one action that the message itself orders: an order, right behind it the thing, and only one action fits both. "سجل حضور الطالب" names the words of "register a student",
    /// but the student does not follow the order, so it proves nothing and the model decides.
    /// </summary>
    /// <param name="instead">"No, I want ..." while a card is open: a wish is then as good as an order, because it says what the card should have been.</param>
    private static AssistantAction? Proven(ChatWords order, ChatWords message, IReadOnlyList<AssistantAction> named, IReadOnlyList<ChatSubject> about, string question, bool instead)
    {
        if (about.Count == 0 || question.Contains('?') || question.Contains('؟') || message.Has(NameWords)) return null;
        if (!(instead || PlatformAssistant.AsksToChange(order) || BeginsOrder(order)) || !ChatSubjects.Follows(order, about[0])) return null;
        var fits = named.Where(a => about[0].Actions.Contains(a.Id)).ToList();
        // "أضف قناة عامة" fits both kinds of channel. The one that is also named without the verb is meant.
        if (fits.Count > 1) fits = fits.Where(a => order.Skip(1).HasAll(a.Cues)).ToList();
        return fits is [var only] ? only : null;
    }

    /// <summary>What the person already gave stays when another action of the same subject takes the place of the first one: the subject of a class channel is also that of a public one.</summary>
    private Dictionary<string, string> Carried(AssistantAction wanted, ActionPlan? open, ReadActions read)
    {
        var values = new Dictionary<string, string>();
        if (ChatSubjects.OfAction(wanted.Id) is not { } subject) return values;
        void Take(string name, string value) { if (value.Length > 0 && wanted.Inputs.Any(i => i.Name == name)) values[name] = value; }
        if (open is not null && subject.Actions.Contains(open.Step.ActionId))
            foreach (var field in open.Step.Form?.Fields ?? []) if (field.Kind != ActionFieldKind.File) Take(field.Name, field.Shown);
        foreach (var step in read.Steps.Where(s => subject.Actions.Contains(s.Id)))
            foreach (var (name, value) in step.Values) Take(name, value);
        return values;
    }

    /// <summary>The next missing detail, answered in a few words. It needs no model when the answer fits.</summary>
    private async Task<ActionReply?> FillAsync(AiPrincipal who, ActionPlan plan, string question, ChatWords words, CancellationToken ct)
    {
        if (plan.Step.Form?.Fields.FirstOrDefault(f => f.Required && f.Shown.Length == 0) is not { } missing || words.Count > MaxDirectWords || question.Contains('?') || question.Contains('؟')) return null;
        var fits = missing.Kind switch
        {
            ActionFieldKind.Choice or ActionFieldKind.Choices => ActionForm.Match(question, missing.Options) is not null,
            ActionFieldKind.Email => question.Contains('@'),
            ActionFieldKind.Link => question.Contains("https://", StringComparison.OrdinalIgnoreCase),
            ActionFieldKind.Number => question.Any(char.IsDigit),
            // Free words may also be a new question. A model can tell; without one they are the answer unless they speak of ORBIT.
            ActionFieldKind.Text or ActionFieldKind.Long => !reader.On && !words.Has(PlatformAssistant.AboutOrbit),
            _ => false
        };
        return fits ? await ChangeAsync(who, plan, new Dictionary<string, string> { [missing.Name] = question }, null, ct) : null;
    }

    // ---- The card -----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Opens the card of one action, for a button instead of a sentence.</summary>
    public async Task<ActionReply?> OpenAsync(AiPrincipal who, string conversationId, string actionId, string? pagePath, CancellationToken ct) =>
        registry.Find(who.Role, actionId) is null || Person(who) is null ? null : await StartAsync(who, conversationId, pagePath, [new ActionStep(actionId, new Dictionary<string, string>(), null)], ct);

    private async Task<ActionReply> StartAsync(AiPrincipal who, string conversationId, string? pagePath, IReadOnlyList<ActionStep> steps, CancellationToken ct)
    {
        var plan = plans.Start(who, conversationId, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en", pagePath, steps);
        await BuildAsync(who, plan, ct);
        return Reply(who, plan);
    }

    /// <summary>The plan as it is now. For a background job it asks how far the job is.</summary>
    public Task<ActionReply?> ViewAsync(AiPrincipal who, string planId, CancellationToken ct) => WithPlanAsync(who, planId, async plan =>
    {
        int? progress = null;
        var finished = (string?)null;
        if (plan.Step is { State: ActionState.Running, Outcome.Job: { } jobId } step && accessor.HttpContext is { } http)
        {
            var job = await jobs.GetAsync(http.User, jobId, ct);
            progress = job?.Progress ?? 0;
            if (job is null || Data.AiJobStatus.IsFinished(job.Status))
            {
                var ok = job is { Status: "Completed" };
                IReadOnlyList<ChatLink> links = job?.ResultUrl is { } url ? [new(Say("افتح النتيجة", "Open the result"), url)] : [];
                step.Outcome = new(ok, ok ? Say("اكتمل الإنشاء، والنتيجة جاهزة للمراجعة.", "It is ready for you to review.") : Say("لم يكتمل الإنشاء. لم يُحفظ شيء، ويمكنك المحاولة مجددًا.", "It could not be created. Nothing was saved, and you can try again."), links, Job: jobId);
                finished = await EndAsync(who, plan, ct);
                progress = null;
            }
        }
        return Reply(who, plan, progress: progress) with { Finished = finished };
    }, ct);

    public ActionCard? Current(AiPrincipal who, string conversationId) => plans.Of(conversationId, who) is { } plan && plan.Step.State != ActionState.Cancelled ? Card(who, plan) : null;

    /// <summary>New values from the card. Only fields that the card has are read, and a file is never one of them.</summary>
    public Task<ActionReply?> UpdateAsync(AiPrincipal who, string planId, IReadOnlyDictionary<string, string?> values, CancellationToken ct) => WithPlanAsync(who, planId, async plan =>
    {
        if (!plan.IsOpen || plan.Step.State == ActionState.Running) return Reply(who, plan);
        var known = (plan.Step.Form?.Fields ?? []).Where(f => f.Kind != ActionFieldKind.File).Select(f => f.Name).ToHashSet();
        return await ApplyAsync(who, plan, values.Where(v => known.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value ?? ""), null, ct);
    }, ct);

    private async Task<ActionReply> ChangeAsync(AiPrincipal who, ActionPlan plan, IReadOnlyDictionary<string, string> values, string? notice, CancellationToken ct) =>
        await WithPlanAsync(who, plan.Id, same => ApplyAsync(who, same, values, notice, ct), ct) ?? new(Expired, null, []);

    private async Task<ActionReply> ApplyAsync(AiPrincipal who, ActionPlan plan, IReadOnlyDictionary<string, string> values, string? notice, CancellationToken ct)
    {
        foreach (var (name, value) in values) plan.Step.Values[name] = value;
        if (plan.Step.State == ActionState.Failed) plan.Step.Retry();
        plan.Revision++;
        await BuildAsync(who, plan, ct);
        return Reply(who, plan, notice);
    }

    /// <summary>A file for the open action, or for the one action of the role that starts with a file. It never reaches a model.</summary>
    public async Task<ActionReply?> AttachAsync(AiPrincipal who, string conversationId, string? planId, string? pagePath, IFormFile file, CancellationToken ct)
    {
        var plan = plans.Find(planId, who) ?? plans.Of(conversationId, who);
        if (plan is null || !plan.IsOpen || plan.Step.State == ActionState.Running || registry.Find(who.Role, plan.Step.ActionId)?.TakesFile != true)
        {
            if (registry.For(who.Role).FirstOrDefault(a => a.TakesFile) is not { } takes || await OpenAsync(who, conversationId, takes.Id, pagePath, ct) is not { Card.Id: var id } || (plan = plans.Find(id, who)) is null) return null;
        }
        return await WithPlanAsync(who, plan.Id, async same =>
        {
            var problem = same.Step.Form!.Blocked ? null : await registry.Find(who.Role, same.Step.ActionId)!.AttachAsync(same.Step.Form, file, ct);
            if (same.Step.State == ActionState.Failed) same.Step.Retry();
            same.Revision++;
            await BuildAsync(who, same, ct);
            return Reply(who, same, problem);
        }, ct);
    }

    /// <summary>Closes the card that is open in this conversation. Null when there is none.</summary>
    public async Task<ActionReply?> CancelOpenAsync(AiPrincipal who, string conversationId, CancellationToken ct) =>
        plans.Of(conversationId, who) is { IsOpen: true } plan && plan.Step.State != ActionState.Running ? await CancelAsync(who, plan.Id, ct) : null;

    public Task<ActionReply?> CancelAsync(AiPrincipal who, string planId, CancellationToken ct) => WithPlanAsync(who, planId, plan =>
    {
        // What is running cannot be taken back here, and what is done stays done.
        if (!plan.IsOpen || plan.Step.State == ActionState.Running) return Task.FromResult(Reply(who, plan));
        foreach (var step in plan.Steps.Skip(plan.Current)) step.State = ActionState.Cancelled;
        plan.Revision++;
        var done = plan.Steps.Count(s => s.State == ActionState.Done);
        return Task.FromResult(new ActionReply(done == 0 ? Say("أُلغي الطلب، ولم يتغير شيء.", "Cancelled. Nothing was changed.") : Say("أُلغيت الخطوات المتبقية. ما نُفّذ قبلها بقي كما هو.", "The remaining steps were cancelled. What was already done stays."), Card(who, plan), []));
    }, ct);

    // ---- Carrying out -------------------------------------------------------------------------------------------------------------------------------

    /// <param name="revision">The revision of the card the person confirmed.</param>
    /// <param name="stepNumber">The step the person confirmed. A second press for a step that is over gets its result, never the next step.</param>
    public Task<ActionReply?> ConfirmAsync(AiPrincipal who, string planId, int revision, int stepNumber, CancellationToken ct) => WithPlanAsync(who, planId, async plan =>
    {
        if (stepNumber != plan.Current || !plan.IsOpen || plan.Step.State == ActionState.Running) return Reply(who, plan);
        var step = plan.Step;
        var action = registry.Find(who.Role, step.ActionId)!;
        if (step.State == ActionState.Failed) step.Retry();
        var seen = revision == plan.Revision ? Look(step) : null;
        await BuildAsync(who, plan, ct);
        if (step.State != ActionState.Ready || seen is null || seen != Look(step))
        {
            plan.Revision++;
            return Reply(who, plan, step.State == ActionState.Ready ? Say("تغيّرت التفاصيل منذ عرضها. راجعها ثم أكّد من جديد.", "The details have changed since you saw them. Check them and confirm again.") : null);
        }
        if (!await audit.SaveAsync(Person(who)!.UserId, ActionAudit.Confirmed, step.Key, step.ActionId))
            return Reply(who, plan, Say("تعذّر تسجيل التأكيد، لذلك لم يُنفَّذ شيء. حاول بعد قليل.", "Your confirmation could not be recorded, so nothing was done. Try again shortly."));

        step.State = ActionState.Running;
        try
        {
            // From here a closed page does not stop the action halfway: it ends, and the result is in the conversation.
            step.Outcome = await action.RunAsync(step.Form!, CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Assistant: the action {Action} failed.", step.ActionId);
            step.Outcome = ActionOutcome.Failed(Say("لم يكتمل التنفيذ بسبب خطأ غير متوقع. تحقق من الصفحة قبل أن تحاول مجددًا.", "This did not complete because of an unexpected error. Check the page before you try again."));
        }
        log.LogInformation("Assistant: {Action} for {Role} ended with {Result}.", step.ActionId, who.Role, step.Outcome.Ok ? "ok" : "a refusal");
        if (step.Outcome is { Ok: true, Job: not null })
        {
            await audit.SaveAsync(Person(who)!.UserId, ActionAudit.Queued, step.Key, step.ActionId);
            plans.Remember(who, step);
            plan.Revision++;
            return Reply(who, plan, progress: 0);
        }
        var finished = await EndAsync(who, plan, ct);
        return Reply(who, plan) with { Finished = finished };
    }, ct);

    /// <summary>Records the end of a step and prepares the next one. Returns the sentence for the conversation.</summary>
    private async Task<string> EndAsync(AiPrincipal who, ActionPlan plan, CancellationToken ct)
    {
        var step = plan.Step;
        var outcome = step.Outcome!;
        step.State = outcome.Ok ? ActionState.Done : ActionState.Failed;
        await audit.SaveAsync(Person(who)!.UserId, outcome.Ok ? ActionAudit.Completed : ActionAudit.Refused, step.Key, step.ActionId);
        if (outcome.Ok)
        {
            plans.Remember(who, step);
            if (plan.Current + 1 < plan.Steps.Count)
            {
                plan.Current++;
                await BuildAsync(who, plan, ct);
            }
        }
        plan.Revision++;
        return outcome.Message;
    }

    /// <summary>Looks every detail up again, with the rights and the records of this moment.</summary>
    private async Task BuildAsync(AiPrincipal who, ActionPlan plan, CancellationToken ct)
    {
        var step = plan.Step;
        var form = new ActionForm(Person(who)!, step.Values, step.Kept, step.Key, clock.GetUtcNow(), step.Question, plan.PagePath);
        await registry.Find(who.Role, step.ActionId)!.FormAsync(form, ct);
        // The words filled what they could. From now on only the person changes a field.
        step.Question = null;
        step.Form = form;
        if (step.State != ActionState.Failed) step.State = form.Ready ? ActionState.Ready : ActionState.Asking;
        if (form.Ready && plans.DoneAt(who, step) is { } at)
            form.Notice(Say($"نفّذت الإجراء نفسه بالتفاصيل نفسها عند {Clock(at)}. أكّد فقط إذا أردت تكراره.", $"You did the same with the same details at {Clock(at)}. Confirm only if you want it again."));
    }

    private static string Clock(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Data.AmmanTime.Zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Everything the card says, to notice a difference between what was shown and what is true now.</summary>
    private static string Look(ActionStep step) => string.Join('\u001f', step.Form!.Fields.Select(f => f.Name + f.Value + f.Shown).Concat(step.Form.Facts.Select(f => f.Label + f.Value)));

    // ---- Answers ------------------------------------------------------------------------------------------------------------------------------------

    private static string Expired => Say("انتهت مدة هذا الطلب ولم يُنفَّذ. اطلبه من جديد.", "This request has expired and was not carried out. Please ask again.");
    private static ActionPerson? Person(AiPrincipal who) => Guid.TryParse(who.UserId, out var user) ? new(who, user, Guid.TryParse(who.SchoolId, out var school) ? school : null) : null;
    private ActionCard Card(AiPrincipal who, ActionPlan plan, string? notice = null, int? progress = null) => ActionCard.From(plan, registry, who.Role, notice, progress);

    private ActionReply Reply(AiPrincipal who, ActionPlan plan, string? notice = null, int? progress = null)
    {
        var missing = plan.Step.Form?.Fields.Where(f => f.Required && f.Shown.Length == 0).Select(f => f.Label).ToList() ?? [];
        var text = plan.Step.State switch
        {
            ActionState.Asking when plan.Step.Form is { Blocked: true } form => form.Problems[^1],
            ActionState.Asking when missing.Count > 0 => Say("أكمل: ", "Please complete: ") + string.Join(Say("، ", ", "), missing) + ".",
            ActionState.Asking => Say("راجع الملاحظات في البطاقة.", "Check the notes on the card."),
            ActionState.Ready => Say("راجع التفاصيل. لن يتغير شيء قبل أن تؤكد.", "Check the details. Nothing changes until you confirm."),
            ActionState.Running => Say("بدأ التنفيذ. يمكنك متابعة عملك، وستظهر النتيجة هنا.", "It has started. You can carry on; the result will appear here."),
            ActionState.Cancelled => Say("أُلغي الطلب.", "Cancelled."),
            _ => plan.Step.Outcome?.Message ?? ""
        };
        return new(text, Card(who, plan, notice, progress), []);
    }

    /// <summary>One request at a time for a plan, in the language the request was made in.</summary>
    private async Task<ActionReply?> WithPlanAsync(AiPrincipal who, string planId, Func<ActionPlan, Task<ActionReply>> work, CancellationToken ct)
    {
        if (plans.Find(planId, who) is not { } plan) return null;
        await plan.Gate.WaitAsync(ct);
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(plan.Language);
            return await work(plan);
        }
        finally { plan.Gate.Release(); }
    }

    /// <summary>The conversation a plan belongs to. Null for a plan that is over or somebody else's.</summary>
    public string? ConversationOf(AiPrincipal who, string planId) => plans.Find(planId, who)?.ConversationId;
}
