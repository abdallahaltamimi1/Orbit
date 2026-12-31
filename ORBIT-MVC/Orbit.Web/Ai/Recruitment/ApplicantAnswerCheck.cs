using System.Text.RegularExpressions;
using Orbit.Web.Ai.Structured;
using Orbit.Web.Documents;
using Orbit.Web.Recruitment;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>A checked link from one requirement to records of the applicant.</summary>
public sealed record ReadMatch(int Requirement, MatchKind Match, IReadOnlyList<Evidence> Evidence, string Reason);
public sealed record ReadStatement(SummaryTopic Topic, string Text, IReadOnlyList<Evidence> Evidence);

/// <summary>What is left of an answer after the check. Every entry names real records.</summary>
public sealed record ApplicantReading(IReadOnlyList<ReadMatch> Matches, IReadOnlyList<ReadStatement> Summary);

/// <summary>
/// The server's check of an answer. It accepts only known numbers, only requirements that were open, and only sentences that say nothing beyond their records.
/// It cannot prove that two different texts mean the same. That is why every match is shown with its records and is marked as a reading by AI.
/// </summary>
public static partial class ApplicantAnswerCheck
{
    /// <summary>A record that answers more open requirements than this says too much to be believed.</summary>
    private const int MostUses = 3;
    private const int LongestText = 240;

    [GeneratedRegex(@"\d+")] private static partial Regex Number();
    [GeneratedRegex(@"[<>{}\[\]%]|https?:|www\.|\b[ER]\d+\b")] private static partial Regex NotProse();
    [GeneratedRegex(@"\b(?:recommend\w*|suggest\w*|hire|hiring|reject\w*|shortlist\w*|accept\w*|score\w*|rank\w*|rating|best|better|stronger|weaker|ideal|perfect|top candidate|unqualified|not qualified|lacks?|lacking|missing|fails?|without any|does not have|no experience|he|she|his|her|him)\b|" +
        @"\b(?:و|ف)?(?:أوصي|نوصي|يوصى|أرشح|نرشح|ترشيح|توظيفه|توظيفها|نقبل|رفض|درجة التقييم|نقاط|ترتيب|الأفضل|أفضل|الأقوى|الأنسب|الأمثل|مثالي|غير مؤهل|غير مؤهلة|يفتقر|تفتقر|ينقصه|ينقصها|لا يملك|لا تملك|لا يمتلك|لا تمتلك|ليس لديه|ليس لديها)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Verdict();

    /// <summary>Claims that are allowed only when a named record makes them too.</summary>
    [GeneratedRegex(@"\b(?:award\w*|prize|won|winner|published|publication\w*|expert\w*|certified|licen[sc]ed?|accredited|years?|decade\w*|extensive|outstanding|excellent|exceptional|distinguished|senior|led|leader\w*|head|manager|trained|founder|international)\b|" +
        @"\b(?:و|ب|ال|وال|بال)?(?:جائزة|جوائز|فاز|منشورات|نشر|خبير|معتمد|معتمدة|مرخص|رخصة|سنة|سنوات|عام|أعوام|عقد|واسعة|متميز|متميزة|ممتاز|ممتازة|استثنائي|قاد|قائد|رئيس|مدير|دولي|دولية)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Claim();

    /// <param name="last">On the last attempt the correct entries are kept and the others left out. Before that one mistake sends the answer back.</param>
    public static (ApplicantReading? Reading, string Problem) Check(string reply, ApplicantRequest request, string? applicantName, bool last)
    {
        if (StructuredAi.Parse<ApplicantAnswer>(reply) is not { Matches: { } matches, Summary: { } summary }) return (null, "the answer must be one JSON object with matches and summary, and nothing else.");
        var problems = new List<string>();
        var read = new List<ReadMatch>();
        foreach (var row in matches.OfType<AnswerMatch>())
        {
            // "Unclear" without a record says nothing, the same as leaving the requirement out. It is dropped, because asking again would cost a request for nothing.
            if (row is { Match: MatchKind.Unclear, Evidence: null or { Count: 0 } }) continue;
            var problem = Problem(row, request, applicantName);
            if (problem is null && read.Any(known => "R" + known.Requirement == row.Requirement)) problem = "a requirement appears twice.";
            if (problem is null) read.Add(new(request.Open[row.Requirement!].Requirement.Number, Careful(row, request), Records(row.Evidence!, request), row.Reason!.Trim()));
            else problems.Add(problem);
        }
        var told = new List<ReadStatement>();
        foreach (var row in summary.OfType<AnswerStatement>())
        {
            var problem = row.Topic is null ? "a statement has no topic." : Unknown(row.Evidence, request) ?? TextProblem(row.Text, Sent(row.Evidence!, request), request.Language, applicantName);
            if (problem is null && (row.Topic == SummaryTopic.Contributions) != Records(row.Evidence!, request).All(item => item.Kind == EvidenceKind.Activity)) problem = "Contributions is for records of kind Activity, and only for them.";
            if (problem is null && told.Count(known => known.Topic == row.Topic) == 2) problem = "a topic has more than two statements.";
            if (problem is null) told.Add(new(row.Topic!.Value, row.Text!.Trim(), Records(row.Evidence!, request)));
            else problems.Add(problem);
        }
        if (Overused(read) is { Count: > 0 } overused)
        {
            problems.Add("one record is used for too many requirements.");
            read.RemoveAll(row => row.Evidence.Any(overused.Contains));
        }
        if (problems.Count > 0 && !last) return (null, string.Join(' ', problems.Distinct().Take(4)));
        // Mistakes in everything are not a reading. "Nothing found" without a mistake is one.
        return problems.Count > 0 && read.Count + told.Count == 0 ? (null, problems[0]) : (new(read, told), "");
    }

    /// <summary>A published lesson shows what somebody works on. Alone it does not document a qualification, whatever the model says.</summary>
    private static MatchKind Careful(AnswerMatch row, ApplicantRequest request) =>
        row.Match == MatchKind.Equivalent && Records(row.Evidence!, request).All(item => item.Kind == EvidenceKind.Activity) ? MatchKind.Partly : row.Match!.Value;

    private static List<string> Sent(List<string> ids, ApplicantRequest request) => [.. ids.Select(id => Said(request.Records[id], request.Sent[id]))];

    /// <summary>What a record says. A lesson on the list is published by definition, so a sentence may use this word about it.</summary>
    internal static string Said(Evidence item, string sent) => item.Kind == EvidenceKind.Activity ? sent + " published نشر" : sent;

    private static List<Evidence> Records(List<string> ids, ApplicantRequest request) => [.. ids.Distinct().Select(id => request.Records[id])];

    private static string? Unknown(List<string>? ids, ApplicantRequest request) =>
        ids is not { Count: > 0 } ? "an entry names no record." : ids.Any(id => id is null || !request.Records.ContainsKey(id)) ? "an entry names a record that does not exist." : null;

    private static string? Problem(AnswerMatch row, ApplicantRequest request, string? applicantName)
    {
        if (row.Match is null || row.Requirement is null || !request.Open.TryGetValue(row.Requirement, out var finding)) return "a match names a requirement that is not open.";
        if (Unknown(row.Evidence, request) is { } unknown) return unknown;
        // The level of a degree was calculated. A model may only read the field, so one of the records with the right level must be named.
        if (finding.Reason == "DegreeLevelOnly" && !Records(row.Evidence!, request).Any(finding.Evidence.Contains)) return "a degree needs a record of a degree with the required level.";
        return TextProblem(row.Reason, Sent(row.Evidence!, request), request.Language, applicantName);
    }

    /// <summary>Why a sentence may not be shown, or null.</summary>
    /// <param name="sources">The texts that the sentence may rely on, as the model read them.</param>
    internal static string? TextProblem(string? text, IReadOnlyList<string> sources, string language, string? applicantName)
    {
        text = text?.Trim() ?? "";
        if (text.Length is < 8 or > LongestText || text.Contains('\n') || NotProse().IsMatch(text)) return "a text must be one plain sentence.";
        if (language == "ar" ? !text.Any(letter => letter is >= '\u0621' and <= '\u064A') : !text.Any(char.IsAsciiLetter)) return "a text is in the wrong language.";
        if (Verdict().IsMatch(text)) return "a text judges the applicant or says that something is missing.";
        if (ApplicantPrivacy.IsPersonal(text) || CvParser.WithoutPersonalDetails(text, applicantName) != text) return "a text speaks about the person.";

        var records = string.Join(' ', sources);
        var words = CvParser.PlainWords(records).ToHashSet();
        if (Number().Matches(text).Any(number => !records.Contains(number.Value))) return "a text has a number that its records do not have.";
        if (CvParser.DegreesIn(text).Except(sources.SelectMany(CvParser.DegreesIn)).Any()) return "a text names a degree that its records do not have.";
        if (Claim().Matches(text).Any(claim => !CvParser.PlainWords(claim.Value).All(words.Contains))) return "a text claims more than its records say.";
        return null;
    }

    private static HashSet<Evidence> Overused(List<ReadMatch> matches) =>
        [.. matches.Where(row => row.Match != MatchKind.Unclear).SelectMany(row => row.Evidence).GroupBy(item => item).Where(uses => uses.Count() > MostUses).Select(uses => uses.Key)];
}
