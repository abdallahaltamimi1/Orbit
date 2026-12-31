using System.Text.RegularExpressions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Ai.StudentLearning.General;

namespace Orbit.Web.Ai.StudentLearning.Validation;

/// <summary>
/// The proof, saved with a lesson, that its topic was found in the curriculum. No text is written for a lesson without it.
/// </summary>
/// <param name="Rules">The version of the rules that accepted the topic (<see cref="CurriculumGate.Rules"/>). A lesson accepted by other rules, or by none, is checked again.</param>
/// <param name="Text">The student's own title that was checked.</param>
/// <param name="Sources">The approved sources that teach the concept. Empty when the title is an official name of the curriculum itself.</param>
public sealed record TopicCheck(int Rules, string Text, string? ConceptAr, string? ConceptEn, List<LearningSourceStamp> Sources)
{
    public string? Concept(string language) => language == "ar" ? ConceptAr ?? ConceptEn : ConceptEn ?? ConceptAr;
}

/// <summary>What the page offers instead of a refused text: topics that the curriculum does have, and the grade that teaches the one asked for.</summary>
public sealed record TopicGuidance(string Status, IReadOnlyList<string> Topics, string? Grade = null);

/// <param name="Status">"Ok", one of the four reasons of <see cref="CurriculumGate"/>, or why the text could not be read at all (the codes of the engine).</param>
public sealed record TopicDecision(string Status, TopicCheck? Check = null, TopicGuidance? Guidance = null, AnswerStatus Answer = AnswerStatus.Grounded, string? Model = null, TimeSpan Elapsed = default);

/// <summary>Where a lesson belongs. The names are the readable ones, for the model.</summary>
public sealed record CurriculumPlace(Guid EditionId, string GradeCode, string SubjectCode);

/// <summary>
/// Decides whether a student's words may become a lesson. It answers two questions separately, because neither can be answered by one of the two sides alone:
///  1. What does the student mean? A model reads the words. It sees no passage, and its answer is only a proposal.
///  2. Does the curriculum teach that? ORBIT looks for the concept in the approved sources and the official lesson names. The model has no say in this.
/// The first answer can be wrong in both directions. A concept that is read into a thing is refused by <see cref="NamesOnlyAThing"/>, and an idea of the curriculum that
/// is called unclear ("energy") is accepted by its own name: a short title is what every lesson of a textbook has.
/// Whatever cannot be read, is ambiguous or is not found is refused. The nearest topic is offered as a choice and never used in its place.
/// </summary>
public sealed partial class CurriculumGate(AiCurriculumService curriculum, IKnowledgeStore sources, IEmbeddingProvider embeddings, RagService engine, StudentGeneralWriter general, SchoolMaterialSources materials)
{
    /// <summary>Raise this when the rules become stricter: every saved lesson is then checked again before its next text.</summary>
    public const int Rules = 3;
    public const string Unclear = StudentGeneralWriter.TopicUnclear, Misspelled = "TopicMisspelled", Unrelated = "TopicUnrelated", NotCovered = "TopicNotCovered";

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();

    /// <summary>Checks the title of a lesson, or a new idea the student wants to move to.</summary>
    public async Task<TopicDecision> TopicAsync(AiPrincipal who, CurriculumPlace place, string text, string language, CancellationToken ct)
    {
        var content = await ContentAsync(who, place, ct);
        // An official name needs no interpretation.
        if (content.Official(text) is { } official) return new("Ok", new(Rules, text, official.Ar, official.En, []));
        var reading = await ReadAsync(who, content, text, null, ct);
        if (reading.Status != AnswerStatus.Grounded) return Failed(reading);
        // The model's topics are offered only when the curriculum really has them.
        var concept = reading.Concept.SelectMany(x => x.All).ToList();
        var found = await content.Evidence.FindAsync([concept, [Things(text)], .. reading.Related.Select(x => x.All.ToList()), .. reading.Concept.Select(x => x.All.ToList())], embeddings, ct);
        var inCurriculum = reading.Concept.Select(x => x.All.Select(content.Official).FirstOrDefault(y => y is not null)).FirstOrDefault(x => x is not null);
        var stamps = found[0] ?? (inCurriculum is null ? null : []);
        bool Certain(TopicName x) => x.All.Any(name => content.Official(name) is not null) || content.Evidence.Certain(x);
        var topics = reading.Related.Where((x, i) => found[i + 2] is not null || x.All.Any(name => content.Official(name) is not null)).ToList();

        // The curriculum decides about the bare name of an idea, not the verdict of the model: "energy" is a topic also when a model calls it unclear.
        var own = reading.Concept.Select((x, i) => (Name: x, At: i)).FirstOrDefault(x => x.Name.All.Any(name => SameWords(name, text)));
        // Of the two names of a concept, the one that was found is used and shown.
        var proven = reading.Concept.Where((x, i) => found[reading.Related.Count + 2 + i] is not null).FirstOrDefault() ?? reading.Concept.FirstOrDefault();
        var introduced = IsName(text) && content.Evidence.Introduces(text);
        if (introduced || IsName(text) && reading.Kind == TopicKind.Idea)
        {
            // A term the book introduces is taught by definition; for the others the evidence is searched like for any concept.
            var taught = found[1] ?? (own.Name is null ? null : found[reading.Related.Count + 2 + own.At]);
            if (taught is not null)
            {
                var name = own.Name ?? (reading.Verdict == TopicVerdict.Topic && stamps is not null ? proven! : ArabicText.ContainsArabic(text) ? new TopicName(text.Trim(), null) : new TopicName(null, text.Trim()));
                return new("Ok", new(Rules, text, name.Ar, name.En, taught), Model: reading.Model, Elapsed: reading.Elapsed);
            }
        }

        if (reading.Verdict == TopicVerdict.Unreadable) return Refused(StudentGeneralWriter.NotVerified, [], reading);
        var verdict = reading.Verdict;
        // A topic and an everyday thing at once: the model contradicts itself, and the book does not introduce the word as an idea.
        if (verdict == TopicVerdict.Topic && reading.Kind == TopicKind.Thing && IsName(text) && !introduced) verdict = TopicVerdict.Unclear;
        // For a concept that the curriculum does not have, "not covered" is the better answer, unless the text is an amount of something.
        if (verdict == TopicVerdict.Topic && (!AskedFor(text, reading.Words) || found[1] is null && NamesOnlyAThing(text, concept, amountOnly: stamps is null)))
            verdict = TopicVerdict.Unclear;   // the text does not say what the model read into it
        // The concept that may have been meant becomes a choice for the student, never the lesson. For the name of a thing it would only be the thing again.
        if (verdict == TopicVerdict.Unclear && stamps is not null && !(reading.Kind == TopicKind.Thing && IsName(text))) topics.Insert(0, proven!);
        // An uncertain suggestion is worse than none: the student would start a lesson about something else.
        topics.RemoveAll(x => !Certain(x));
        // Offering the student's own words again would send them in a circle.
        topics.RemoveAll(x => x.All.Any(name => SameWords(name, text) || content.Nodes.Any(node => node.IsSubject && (SameWords(name, node.NameAr) || SameWords(name, node.NameEn)))));
        if (verdict == TopicVerdict.Unclear && stamps is not null && reading.Concept.FirstOrDefault(x => x.All.Any(name => SpelledLike(text, name))) is { } meant) return Refused(Misspelled, [meant.In(language)!], reading);
        List<string> Offered() => [.. topics.Select(x => x.In(language)!).Distinct().Take(3)];
        if (verdict == TopicVerdict.Unclear) return Refused(Unclear, Offered(), reading);
        // Topics of this subject are no answer to a question about something else. A concept of another subject is not "missing in this grade" either.
        if (verdict == TopicVerdict.Unrelated || stamps is null && OtherSubject(reading, content)) return Refused(Unrelated, [], reading);
        // The student should know that it was the school that limited the sources.
        if (stamps is null && content.Plan.SchoolOnly) return Refused("SchoolMaterialsOnly", Offered(), reading);
        if (stamps is null) return Refused(NotCovered, Offered(), reading, await OtherGradeAsync(who, place, content, concept, language, ct));
        return new("Ok", new(Rules, text, inCurriculum?.Ar ?? proven!.Ar, inCurriculum?.En ?? proven!.En, stamps), Model: reading.Model, Elapsed: reading.Elapsed);
    }

    /// <summary>
    /// Checks a question inside a lesson whose topic was accepted. A short question ("and on ice?") gets its meaning from the lesson, so only what is clearly about
    /// something else, or about a concept that neither the lesson nor the curriculum has, is refused.
    /// </summary>
    /// <param name="lesson">The text the student already read.</param>
    public async Task<TopicDecision> QuestionAsync(AiPrincipal who, CurriculumPlace place, TopicCheck topic, string lesson, string question, string language, CancellationToken ct)
    {
        var content = await ContentAsync(who, place, ct);
        var reading = await ReadAsync(who, content, question, topic.Concept(language) is { } concept && concept != topic.Text ? topic.Text + " (" + concept + ")" : topic.Text, ct);
        if (reading.Status != AnswerStatus.Grounded) return Failed(reading);
        if (reading.Verdict == TopicVerdict.Unrelated && !(IsName(question) && content.Evidence.Introduces(question))) return Refused(Unrelated, [], reading);
        var names = reading.Concept.SelectMany(x => x.All).ToList();
        if (NamesOnlyAThing(question, names, amountOnly: true) && (await content.Evidence.FindAsync([[Things(question)]], embeddings, ct))[0] is null) return Refused(Unclear, [], reading);
        if (reading.Verdict != TopicVerdict.Topic) return new("Ok");
        var known = ArabicText.Tokenize(string.Join(' ', lesson, topic.Text, topic.ConceptAr, topic.ConceptEn)).ToHashSet();
        if (names.Any(name => ArabicText.Tokenize(name) is { Count: > 0 } words && words.All(known.Contains))) return new("Ok");
        return (await content.Evidence.FindAsync([names], embeddings, ct))[0] is not null || names.Any(x => content.Official(x) is not null) ? new("Ok") : Refused(NotCovered, [], reading);
    }

    /// <summary>The names among these that the curriculum teaches. Used for the next ideas a model proposes for a lesson.</summary>
    public async Task<List<string>> TaughtAsync(AiPrincipal who, CurriculumPlace place, IReadOnlyList<string> names, CancellationToken ct)
    {
        if (names.Count == 0) return [];
        var content = await ContentAsync(who, place, ct);
        var found = await content.Evidence.FindAsync([.. names.Select(x => new[] { x })], embeddings, ct);
        return [.. names.Where((x, i) => found[i] is not null || content.Official(x) is not null)];
    }

    // ---- What the curriculum has -------------------------------------------------------------------------------------------------------------

    private sealed record Content(CurriculumEvidence Evidence, List<StudentCurriculumChoice> Nodes, MaterialPlan Plan)
    {
        /// <summary>The official unit, lesson or subject with exactly this name. A part of a name, or a similar one, is not a match.</summary>
        public TopicName? Official(string name)
        {
            var words = ArabicText.Tokenize(name);
            // A subject without any content is only a word, so its name proves nothing.
            return words.Count == 0 ? null : Nodes.Where(x => (!x.IsSubject || Evidence.Any) && new[] { x.NameAr, x.NameEn }.Any(y => ArabicText.Tokenize(y).SequenceEqual(words)))
                .Select(x => new TopicName(x.NameAr, x.NameEn)).FirstOrDefault();
        }
    }

    private async Task<Content> ContentAsync(AiPrincipal who, CurriculumPlace place, CancellationToken ct)
    {
        var plan = await materials.PlanAsync(who, place.SubjectCode, place.GradeCode, ct);
        List<(Chunk, KnowledgeSource)> passages = [];
        if (plan.Any) passages.AddRange(await sources.GetReadableChunksAsync(new RetrievalFilter(who, SourceIds: plan.SourceIds), true, ct));
        if (!plan.SchoolOnly) passages.AddRange(await sources.GetReadableChunksAsync(new RetrievalFilter(who, place.SubjectCode, place.GradeCode, null, place.EditionId.ToString()), true, ct));
        var nodes = StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), place.GradeCode).Where(x => x.EditionId == place.EditionId && x.SubjectCode == place.SubjectCode).ToList();
        return new(new(passages), nodes, plan);
    }

    /// <summary>The grade whose approved sources teach a concept that this grade does not have. Any student may choose any grade, so this is a real next step.</summary>
    private async Task<string?> OtherGradeAsync(AiPrincipal who, CurriculumPlace place, Content content, List<string> concept, string language, CancellationToken ct)
    {
        if (content.Plan.SchoolOnly || concept.Count == 0) return null;
        var choices = StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null).Where(x => x.IsSubject && x.GradeCode != place.GradeCode && CurriculumSubjectCodes.Same(x.SubjectCode, place.SubjectCode));
        foreach (var other in choices.OrderBy(x => x.EditionId == place.EditionId ? 0 : 1).Take(12))
        {
            var passages = await sources.GetReadableChunksAsync(new RetrievalFilter(who, other.SubjectCode, other.GradeCode, null, other.EditionId.ToString()), true, ct);
            if (passages.Count > 0 && (await new CurriculumEvidence(passages).FindAsync([concept], embeddings, ct))[0] is not null) return other.Grade(language == "ar");
        }
        return null;
    }

    /// <summary>
    /// Whether the model places the concept in another school subject. This only chooses the reason that a student reads: what the approved content teaches is accepted before.
    /// A name that is missing or could include the chosen subject ("science") does not count.
    /// </summary>
    private static bool OtherSubject(TopicReading reading, Content content)
    {
        var subject = content.Nodes.FirstOrDefault(x => x.IsSubject);
        return subject is not null && reading.Field.Length > 0 && !reading.Field.Contains("science", StringComparison.OrdinalIgnoreCase) &&
            !new[] { subject.NameEn, subject.NameAr, subject.SubjectCode }.Any(name => name.Length > 0 && (reading.Field.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(reading.Field, StringComparison.OrdinalIgnoreCase)));
    }

    // ---- What the student means --------------------------------------------------------------------------------------------------------------

    private async Task<TopicReading> ReadAsync(AiPrincipal who, Content content, string text, string? lesson, CancellationToken ct)
    {
        var keepLocal = content.Plan is { Any: true, KeepLocal: true };
        // The same rule as for the lesson: without the right to use the hosted model, another one does not take its place.
        if (!keepLocal && !content.Plan.Any && general.Hosted(EducationalTask.Explain) && !general.MayUse(who, EducationalTask.Explain))
            return new(AnswerStatus.Rejected, TopicVerdict.Unreadable, [], "", [], null, TimeSpan.Zero) { Problem = AnswerProblem.ExternalNotAllowed };
        var named = content.Nodes.FirstOrDefault();
        return await engine.ReadTopicAsync(new AiRequest(who, EducationalTask.Explain, text, Subject: named?.SubjectNameEn, GradeLevel: named?.GradeNameEn, KeepLocal: keepLocal), lesson, ct);
    }

    /// <summary>The words that are said to ask for the concept must be the student's. A model that has to invent them read something into the text.</summary>
    private static bool AskedFor(string text, string words)
    {
        var typed = ArabicText.Tokenize(text, dropStopWords: false).ToHashSet();
        var quoted = ArabicText.Tokenize(words, dropStopWords: false);
        return quoted.Count > 0 && quoted.Count(typed.Contains) * 2 >= quoted.Count;
    }

    private static readonly HashSet<string> GoodsUnits = ["kg", "g", "mg", "L", "mL", "m", "cm", "mm", "km"];
    private static readonly HashSet<string> SpokenUnits = ["كيلو", "طن", "kilo", "kilos", "ton", "tons"];
    /// <summary>Words that make a short text a request to explain or calculate. Standard Arabic, dialect and English, in the normalized form.</summary>
    private static readonly HashSet<string> Asking = ["ما", "ماذا", "لماذا", "كيف", "كم", "متي", "هل", "ليش", "ليه", "شو", "ايش", "قديش", "احسب", "اشرح", "فسر", "why", "how", "what", "when", "which", "calculate", "explain", "find"];

    private static readonly HashSet<string> HowMuch = ["كم", "قديش", "much", "many"];

    private static bool IsGoodsUnit(string word) => SpokenUnits.Contains(word) || word.StartsWith("ال", StringComparison.Ordinal) && SpokenUnits.Contains(word[2..]) ||
        // An abbreviation never takes the article: "كم" is a kilometre, "الكم" is the quantum.
        !(word.StartsWith("ال", StringComparison.Ordinal) && word.Length < 5) && SchoolQuantities.Unit(word) is { } unit && GoodsUnits.Contains(unit);

    private static List<string> Words(string text) => [.. Word().Matches(ArabicText.Normalize(text)).Select(x => x.Value).Where(x => !x.All(char.IsDigit))];
    /// <summary>The text without its numbers and units.</summary>
    private static string Things(string text) => string.Join(' ', Words(text).Where(x => !IsGoodsUnit(x)));

    /// <summary>
    /// A short text that only names a thing, or an amount of it ("a kilo of ..."), although a concept was read into it: it asks nothing, and none of its words is a word
    /// of that concept. Every object has a mass, a price and a place, so an object alone is not a topic. This is a rule about the form of the request and holds for any
    /// object; "the weight of a kilo of ..." passes, because it names the concept. The caller also accepts a phrase that the curriculum itself teaches ("action and
    /// reaction"). One known word is not enough for that: a textbook about forces also mentions tables, cars and footballs.
    /// </summary>
    /// <param name="amountOnly">Look only at amounts. A short question inside a lesson ("and on ice?") names a thing and still has a meaning.</param>
    private static bool NamesOnlyAThing(string text, IEnumerable<string> concept, bool amountOnly = false)
    {
        var words = Words(text);
        // "How many kilos of potatoes" asks for an amount of goods and for nothing a subject explains. Every other question is one.
        var counts = words.FindIndex(HowMuch.Contains) is var at and >= 0 && words.Skip(at + 1).Any(IsGoodsUnit) && !words.Any(x => Asking.Contains(x) && !HowMuch.Contains(x) && x != "how");
        if (counts) words.RemoveAll(x => HowMuch.Contains(x) || x is "how" or "of" or "في" or "من");
        if (words.Any(Asking.Contains) || amountOnly && !words.Any(IsGoodsUnit)) return false;
        // The unit is no evidence, also when the book prints it: it measures everything.
        var things = words.Where(x => !IsGoodsUnit(x)).SelectMany(x => ArabicText.Tokenize(x)).ToList();
        if (things.Count > (counts ? 2 : 3) || counts && things.Count == 0) return false;   // "how many grams are in a kilo" is about units
        var typed = things.Count > 0 ? things : words.SelectMany(x => ArabicText.Tokenize(x)).ToList();
        // More than half of a concept's name has to be the student's. "Potato mass" shares only the potato with "5 kg of potatoes"; the mass is the model's idea.
        return !concept.Select(x => ArabicText.Tokenize(x)).Any(name => name.Count(y => typed.Any(x => Alike(x, y))) * 2 > name.Count);
    }

    /// <summary>The text is a name and nothing else: one to four words, no question and no amount.</summary>
    private static bool IsName(string text) => Words(text) is { Count: > 0 and <= 4 } words && !words.Any(x => Asking.Contains(x) || IsGoodsUnit(x));

    private static bool SameWords(string first, string second) => ArabicText.Tokenize(first) is { Count: > 0 } words && words.ToHashSet().SetEquals(ArabicText.Tokenize(second));

    /// <summary>Every word is the word of the name or close to it, and at least one is written differently.</summary>
    private static bool SpelledLike(string text, string name)
    {
        var (typed, right) = (ArabicText.Tokenize(text), ArabicText.Tokenize(name));
        return typed.Count > 0 && typed.Count == right.Count && !SameWords(text, name) && typed.All(x => right.Any(y => Alike(x, y))) && right.All(x => typed.Any(y => Alike(x, y)));
    }

    /// <summary>The same word, or the same word with a spelling mistake: one wrong letter in a word of four or five letters, two in a longer one.</summary>
    private static bool Alike(string first, string second)
    {
        if (first == second) return true;
        var allowed = Math.Min(first.Length, second.Length) switch { < 4 => 0, < 6 => 1, _ => 2 };
        if (allowed == 0 || Math.Abs(first.Length - second.Length) > allowed) return false;
        // Two neighbouring letters in the wrong order are one slip of the hand, although they are two wrong letters.
        var wrong = first.Length == second.Length ? Enumerable.Range(0, first.Length).Where(i => first[i] != second[i]).ToList() : [];
        if (wrong is [var a, var b] && b == a + 1 && first[a] == second[b] && first[b] == second[a]) return true;
        var row = Enumerable.Range(0, second.Length + 1).ToArray();
        for (var i = 1; i <= first.Length; i++)
        {
            var diagonal = row[0]++;
            for (var j = 1; j <= second.Length; j++)
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (first[i - 1] == second[j - 1] ? 0 : 1)));
        }
        return row[^1] <= allowed;
    }

    private static TopicDecision Failed(TopicReading reading) => new(reading.Code, Answer: reading.Status, Model: reading.Model, Elapsed: reading.Elapsed);
    private static TopicDecision Refused(string status, List<string> topics, TopicReading reading, string? grade = null) =>
        new(status, null, new(status, topics, grade), AnswerStatus.NoRelevantSources, reading.Model, reading.Elapsed);
}
