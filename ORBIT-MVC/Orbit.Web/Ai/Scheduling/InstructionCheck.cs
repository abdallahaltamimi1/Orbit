using Orbit.Ai.Text;
using Orbit.Web.Ai.Structured;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Ai.Scheduling;

public sealed record RefusedPart(string Source, string Reason);

/// <summary>An instruction as rules that ORBIT can apply. They are shown to the manager first and are stored only when the manager accepts them.</summary>
public sealed record InstructionReading(IReadOnlyList<PlanRule> Rules, IReadOnlyList<RefusedPart> Unsupported, IReadOnlyList<string> Questions);

/// <summary>
/// The server's check of an answer. Every label must be one that was sent, every rule must pass the same check as a rule from the page, and every rule must quote
/// the words of the manager that it comes from, so the model cannot add one of its own. A quote that is not exact is only accepted when <see cref="IsProven"/> shows without the model that
/// the sentence itself says the same; the words of the manager are kept then, not the quote.
/// </summary>
public static class InstructionCheck
{
    private const int LongestSentence = 240;

    public static (InstructionReading? Value, string Problem) Check(string reply, InstructionRequest request, bool last)
    {
        if (StructuredAi.Parse<InstructionAnswer>(reply) is not { Rules: { } answered, Unsupported: { } refused, Questions: { } asked } given) return (null, "the reply is not the JSON object that was described.");
        if (answered.Count > InstructionRequest.MostRules || answered.Count + refused.Count + asked.Count == 0) return (null, "give at least one rule, unsupported part or question, and at most 12 rules.");
        List<PlanRule> rules = [];
        var proven = new Lazy<bool>(() => IsProven(given, request));
        List<RefusedPart> unsupported = [];
        foreach (var part in refused.Where(part => !string.IsNullOrWhiteSpace(part.Reason)))
            unsupported.Add(new(Shown(part.Source), Shown(part.Reason)));

        foreach (var answer in answered)
        {
            var (rule, problem) = Read(IsQuote(answer, request) || !proven.Value ? answer : answer with { Source = request.Named.Text }, request);
            if (rule is not null)
            {
                // The same rule twice, for example from "every day" written out.
                if (!rules.Any(known => known with { Id = default, Note = null } == rule with { Id = default, Note = null })) rules.Add(rule);
                continue;
            }
            if (!last) return (null, $"rule \"{answer.Source}\": {problem}");
            // After the second attempt the correct rules are kept, and the manager is told which part was left out.
            unsupported.Add(new(Shown(answer.Source), ServerText.Say("لم نتمكن من تحويل هذا الجزء إلى قاعدة واضحة. أضفه يدويًا من قائمة القواعد.", "This part could not be turned into a clear rule. Add it by hand from the list of rules.")));
        }
        return (new(rules, unsupported, [.. asked.Where(q => !string.IsNullOrWhiteSpace(q)).Take(3).Select(Shown)]), "");

        string Shown(string? text)
        {
            var clean = request.Restore((text ?? "").ReplaceLineEndings(" ").Trim());
            return clean.Length > LongestSentence ? clean[..LongestSentence] + "…" : clean;
        }
    }

    private static bool IsQuote(AnswerRule answer, InstructionRequest request) => !string.IsNullOrWhiteSpace(answer.Source) && Flat(request.Named.Text).Contains(Flat(answer.Source));

    /// <summary>
    /// Whether an answer with an inexact quote says what the manager wrote. Models correct dialect while they copy: "ما بقدر" came back as "ما يقدر". All of this must hold:
    /// the answer holds nothing but unavailable times of teachers; every quote stands in the sentence word for word, where a changed word must say the same (<see cref="StatedTimes.SaySame"/>)
    /// and none is missing or new; the quote and those words give the same times, and the times of its rule are among them; and the days and periods of all rules together are exactly the ones that ORBIT reads in the sentence itself.
    /// </summary>
    private static bool IsProven(InstructionAnswer answer, InstructionRequest request)
    {
        if (answer is not { Rules: { Count: > 0 } rules, Unsupported.Count: 0, Questions.Count: 0 }) return false;
        List<PlanRule> read = [];
        foreach (var rule in rules)
        {
            if (rule is not { Kind: RuleKind.Avoid, Target: TargetKind.Teacher, Required: true, Second: null, SecondId: null, Count: null }) return false;
            if (Read(rule with { Source = request.Named.Text }, request).Rule is not { } plan || !IsQuote(rule, request) && !SaysSame(rule, plan, request)) return false;
            read.Add(plan);
        }
        return AvailabilityCheck.Check(request.Written, new(read, [], []), request.Facts).Questions.Count == 0;
    }

    private static bool SaysSame(AnswerRule rule, PlanRule plan, InstructionRequest request)
    {
        var (sent, week) = (request.Named.Text, request.Facts.Week);
        var (written, quoted) = (StatedTimes.PlacesOf(sent), StatedTimes.WordsOf(rule.Source ?? ""));
        // The quote must be about this teacher and nobody else.
        if (quoted.Where(word => word[0] == '[').Distinct().ToList() is not [var label] || label.Trim('[', ']') != rule.Id?.Trim('[', ']')) return false;
        if (StatedTimes.Read(rule.Source!, week).Closed is not { } closed || WeekGrid.List(week.Open).Any(slot => !plan.Allows(slot) && !WeekGrid.Has(closed, slot))) return false;
        for (var from = 0; from + quoted.Count <= written.Count; from++)
        {
            var at = 0;
            while (at < quoted.Count && StatedTimes.SaySame(written[from + at].Value, quoted[at])) at++;
            // The words are read where they stand, so that a dash between two days counts.
            if (at == quoted.Count && StatedTimes.Read(sent[written[from].Index..(written[from + at - 1].Index + written[from + at - 1].Length)], week).Closed == closed) return true;
        }
        return false;
    }

    private static (PlanRule? Rule, string Problem) Read(AnswerRule answer, InstructionRequest request)
    {
        if (!IsQuote(answer, request)) return (null, "source must be words copied from the instruction.");
        if (!Find(answer.Target, answer.Id, out var target)) return (null, "id is not a label of this target.");
        Guid? second = null;
        if (answer.Second is { } kind ? !Find(kind, answer.SecondId, out second) : answer.SecondId is not null) return (null, "secondId is not a label of second.");
        var days = 0;
        foreach (var name in answer.Days ?? [])
        {
            if (InstructionRequest.DayOf(name) is not (>= 0 and var day)) return (null, "a day is not a school day.");
            days |= 1 << day;
        }
        var periods = 0;
        foreach (var period in answer.Periods ?? [])
        {
            if (period is < 1 or > WeekGrid.Periods) return (null, "a period is not between 1 and 7.");
            periods |= 1 << period - 1;
        }
        // All days or all periods named one by one mean the same as none.
        if (days == 31 && periods != 0) days = 0;
        if (periods == 127 && days != 0) periods = 0;
        var rule = new PlanRule(Guid.NewGuid(), answer.Kind, answer.Required && !PlanRules.IsAlwaysWish(answer.Kind), answer.Target, target, answer.Second, second, days, periods, answer.Count,
            request.Restore(answer.Source.Trim()));
        return PlanRules.Problem(rule, request.Facts) is { } problem ? (null, problem) : (rule, "");

        bool Find(TargetKind wanted, string? label, out Guid? id)
        {
            id = null;
            if (wanted is TargetKind.AllTeachers or TargetKind.AllSubjects) return label is null or "";
            if (label is null || !request.Labels.TryGetValue(label.Trim('[', ']'), out var found)) return false;
            id = found.Id;
            return found.Kind == wanted || wanted == TargetKind.SubjectTeachers && found.Kind == TargetKind.Subject;
        }
    }

    private static string Flat(string text) => string.Join(' ', ArabicText.Normalize(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.', '،', ',');
}
