using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// The last check of a sentence a model wrote. The numbers in it are already the numbers of the server. This class looks at what the sentence says around them:
/// <code>
/// "No figures are given for ..."     ->  only true when the server itself found no data for exactly that
/// "No assignment was handed in"      ->  needs a figure that is zero
/// "All sections handed in ..."       ->  needs a rate of 100%
/// "{{E1}} published {{E1}} ..."      ->  one figure cannot be a name and a number at once
/// "{{E2}} students" for submissions  ->  a number keeps the thing it counts
/// </code>
/// A model outside ORBIT does not see everything, so it may never conclude that something does not exist because it was not shown.
/// </summary>
internal static partial class SmartClaims
{
    private const string Things = "students?|teachers?|learners?|sections?|classes|class|grades?|subjects?|assignments?|submissions?|schools?|accounts?|payments?|subscriptions?|requests?|activity|activities|evaluations?|comments?";

    [GeneratedRegex(@"\bno (?:data|figures?|information|records?|numbers?|evidence|details)\b|\bnot (?:available|given|provided|recorded|known|shown|included|specified|listed)\b|\bunavailable\b|\bunknown\b|\bcannot be (?:determined|calculated|stated|identified|known|assessed)\b|\bmissing (?:data|figures?|information)\b|\bdata (?:is|are) missing\b|\binsufficient\b|\bnot enough\b" +
        "|لا (?:توجد|يوجد|تتوفر|يتوفر) (?:بيانات|ارقام|معلومات|ادله|سجلات)|غير (?:متوفر|متاح|معروف|مسجل|كاف)|لا يمكن (?:تحديد|حساب|معرفه|تقييم)|لم (?:تذكر|تسجل|يذكر|يسجل)|بيانات (?:ناقصه|مفقوده)", RegexOptions.IgnoreCase)]
    private static partial Regex Absent();

    [GeneratedRegex(@"\bno (?:" + Things + @")\b|\bnone\b|\bnobody\b|\bno one\b|\bwithout any\b|لم (?:يسلم|يصل|تصل|ينشر|يسجل|ينشط) (?:اي|احد)|لا (?:يوجد|توجد) اي|لا احد", RegexOptions.IgnoreCase)]
    private static partial Regex Zero();

    [GeneratedRegex(@"\b(?:all|every) (?:the |of the )?(?:" + Things + @") (?:have|has|had|submitted|handed|received|were|was|are|is|published|arrived)\b|(?:سلم|سلمت|اكمل|اكملت|نشر|نشط|وصلت) (?:جميع|كل) ", RegexOptions.IgnoreCase)]
    private static partial Regex Everyone();

    [GeneratedRegex(@"\{\{\s*(E\d{1,3})\s*\}\}")] private static partial Regex Value();

    /// <summary>What a number can count, in both languages. The words of one line mean the same thing.</summary>
    private static readonly HashSet<string>[] Counted = [.. new[]
    {
        "student students learner learners طالب طالبه طلاب طلبه", "teacher teachers معلم معلمين معلمون معلمه معلمات", "section sections class classes شعبه شعب", "assignment assignments واجب واجبات", "school schools مدرسه مدارس",
        "account accounts حساب حسابات", "submission submissions تسليم تسليمات", "comment comments تعليق تعليقات", "subject subjects ماده مواد"
    }.Select(line => line.Split(' ').Select(ArabicText.Normalize).ToHashSet())];

    /// <param name="missing">The figures the server could not calculate. Null when that is not known; then a claim about missing data is not judged.</param>
    /// <returns>The reason why the sentence is refused, or null.</returns>
    public static string? Problem(string text, IReadOnlyDictionary<string, EvidenceItem> known, IReadOnlyList<MissingFigure>? missing)
    {
        var normal = ArabicText.Normalize(Value().Replace(text, " # "));
        var cited = EvidenceText.Ids(text).Where(known.ContainsKey).Select(id => known[id]).ToList();
        if (missing is not null && Absent().IsMatch(normal) && !missing.Any(m => Names(normal, m.ModelLabel)))
            return "It says that data does not exist. You do not see everything, and ORBIT itself says what is missing. Leave this sentence out.";
        if (Zero().IsMatch(normal) && cited.All(e => e.Number != 0)) return "It says that there is none, and no figure in it is zero. Leave this sentence out.";
        if (Everyone().IsMatch(normal) && cited.All(e => e.Number != 100)) return "It says something about all of them, and no figure in it shows that. Write what the figure says.";

        var values = Value().Matches(text).ToList();
        if (values.GroupBy(m => m.Groups[1].Value).FirstOrDefault(g => g.Count() > 1) is { } twice) return $"{{{{{twice.Key}}}}} stands twice in one sentence. A figure is no name; a name is {{{{{twice.Key}.name}}}}.";
        foreach (var match in values)
        {
            // "12.5%" of the students is a share and counts nothing. The number of everybody in the scope is checked on its own.
            if (!known.TryGetValue(match.Groups[1].Value, out var item) || item.Number is null || item.Value.Contains('%')) continue;
            var after = QuestionPrivacy.Words(text[(match.Index + match.Length)..].Split('{')[0]).Take(2).ToList();
            var label = QuestionPrivacy.Words(item.ModelLabel).SelectMany(Forms).ToHashSet();
            // "{{E3}} published assignments": the first of the two next words that names a thing decides.
            if (after.Select(word => Counted.FirstOrDefault(kind => Forms(word).Any(kind.Contains))).FirstOrDefault(kind => kind is not null) is { } thing && Counted.Any(kind => kind.Overlaps(label)) && !thing.Overlaps(label))
                return $"{{{{{item.Id}}}}} is '{item.ModelLabel}'. It does not count what the sentence says.";
        }
        return null;
    }

    /// <summary>Whether the sentence is about this figure: at least half of the longer words of its name stand in it.</summary>
    private static bool Names(string sentence, string label)
    {
        var words = QuestionPrivacy.Words(label).Where(w => w.Length > 3).ToList();
        return words.Count > 0 && words.Count(w => sentence.Contains(w, StringComparison.OrdinalIgnoreCase)) * 2 >= words.Count;
    }

    /// <summary>The word, and the word without a joined "the" or "and the".</summary>
    private static IEnumerable<string> Forms(string word) => new[] { "وال", "ال", "و" }.Where(j => word.StartsWith(j, StringComparison.Ordinal) && word.Length - j.Length > 2).Select(j => word[j.Length..]).Prepend(word);
}
