using System.Text.RegularExpressions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// Answers a question about the school by quoting the matching part of its approved documents. No chat model is involved, so it takes
/// milliseconds, it cannot invent a fact, and the school's private text never leaves ORBIT.
/// Why it exists: school documents may only be given to a local model, and on a server without a graphics card that model needs minutes.
/// Used when "Orbit:Ai:Chat:SchoolModelSeconds" is 0, and whenever the model does not answer in time.
///
/// Permissions: the text is read through IKnowledgeStore, which applies AccessPolicy (approved, own school, audience) to every source.
/// </summary>
public sealed partial class SchoolDocumentAnswer(IKnowledgeStore knowledge)
{
    private const int MaxSections = 3, MaxSectionChars = 700, MaxExcerptChars = 240, HeadingChars = 45;

    /// <summary>
    /// Words that mean the same subject: the ways people ask (also Jordanian dialect and English) and the ways a school writes it.
    /// This is only a dictionary of synonyms. A subject that is not listed is still found by the words of the question itself.
    /// A narrow subject is answered with only the sentences that mention it.
    /// </summary>
    private sealed record Topic(string Arabic, string English, string Words, bool Narrow = false, bool Hours = false);

    private static readonly Topic[] Topics =
    [
        new("أوقات الدوام", "School hours", "دوام طابور اصطفاف بنبلش نبلش hours timing timings", Hours: true),
        new("الغياب", "Absence", "غياب غبت غايب غيبت بغيب اغيب تغيب متغيب absent absence miss missed", Narrow: true),
        new("التأخر", "Lateness", "تأخر تأخرت متأخر بتأخر أتأخر تأخير late lateness tardy", Narrow: true),
        new("الحضور", "Attendance", "حضور attendance", Narrow: true),
        new("العطل", "Holidays", "عطلة عطل إجازة holiday holidays vacation"),
        new("الزي المدرسي", "School uniform", "زي لبس ألبس ملابس مريول uniform dress clothes wear", Narrow: true),
        new("الهاتف", "Phones", "هاتف تلفون تليفون موبايل جوال خلوي phone phones mobile cellphone smartphone", Narrow: true),
        new("التدخين", "Smoking", "تدخين دخان smoking smoke", Narrow: true),
        new("التنمر والعنف", "Bullying and violence", "تنمر عنف مشاجرة bullying bully violence fighting", Narrow: true),
        new("الغش", "Cheating", "غش cheat cheating", Narrow: true),
        new("تعليمات المدرسة", "School rules", "تعليمات قوانين أنظمة سلوك rules rule regulations instructions policy policies conduct"),
        new("الواجبات", "Homework", "واجب واجبات وظيفة homework assignment assignments"),
        new("الامتحانات", "Exams", "امتحان امتحانات اختبار اختبارات exam exams test tests"),
        new("الشكاوى والتواصل", "Complaints and contact", "شكوى شكاوى أشتكي تواصل complaint complaints complain contact")
    ];

    // Words of a question that say nothing about its subject.
    private static readonly HashSet<string> Filler = [.. Words("هل شو ايش ماذا ما متى متي ايمتى كيف وين اين قديش كم اذا لو انا انه هو هي عن على في من مع بعد قبل عند او " +
        "مسموح ممنوع يسمح بقدر بنقدر اقدر يمكن ممكن يجوز لازم يجب اعمل بعمل افعل نعمل بصير يصير يحدث اجيب اجلب احضر احمل استخدم استعمل معي بدي اعرف ساعة وقت موعد اي حكم " +
        "أقدم أرفع ينتهي بينتهي تنتهي يبدأ بيبدأ تبدأ بنخلص بنروح نهاية بداية تعمل " +
        "i my we our you your can may do does is are am be will should would the a an to of at in on for and or with about there any it this that what when where which how if " +
        "happens happen allowed permitted bring use take have get me start starts begin end ends finish close open day")];

    private static readonly HashSet<string> SchoolWords = [.. Words("المدرسة مدرسة مدرسي المدرسي المدرسية مدرستي مدرستنا school")];

    // Headings school documents commonly use. The extracted text keeps no line breaks, so a heading is recognised only by its own words.
    private static readonly string[] KnownHeadings = ["أوقات الدوام", "الدوام المدرسي", "الحضور والغياب", "تعليمات المدرسة", "السلوك الطلابي", "الواجبات والتقييم",
        "الشكاوى والاستفسارات", "التواصل مع الإدارة", "الزي المدرسي", "العطل الرسمية", "Working hours", "School hours", "School rules"];

    private sealed record Document(KnowledgeSource Source, int Version, IReadOnlyList<Chunk> Chunks);
    private sealed record Section(Document Document, int Page, string Text, int Score);

    [GeneratedRegex(@"(?=(?:^|(?<=\s))\.\d{1,2}\s)|(?=(?:أولا|ثانيا|ثالثا|رابعا|خامسا|سادسا)\s*:)")] private static partial Regex Headings();
    // Minutes written first ("30:7") is not a clock time: an older text extraction swapped the two sides.
    [GeneratedRegex(@"(?<![\d:])[0-5]\d:\.?\d(?![\d:])")] private static partial Regex SwappedTime();
    [GeneratedRegex(@"(?<![\d:])(\d\d):(\.?)(\d{1,2})(?![\d:])")] private static partial Regex TimeSides();
    [GeneratedRegex(@"(?<![\d:])\d{1,2}:\d\d(?![\d:])")] private static partial Regex ClockTime();
    // The same extraction wrote the fathatan mark of some PDF fonts as a Latin "G".
    [GeneratedRegex(@"(?<=[؀-ۿ][.،]?)G(?![A-Za-z])")] private static partial Regex StrayMark();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();
    // Layout: the number of a heading, the header of a two-column schedule, its "school days" line, and one "activity time period" row.
    [GeneratedRegex(@"^(?:\.\d{1,2}|(?:أولا|ثانيا|ثالثا|رابعا|خامسا|سادسا)\s*:)\s*")] private static partial Regex HeadingNumber();
    [GeneratedRegex(@"^(?:(?:النشاط|الفترة|الحصة)\s+(?:الوقت|التوقيت)|Activity\s+Time)\s+", RegexOptions.IgnoreCase)] private static partial Regex TableHeader();
    [GeneratedRegex(@"^(?<label>أيام الدوام)\s+(?<value>\S+ (?:إلى|حتى) \S+)\s+")] private static partial Regex Days();
    [GeneratedRegex(@"(?<label>[^\d•.!؟]{2,40}?)\s+(?<value>\d{1,2}:\d\d(?:\s*[–-]\s*\d{1,2}:\d\d)?(?:\s+(?:صباحا|ظهرا|مساء|عصرا|a\.m\.|p\.m\.|AM|PM))?)\s*")] private static partial Regex TableRow();
    [GeneratedRegex(@"(?<=[.!؟])\s+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"من الساعة\s+(?<from>\d{1,2}:\d\d(?:\s+(?:صباحا|ظهرا|مساء|عصرا))?)\s+(?:حتى|إلى)\s+(?:الساعة\s+)?(?<to>\d{1,2}:\d\d(?:\s+(?:صباحا|ظهرا|مساء|عصرا))?)")] private static partial Regex HoursRange();
    [GeneratedRegex(@"(?:الاصطفاف|الطابور)(?: الصباحي)?\s+(?:في\s+)?الساعة\s+(?<time>\d{1,2}:\d\d)")] private static partial Regex LineUp();
    // A sentence's full stop that the extraction left in front of the time it follows: ".7:45".
    [GeneratedRegex(@"(?<=\s)\.(\d{1,2}:\d\d)(?![\d:])")] private static partial Regex LeadingStop();

    /// <returns>The quoted passages with their sources, or <see cref="ChatStatus.NoSources"/> when the documents do not cover the question.</returns>
    public async Task<ChatReply> QuoteAsync(AiPrincipal who, string conversationId, string question, IReadOnlyCollection<string> sourceIds, CancellationToken ct)
    {
        var readable = await knowledge.GetReadableChunksAsync(new RetrievalFilter(who, SourceIds: sourceIds), includeEmbeddings: false, ct);
        var documents = readable.GroupBy(r => r.Source.Id)
            .Select(g => new Document(g.First().Source, g.First().Chunk.Version, g.Select(r => r.Chunk).OrderBy(c => c.Ordinal).ToList()));

        var asked = Ask(question);
        var sections = Best(documents.SelectMany(d => Sections(d, asked)).ToList(), asked);
        var topic = asked.Topics.FirstOrDefault();
        if (sections.Count == 0) return new ChatReply(conversationId, ChatStatus.NoSources, "", [], []);

        var citations = new List<ChatCitation>();
        foreach (var section in sections)
        {
            var text = section.Text.Length > MaxSectionChars ? section.Text[..MaxSectionChars] + "…" : section.Text;
            citations.Add(new ChatCitation("S" + (citations.Count + 1), section.Document.Source.Title, section.Document.Version, section.Page, section.Page,
                text.Length > MaxExcerptChars ? text[..MaxExcerptChars] + "…" : text, true));
        }

        var view = Layout(question, topic, sections);
        return new ChatReply(conversationId, ChatStatus.Answered, PlainText(view), citations, []) { School = view };
    }

    /// <summary>
    /// Whether the documents of this person's own school are where this question belongs: it reads like a question about a school rule or
    /// subject, and the documents actually say something about it (or it names the school, and then "not found" is the honest answer).
    /// Only permitted documents are read; nothing is sent to any model.
    /// </summary>
    public async Task<bool> ConcernsSchoolAsync(AiPrincipal who, string question, CancellationToken ct)
    {
        if (!AssistantIntents.MayAskAboutSchool(who)) return false;
        var words = new ChatWords(question);
        if (!SchoolQuestions.MayBeAboutDocuments(words)) return false;
        var asked = Ask(question);
        // Naming the school is not enough: without a subject that schools write about, a question about teachers or classes is for the records.
        if (asked.Topics.Count == 0 && SchoolQuestions.AsksForRecords(words)) return false;
        var rule = SchoolQuestions.AsksForRule(words);
        // "When is the maths exam?" names a subject but also something else: that is not enough without the wording of a rule question.
        if (!rule && (asked.Topics.Count == 0 || asked.Others.Count > 0)) return false;

        var readable = await knowledge.GetReadableChunksAsync(new RetrievalFilter(who), includeEmbeddings: false, ct);
        var documents = readable.Where(r => r.Source.Scope == SourceScope.School && r.Source.OwnerSchoolId == who.SchoolId).GroupBy(r => r.Source.Id)
            .Select(g => new Document(g.First().Source, g.First().Chunk.Version, g.Select(r => r.Chunk).OrderBy(c => c.Ordinal).ToList())).ToList();
        if (documents.Count == 0) return false;
        return documents.Any(d => Sections(d, asked).Any()) || SchoolQuestions.NamesARule(words) && !words.Has(PlatformAssistant.SubjectWords);
    }

    /// <summary>The subjects of a question, and its remaining meaningful words.</summary>
    private sealed record Question(IReadOnlyList<Topic> Topics, IReadOnlyList<HashSet<string>> Others, HashSet<string> SubjectForms);

    private static Question Ask(string question)
    {
        var words = Words(question).Where(w => w.Length >= 2).ToList();
        var topics = Topics.Where(t => words.Any(w => Forms(w).Overlaps(TopicForms(t)))).ToList();
        // "When does school start?" has no word of its own for the school day.
        var lower = question.ToLowerInvariant();
        if (topics.Count == 0 && lower.Contains("school") && new[] { "start", "begin", "open", "end", "finish", "close", "day" }.Any(lower.Contains)) topics = [Topics[0]];
        // "The school rules about phones" is a question about phones.
        if (topics.Any(t => t.Narrow)) topics = topics.Where(t => t.Narrow).ToList();
        var subject = topics.SelectMany(TopicForms).ToHashSet();
        var others = words.Where(w => !Filler.Contains(w)).Select(Forms).Where(f => !f.Overlaps(subject) && !f.Overlaps(SchoolWords)).ToList();
        return new Question(topics, others, subject);
    }

    private static IEnumerable<string> Words(string text) => Word().Matches(ArabicText.Normalize(text)).Select(m => m.Value);
    private static HashSet<string> TopicForms(Topic topic) => Words(topic.Words).SelectMany(Forms).ToHashSet();
    private static HashSet<string> FormsOf(string text) => Words(text).SelectMany(Forms).ToHashSet();

    // "عالتلفون" -> "تلفون", "تلفوني" -> "تلفون", "phones" -> "phone". Every form is kept, so nothing is lost by cutting too much.
    private static readonly string[] Prefixes = ["وال", "بال", "كال", "فال", "عال", "هال", "لل", "ال", "و", "ب", "ل", "ف"];
    private static readonly string[] Suffixes = ["كم", "هم", "ها", "نا", "ات", "ين", "ون", "ي", "ك", "ه", "ing", "ed", "s"];

    private static HashSet<string> Forms(string word)
    {
        var forms = new HashSet<string> { word };
        foreach (var prefix in Prefixes)
            if (word.StartsWith(prefix, StringComparison.Ordinal) && word.Length - prefix.Length >= (prefix.Length == 1 ? 3 : 2)) forms.Add(word[prefix.Length..]);
        foreach (var form in forms.ToList())
            foreach (var suffix in Suffixes)
                if (form.EndsWith(suffix, StringComparison.Ordinal) && form.Length - suffix.Length >= 3) forms.Add(form[..^suffix.Length]);
        return forms;
    }

    /// <summary>The direct answer first, then what each document says. Nothing is reworded: labels are ours, values and sentences are the document's.</summary>
    private static SchoolView Layout(string question, Topic? topic, IReadOnlyList<Section> sections)
    {
        var arabic = ChatWords.IsArabic(question) != false;
        var parts = sections.Select((s, i) => Shape(s, "S" + (i + 1), topic)).ToList();
        var disagree = TimesDisagree(sections);
        var warning = !disagree ? null
            : arabic ? "تنبيه: وثائق المدرسة المعتمدة تذكر أوقاتًا مختلفة. راجع إدارة المدرسة لمعرفة الوقت المعمول به."
            : "Note: the school's approved documents give different times. Please confirm the current time with the school administration.";

        // School hours: the times themselves are the answer. When documents differ, each one is named with its own times.
        if (topic?.Hours == true)
        {
            var facts = parts.Select(p => (Part: p, Text: Facts(p, question, arabic))).ToList();
            // When the documents disagree, none may drop out of the answer: one whose times do not fit a pattern is quoted by its own sentence.
            if (disagree) facts = facts.Select(f => f.Text.Length > 0 ? f : (f.Part, Text: f.Part.Points.FirstOrDefault(p => ClockTime().IsMatch(p)) ?? "")).ToList();
            facts.RemoveAll(f => f.Text.Length == 0);
            if (facts.Count > 0)
            {
                var answer = new List<string>();
                if (!disagree) answer.Add(facts.MaxBy(f => f.Text.Length).Text);
                else
                {
                    answer.Add(arabic ? "تختلف وثائق المدرسة المعتمدة في أوقات الدوام:" : "The school's approved documents give different hours:");
                    answer.AddRange(facts.Select(f => $"«{f.Part.Source}» [{f.Part.Marker}]\n{f.Text}"));
                }
                return new SchoolView(arabic, answer, warning, parts);
            }
        }

        // A narrow or unlisted subject with one or two matching sentences: those sentences are the whole answer.
        if ((topic is null || topic.Narrow) && parts.All(p => p.Rows.Count == 0) && parts.Sum(p => p.Points.Count) is > 0 and <= 2)
            return new SchoolView(arabic, parts.SelectMany(p => p.Points.Select(point => $"{point} [{p.Marker}]")).ToList(), warning, []);

        var intro = arabic ? $"{(topic is null ? "" : topic.Arabic + ": ")}هذا ما ورد في وثائق مدرستك المعتمدة."
            : $"{(topic is null ? "" : topic.English + ": ")}here is what your school's approved documents say, in the document's language.";
        return new SchoolView(arabic, [intro], warning, parts);
    }

    /// <summary>One section as a heading, a schedule when the text is one, and short lines.</summary>
    private static SchoolSection Shape(Section section, string marker, Topic? topic)
    {
        var body = HeadingNumber().Replace(section.Text, "").Trim();
        var title = KnownHeadings.FirstOrDefault(h => body.StartsWith(h + " ", StringComparison.OrdinalIgnoreCase)) ?? "";
        body = body[title.Length..].Trim();
        var bullet = body.IndexOf('•');
        if (title.Length == 0 && bullet is > 1 and <= HeadingChars) { title = body[..bullet].Trim(); body = body[bullet..]; }

        var rows = new List<SchoolFact>();
        var header = TableHeader().Match(body);
        if (header.Success)
        {
            var rest = body[header.Length..];
            var days = Days().Match(rest);
            if (days.Success) { rows.Add(new SchoolFact(days.Groups["label"].Value, days.Groups["value"].Value)); rest = rest[days.Length..]; }
            var at = 0;
            for (var row = TableRow().Match(rest); row.Success && row.Index == at; row = row.NextMatch())
            {
                rows.Add(new SchoolFact(row.Groups["label"].Value.Trim(), row.Groups["value"].Value.Trim()));
                at = row.Index + row.Length;
            }
            // Fewer than two rows is not a schedule: the text is then shown as it is written.
            if (rows.Count < 2) rows.Clear();
            else body = rest[at..].Trim();
        }

        var points = (body.Contains('•') ? body.Split('•') : SentenceEnd().Split(body)).Select(p => p.Trim()).Where(p => p.Length > 1).ToList();
        // A narrow subject keeps only its own sentences, unless the whole part is headed by it.
        if (topic?.Narrow == true && !FormsOf(title).Overlaps(TopicForms(topic)))
        {
            var wanted = TopicForms(topic);
            var about = points.Where(p => FormsOf(p).Overlaps(wanted)).ToList();
            if (about.Count > 0) points = about;
        }
        var shown = 0;
        var kept = points.TakeWhile(p => (shown += p.Length) <= MaxSectionChars).ToList();
        if (kept.Count < points.Count) kept.Add("…");
        var source = section.Document.Source.Title;
        return new SchoolSection(title.Length > 0 ? title : source, source, marker, rows, kept);
    }

    /// <summary>The start and end times one document states, as one line. A question about only the start or only the end gets only that.</summary>
    private static string Facts(SchoolSection part, string question, bool arabic)
    {
        var found = new List<(string Kind, string Label, string Value)>();
        foreach (var row in part.Rows)
        {
            var kind = row.Label.Contains("أيام") ? "days" : row.Label.Contains("نهاية") || row.Label.Contains("انصراف") ? "end"
                : row.Label.Contains("الطابور") || row.Label.Contains("الاصطفاف") ? "lineup" : row.Label.Contains("حضور") ? "arrive"
                : row.Label.Contains("بداية") ? "first" : null;
            if (kind is not null) found.Add((kind, row.Label, row.Value));
        }
        var prose = string.Join(' ', part.Points);
        var range = HoursRange().Match(prose);
        if (range.Success)
        {
            found.Add(("start", "بداية الدوام", range.Groups["from"].Value.Trim()));
            found.Add(("end", "نهاية الدوام", range.Groups["to"].Value.Trim()));
        }
        var lineup = LineUp().Match(prose);
        if (lineup.Success) found.Add(("lineup", "الاصطفاف", lineup.Groups["time"].Value));

        var lower = question.ToLowerInvariant();
        var start = new[] { "يبدأ", "يبدا", "بنبلش", "نبلش", "بداية", "start", "begin", "open" }.Any(lower.Contains);
        var end = new[] { "ينتهي", "نهاية", "بنروح", "انصراف", "بنخلص", " end", "finish", "close" }.Any(lower.Contains);
        if (start && !end) found.RemoveAll(f => f.Kind is "end" or "days");
        if (end && !start) found.RemoveAll(f => f.Kind != "end");
        // A general question gets when the day starts and ends; the rest of the schedule is in the table under the answer.
        if (!start && !end && found.Any(f => f.Kind is "start" or "arrive")) found.RemoveAll(f => f.Kind is "days" or "first" or "lineup");

        return string.Join('\n', found.Select(f => arabic ? $"{f.Label}: {f.Value}" : $"{English(f.Kind)}: {EnglishValue(f.Value)}"));
    }

    private static string English(string kind) => kind switch
    {
        "days" => "School days", "end" => "School ends", "lineup" => "Morning line-up", "arrive" => "Students arrive", "first" => "First lesson", _ => "School starts"
    };

    // Only the day names of a school week and the Arabic a.m./p.m. words are translated; anything else stays as written.
    private static string EnglishValue(string value) => value.Replace("الأحد إلى الخميس", "Sunday to Thursday").Replace("صباحا", "a.m.").Replace("ظهرا", "p.m.").Replace("مساء", "p.m.").Replace("عصرا", "p.m.");

    /// <summary>The same content as one string, for the saved conversation and anything that cannot lay it out.</summary>
    private static string PlainText(SchoolView view)
    {
        var lines = new List<string>(view.Answer);
        if (view.Warning is not null) lines.Add(view.Warning);
        foreach (var part in view.Sections)
        {
            lines.Add(part.Title == part.Source ? $"{part.Title} [{part.Marker}]" : $"{part.Title} «{part.Source}» [{part.Marker}]");
            lines.AddRange(part.Rows.Select(r => $"{r.Label}: {r.Value}"));
            lines.AddRange(part.Points.Select(p => "• " + p));
        }
        return string.Join('\n', lines);
    }

    /// <summary>The sections of one document that are about the question, each with a score: a match in the heading counts most.</summary>
    private static IEnumerable<Section> Sections(Document document, Question asked)
    {
        var parts = Parts(document);
        // Most of the question's own words: what an unlisted subject needs, and what sets one section apart among several of a listed one.
        var needed = asked.Others.Count / 2 + 1;
        if (asked.Topics.Count == 0 && asked.Others.Count == 0) yield break;
        var hasHeadings = parts.Count > 1;

        for (var i = 0; i < parts.Count; i++)
        {
            var (text, page) = parts[i];
            // "Where no text is found" (عند غياب نص) is not about a student being absent.
            var forms = FormsOf(text.Replace("غياب نص", ""));
            var found = asked.Others.Count(forms.Overlaps);
            var specific = asked.Others.Count >= 2 && found >= needed;
            if (asked.Topics.Count > 0 ? !forms.Overlaps(asked.SubjectForms) && !specific : found < needed) continue;
            // The first part of a document with headings is its title block, not a section.
            if (hasHeadings && i == 0 && HeadingNumber().Match(text).Length == 0 && text.Contains('|')) continue;
            var heading = hasHeadings && i == 0 ? [] : FormsOf(text[..Math.Min(text.Length, HeadingChars)]);
            var headed = asked.Topics.Count > 0 ? heading.Overlaps(asked.SubjectForms) : asked.Others.Any(heading.Overlaps);
            yield return new Section(document, page, text, found + 1 + (headed ? 10 : 0) + (specific ? 100 : 0));
        }
    }

    /// <summary>The document as whole sections. Chunks repeat a little of each other, so the repeated beginning is removed first.</summary>
    private static List<(string Text, int Page)> Parts(Document document)
    {
        var text = "";
        var pageStarts = new List<(int At, int Page)>();
        foreach (var chunk in document.Chunks)
        {
            var next = Spaces().Replace(chunk.Text, " ").Trim();
            var overlap = Math.Min(text.Length, next.Length);
            while (overlap > 0 && !text.EndsWith(next[..overlap], StringComparison.Ordinal)) overlap--;
            pageStarts.Add((text.Length, chunk.PageStart));
            text += (overlap > 0 || text.Length == 0 ? "" : " ") + next[overlap..];
        }

        var parts = new List<(string, int)>();
        var swapped = SwappedTime().IsMatch(text);
        var at = 0;
        foreach (var raw in Headings().Split(text))
        {
            var page = pageStarts.LastOrDefault(p => p.At <= at).Page;
            at += raw.Length;
            var part = StrayMark().Replace(raw, "").Trim();
            if (swapped) part = TimeSides().Replace(part, "$3:$1$2");
            part = LeadingStop().Replace(part, "$1.");
            if (part.Length > 0) parts.Add((part, page));
        }
        return parts;
    }

    /// <summary>The best sections. The same text in two uploads of a document is quoted once.</summary>
    private static List<Section> Best(List<Section> sections, Question asked)
    {
        // A section that holds the question's own words ("artificial intelligence" in a question about homework) beats the general ones.
        if (sections.Any(s => s.Score >= 100)) sections = sections.Where(s => s.Score >= 100).ToList();
        // If any section is headed by a broad subject, sections that only mention it in passing are left out. A narrow subject (absence,
        // lateness) is often mentioned in several places, and each of them matters.
        if (!asked.Topics.Any(t => t.Narrow) && sections.Any(s => s.Score >= 10)) sections = sections.Where(s => s.Score >= 10).ToList();
        return sections.OrderByDescending(s => s.Score)
            .DistinctBy(s => string.Concat(ArabicText.Normalize(s.Text).Where(char.IsLetterOrDigit)))
            .Take(MaxSections).ToList();
    }

    private static bool TimesDisagree(IReadOnlyList<Section> sections)
    {
        var times = sections.GroupBy(s => s.Document.Source.Id)
            .Select(g => g.SelectMany(s => ClockTime().Matches(s.Text).Select(m => m.Value.TrimStart('0'))).ToHashSet())
            .Where(set => set.Count > 0).ToList();
        return times.Any(a => times.Any(b => !a.IsSubsetOf(b) && !b.IsSubsetOf(a)));
    }
}
