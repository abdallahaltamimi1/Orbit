using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Web.Ai.Records;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Finds out from the records of ORBIT whether a question names somebody, or a school, whose data this person may not see. <see cref="OutOfReach"/> knows the words for other people
/// ("my classmate"); this knows their names. It never looks at what the model replied: a model that takes "Sara's attendance" for "my attendance" must not decide whose data is shown.
/// The names found here are used for the decision only. The answer is the same refusal for all of them and says nothing about anybody.
/// </summary>
public sealed partial class WhoseData(RecordScopes scopes)
{
    /// <param name="Names">The full names that led to the refusal. An answer whose rows hold one of them comes from data that this person may see.</param>
    public sealed record Named(OutOfReach.Limit Limit, IReadOnlyList<string> Names);

    private sealed record Person(Guid Id, Guid? UserId, string Name, bool Teaches);
    private const int MostWords = 8, ShortestName = 3;

    // Shared between schools or people on purpose, so a name in such a question limits the search and asks for nobody's private data.
    private static readonly HashSet<string> Open = ["teacher.open_vacancies", "teacher.job_applications", "school.applicants", "school.vacancies", "student.book_exchange"];

    // The asker's own timetable, classes and plans: somebody else in the question makes them the wrong ones, also when one of the own pupils has the same name.
    private static readonly HashSet<string> OwnWork = ["teacher.schedule", "teacher.classes", "teacher.lesson_plans"];

    /// <summary>What the names in the question say about whose data is asked for, or null when they say nothing against it.</summary>
    /// <param name="entry">The entry that would answer. It only tells which data is open to more people.</param>
    public async Task<Named?> FindAsync(AiPrincipal who, string question, ChatWords words, string? entry, CancellationToken ct)
    {
        if (entry is not null && Open.Contains(entry) || !Guid.TryParse(who.UserId, out var userId)) return null;
        Guid? own = Guid.TryParse(who.SchoolId, out var id) ? id : null;
        var hidden = Hidden(question);
        if (who.Role != AiRole.PlatformAdmin && await OtherSchoolAsync(who, question, words, hidden, ct) is { } school) return school;
        if (who.Role == AiRole.Teacher && own is not null && await OtherClassAsync(new(who, userId, own, "en", DateTime.UtcNow), words, ct)) return new(OutOfReach.OtherTeachersData(OutOfReach.AsksForOwn(who.Role, words)), []);
        if (hidden.Count == 0) return null;
        switch (who.Role)
        {
            case AiRole.Student when own is { } mine:
            {
                var named = await PeopleAsync(mine, hidden, words, ct);
                // A teacher's name belongs into many questions about the own lessons.
                if (named.Any(p => p.UserId == userId) || !named.Any(p => !p.Teaches)) return null;
                return new(OutOfReach.Others(OutOfReach.AsksForOwn(who.Role, words)), named.Where(p => !p.Teaches).Select(p => p.Name).ToList());
            }
            case AiRole.Teacher when own is { } mine:
            {
                var named = await PeopleAsync(mine, hidden, words, ct);
                if (named.Count == 0 || named.Any(p => p.UserId == userId)) return null;
                if (entry is not null && OwnWork.Contains(entry) && named.Any(p => p.Teaches) && !OutOfReach.AsksForOwn(who.Role, words)) return new(OutOfReach.OtherTeachersData(false), named.Where(p => p.Teaches).Select(p => p.Name).ToList());
                var context = new RecordContext(who, userId, own, "en", DateTime.UtcNow);
                var sections = (await scopes.TeacherAsync(context, ct)).Select(a => a.SectionId).Distinct().ToList();
                var taught = (await scopes.PlacedStudentsAsync(mine, sections, context.UtcNow, ct)).Select(s => s.StudentId).ToHashSet();
                return named.Any(p => !p.Teaches && taught.Contains(p.Id)) ? null : new(OutOfReach.OtherTeachersData(OutOfReach.AsksForOwn(who.Role, words)), named.Select(p => p.Name).ToList());
            }
            // The records of a pupil stay inside the school, and the platform sees accounts only.
            case AiRole.PlatformAdmin when OutOfReach.IsAcademic(words):
            {
                var named = await PeopleAsync(null, hidden, words, ct);
                return named.Count == 0 ? null : new(OutOfReach.AcademicRecords, []);
            }
            default: return null;
        }
    }

    /// <summary>The question names classes, and the teacher teaches none of them. When one of them is taught, the comparison names the others itself.</summary>
    private async Task<bool> OtherClassAsync(RecordContext context, ChatWords words, CancellationToken ct)
    {
        var asked = ClassNames.In(words.Text).Select(c => (c.Level, c.Letter)).ToHashSet();
        if (asked.Count == 0) return false;
        var taught = (await scopes.TeacherAsync(context, ct)).SelectMany(a => ClassNames.In(ChatWords.Clean($"{a.Grade} {a.Section}"))).Select(c => (c.Level, c.Letter)).ToHashSet();
        return taught.Count > 0 && !taught.Overlaps(asked);
    }

    /// <summary>The refusal for a question about another school, for answers that come from the documents of the own one.</summary>
    public async Task<OutOfReach.Limit?> OfOtherSchoolAsync(AiPrincipal who, string question, ChatWords words, CancellationToken ct) =>
        AssistantIntents.HasSchoolRole(who) && await OtherSchoolAsync(who, question, words, Hidden(question), ct) is { } named ? named.Limit : null;

    // ---- People ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The words that the mask hides, because only they can be a name. "وبسمة" is also tried as "بسمة".</summary>
    private static HashSet<string> Hidden(string question)
    {
        var mask = Actions.ActionReader.Mask();
        var hidden = new HashSet<string>();
        foreach (Match label in Labels().Matches(Actions.ActionReader.Hide(mask, question)))
            foreach (var word in ChatWords.Clean(mask.Reveal(label.Value)).Split(' '))
                hidden.UnionWith(Forms(word).Where(w => w.Length >= ShortestName && w.All(char.IsLetter)));
        return hidden;
    }

    private static IEnumerable<string> Forms(string word)
    {
        yield return word;
        if (word.Length > ShortestName && word[0] is 'و' or 'ب' or 'ل' or 'ف' or 'ع') yield return word[1..];
        if (word.Length > ShortestName + 1 && word[0] is 'و' && word[1] is 'ب' or 'ل') yield return word[2..];
        if (word.Length > ShortestName && word[^1] == 's' && word[0] is >= 'a' and <= 'z') yield return word[..^1];   // "Sara's"
    }

    /// <summary>
    /// The people of a school, or of the platform, whom the question names: by two names in a row, or by the first or the last name alone. When somebody fits with two names, those who only
    /// share one of them are not meant.
    /// </summary>
    private async Task<IReadOnlyList<Person>> PeopleAsync(Guid? school, HashSet<string> hidden, ChatWords words, CancellationToken ct)
    {
        var patterns = JsonSerializer.Serialize(hidden.Take(MostWords * 2).Select(w => "%" + string.Concat(w.Select(Spellings)) + "%"));
        var found = await scopes.Db.Database.SqlQuery<Person>($"""
            SELECT s.Id, s.UserId, s.FullName AS Name, CAST(0 AS bit) AS Teaches FROM dbo.Students s
            WHERE ({school} IS NULL OR EXISTS (SELECT 1 FROM dbo.SchoolStudents m WHERE m.StudentId = s.Id AND m.SchoolId = {school}))
              AND EXISTS (SELECT 1 FROM OPENJSON({patterns}) p WHERE s.FullName LIKE p.[value])
            UNION ALL
            SELECT t.Id, t.UserId, t.FullName AS Name, CAST(1 AS bit) AS Teaches FROM dbo.Teachers t
            WHERE ({school} IS NULL OR EXISTS (SELECT 1 FROM dbo.SchoolTeachers m WHERE m.TeacherId = t.Id AND m.SchoolId = {school}))
              AND EXISTS (SELECT 1 FROM OPENJSON({patterns}) p WHERE t.FullName LIKE p.[value])
            """).ToListAsync(ct);
        var asked = words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Forms(w).ToHashSet()).ToList();
        int Fits(Person person)
        {
            var name = ChatWords.Clean(person.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Any(char.IsLetter)).ToList();
            if (name.Count == 0) return 0;
            var pairs = name.Zip(name.Skip(1)).Append((name[0], name[^1])).Where(p => p.Item1 != p.Item2);
            if (pairs.Any(p => (hidden.Contains(p.Item1) || hidden.Contains(p.Item2)) && Enumerable.Range(0, Math.Max(asked.Count - 1, 0)).Any(i => asked[i].Contains(p.Item1) && asked[i + 1].Contains(p.Item2)))) return 2;
            return hidden.Contains(name[0]) || hidden.Contains(name[^1]) ? 1 : 0;
        }
        var fitting = found.Select(p => (Person: p, Fit: Fits(p))).Where(x => x.Fit > 0).ToList();
        return fitting.Where(x => x.Fit == fitting.Max(f => f.Fit)).Select(x => x.Person).ToList();
    }

    /// <summary>The question has one spelling for each letter, and the stored names have all of them.</summary>
    private static string Spellings(char letter) => letter switch { 'ا' => "[اأإآ]", 'ه' => "[هة]", 'ي' => "[يىئ]", 'و' => "[وؤ]", _ => letter.ToString() };

    // ---- Schools ---------------------------------------------------------------------------------------------------------------------------------------

    private static readonly HashSet<string> Kinds = ChatWords.Clean("مدرسة المدرسة مدارس أكاديمية الأكاديمية كلية الخاصة الثانوية الأساسية الدولية النموذجية school schools academy college private international the").Split(' ').ToHashSet();
    /// <summary>"High school" and "summer school" name no school.</summary>
    private static readonly HashSet<string> NoName = ["high", "middle", "primary", "secondary", "elementary", "summer", "evening", "sunday", "public", "private", "old", "new", "our", "my", "own"];

    private async Task<Named?> OtherSchoolAsync(AiPrincipal who, string question, ChatWords words, HashSet<string> hidden, CancellationToken ct)
    {
        if (OutOfReach.IsAboutMoving(words)) return null;
        var schools = await scopes.Db.Set<School>().AsNoTracking().Select(s => new { s.Id, s.Name }).ToListAsync(ct);
        Guid? own = Guid.TryParse(who.SchoolId, out var id) ? id : null;
        var rest = " " + words.Text + " ";
        string? other = null;
        var ownWords = new HashSet<string>();
        foreach (var (school, name, core) in schools.Select(s => (s, Name: ChatWords.Clean(s.Name), Core: string.Join(' ', ChatWords.Clean(s.Name).Split(' ').Where(w => !Kinds.Contains(w)))))
            .Where(x => x.Name.Length > 0).OrderByDescending(x => x.Core.Length).ThenByDescending(x => x.s.Id == own))
        {
            if (school.Id == own) ownWords = core.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            // A school called "Compare School" or "School A" is only meant when its whole name stands there as it is written.
            var plain = core.Length == 0 || core.Split(' ').All(w => w.Length < ShortestName || !hidden.Contains(w));
            var at = plain ? Regex.IsMatch(question, @"(?<![\p{L}\d])[وبلف]{0,2}" + Regex.Escape(school.Name.Trim()) + @"(?![\p{L}\d])") ? Behind(rest, name) : null : Behind(rest, core);
            if (at is null) continue;
            rest = rest.Remove(at.Index, at.Length).Insert(at.Index, " | ");
            if (school.Id != own) other ??= school.Name;
        }
        if (other is null && who.Role == AiRole.SchoolAdmin && own is { } mine)
        {
            // A school that ORBIT does not know is another school all the same: "مدرسة" or "academy" next to a word that nobody knows and that is no person of the own school.
            var called = BehindSchool().Matches(rest).Select(m => m.Groups["name"].Value).Where(w => Forms(w).Any(hidden.Contains))
                .Concat(BeforeSchool().Matches(question).Select(m => ChatWords.Clean(m.Groups["name"].Value)).Where(w => !Kinds.Contains(w) && !NoName.Contains(w) && rest.Contains(" " + w + " ", StringComparison.Ordinal)))
                // "Are we better than Riverside": a school is compared with a school.
                .Concat(OutOfReach.AsksForOwn(who.Role, words) ? Compared().Matches(question).Select(m => ChatWords.Clean(m.Groups["name"].Value)).Where(w => Forms(w).Any(hidden.Contains)) : [])
                .FirstOrDefault(w => !Forms(w).Any(ownWords.Contains));
            if (called is not null && (await PeopleAsync(mine, Forms(called).ToHashSet(), words, ct)).Count == 0) other = called;
        }
        return other is null ? null : new(OutOfReach.OtherSchoolsData(who.Role, OutOfReach.AsksForOwn(who.Role, words)), [other]);
    }

    private static Match? Behind(string text, string name) => Regex.Match(text, @"(?<= )(و|ف)?(ب|ل)?" + Regex.Escape(name) + "s?(?= )") is { Success: true } found ? found : null;

    [GeneratedRegex(@"\b(than|against|versus|vs|compared (to|with)) (the )?(?<name>[A-Z]\w{2,})")] private static partial Regex Compared();
    [GeneratedRegex(@"\[N\d+\]")] private static partial Regex Labels();
    // "المدرسة دانا" is a teacher: with the article the word is a title, and the name of a school never follows it.
    [GeneratedRegex(@"(?<= )(و|ف)?(ب|ل|ع)?(مدرسه|مدارس|اكاديميه|كليه) (?<name>\p{L}{2,})")] private static partial Regex BehindSchool();
    // A capital letter behind a small word is no beginning of a sentence, so an ordinary word is a name there: "the pupils of Compare School".
    [GeneratedRegex(@"(?<=\p{Ll}\w*,? )(?<name>[A-Z]\w+) (School|Academy|College)\b")] private static partial Regex BeforeSchool();
}
