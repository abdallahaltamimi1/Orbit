using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>
/// What AI Reports finds and advises by itself (--smart-findings): rows for assignments, claims of a model that the catalogue disproves, tables that stand twice, and
/// the text for one group, no data, equal values and few records. The model is a stand-in and the school is invented.
/// </summary>
internal static partial class ReportFigureChecks
{
    /// <summary>
    /// T5: 5 A with four students since 3 December and 1 D without anybody. Units 0 of 4, Patterns 1 of 4, Puzzle from before the students came, Draft not published.
    /// T6: 6 A and 6 B with six students each, and three of six handed in the one assignment of each class. T7: one class without students and assignments.
    /// </summary>
    private static Task FindingsSeedAsync() => Run(services, async s =>
    {
        var db = s.GetRequiredService<OrbitIdentityContext>();
        var (now, school, year) = (DateTime.UtcNow, Id["school"], Id["Y2"]);
        Guid New(string key) => Id[key] = Guid.NewGuid();
        async Task Save(params object[] rows) { db.AddRange(rows); await db.SaveChangesAsync(); }
        async Task Account(string key, string name)
        {
            var id = Users[key] = Guid.NewGuid();
            await Save(new OrbitUser { Id = id, UserName = $"u{id:N}", NormalizedUserName = $"U{id:N}", Email = $"{id:N}@example.test", NormalizedEmail = $"{id:N}@EXAMPLE.TEST", DisplayName = name,
                SecurityStamp = Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N") });
        }
        var role = (await db.Roles.SingleAsync(r => r.NormalizedName == "TEACHER")).Id;
        foreach (var level in new[] { 1, 5, 6 }) await Save(new Grade { Id = New($"G{level}"), SchoolId = school, Name = $"Grade {level}", NormalizedName = $"GRADE {level}", NumericLevel = (byte)level, CreatedAt = now, UpdatedAt = now });
        foreach (var (key, grade, name) in new[] { ("1D", "G1", "D"), ("1E", "G1", "E"), ("5A", "G5", "A"), ("6A", "G6", "A"), ("6B", "G6", "B") })
            await Save(new Section { Id = New(key), SchoolId = school, AcademicYearId = year, GradeId = Id[grade], Name = name, NormalizedName = name, Status = "Active", CreatedAt = now, UpdatedAt = now });
        foreach (var (key, name, sections) in new[] { ("T5", "Rana Odeh", new[] { "1D", "5A" }), ("T6", "Samer Haddad", ["6A", "6B"]), ("T7", "Lina Aziz", ["1E"]) })
        {
            await Account(key, name);
            var record = new TeacherRecord { Id = New(key + "-record"), UserId = Users[key], FullName = name };
            await Save(record, new IdentityUserRole<Guid> { UserId = Users[key], RoleId = role });
            await Save(new SchoolTeacher { Id = New(key), SchoolId = school, TeacherId = record.Id, Status = "Active" });
            await Save(new EducationalChannel { Id = New(key + " channel"), SchoolId = school, AcademicYearId = year, SubjectId = Id["Math"], OwnerUserId = Users[key], Kind = "School", NameEn = key, NameAr = key,
                SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key + school))), IsPrivate = true, CreatedAt = now, UpdatedAt = now });
            foreach (var section in sections)
                await Save(new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year, SectionId = Id[section], SubjectId = Id["Math"], SchoolTeacherId = Id[key], Status = "Active", CreatedAt = now, UpdatedAt = now },
                    new ChannelSection { ChannelId = Id[key + " channel"], SchoolId = school, AcademicYearId = year, SectionId = Id[section], SubjectId = Id["Math"] });
        }
        foreach (var (section, count, from) in new[] { ("5A", 4, "2026-12-03 07:00"), ("6A", 6, "2026-09-06 08:00"), ("6B", 6, "2026-09-06 08:00") })
            for (var i = 1; i <= count; i++)
            {
                var key = $"{section}-{i}";
                var name = $"{new[] { "Nadim", "Farida", "Jalal", "Widad", "Munir", "Suha" }[i - 1]} {section switch { "5A" => "Qasimi", "6A" => "Barghash", _ => "Tamimi" }}";
                await Account(key, name);
                await Save(new StudentRecord { Id = New(key), UserId = Users[key], FullName = name });
                await Save(new SchoolStudent { Id = New(key + "-member"), SchoolId = school, StudentId = Id[key], StudentCode = "F" + key, NormalizedCode = "F" + key, Status = "Enrolled" });
                await Save(new StudentEnrollment { Id = New(key + "-Y2"), SchoolId = school, AcademicYearId = year, SchoolStudentId = Id[key + "-member"], StudentId = Id[key], Status = "Enrolled", EnrolledAt = At(from).UtcDateTime, CreatedAt = now, UpdatedAt = now });
                await Save(new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = school, AcademicYearId = year, EnrollmentId = Id[key + "-Y2"], SectionId = Id[section], EffectiveFrom = At(from).UtcDateTime,
                    GradeNameSnapshot = "Grade " + section[..1], SectionNameSnapshot = section[1..], ActorId = Users["manager"], CreatedAt = now });
            }
        async Task Work(string title, string teacher, string section, string published, string due, string status, params string[] students)
        {
            var at = At(published);
            await Save(new EducationalAssignment { Id = New(title), SchoolId = school, AcademicYearId = year, ChannelId = Id[teacher + " channel"], SubjectId = Id["Math"], CreatedById = Users[teacher], Title = title, Instructions = "Do it.", Status = status,
                MaximumScore = 20, DueAt = At(due), CreatedAt = at, UpdatedAt = at, PublishedAt = status == "Draft" ? null : at, ClosedAt = status == "Closed" ? At(due).AddDays(1) : null });
            await Save(new AssignmentSection { AssignmentId = Id[title], ChannelId = Id[teacher + " channel"], SectionId = Id[section] });
            foreach (var student in students) await Save(new AssignmentSubmission { Id = Guid.NewGuid(), AssignmentId = Id[title], SchoolId = school, AcademicYearId = year, StudentId = Id[student], Text = "Answer", SubmittedAt = at.AddHours(5), UpdatedAt = at.AddHours(5) });
        }
        await Work("Units", "T5", "5A", "2026-12-10 08:00", "2026-12-15 08:00", "Published");
        await Work("Patterns", "T5", "5A", "2026-12-03 10:00", "2026-12-17 08:00", "Published", "5A-1");
        await Work("Puzzle", "T5", "5A", "2026-11-13 08:00", "2026-11-20 08:00", "Closed");
        await Work("Draft", "T5", "5A", "2026-12-05 08:00", "2026-12-12 08:00", "Draft");
        await Work("Shapes", "T6", "6A", "2026-10-01 08:00", "2026-10-08 08:00", "Published", "6A-1", "6A-2", "6A-3");
        await Work("Angles", "T6", "6B", "2026-10-01 08:00", "2026-10-08 08:00", "Published", "6B-1", "6B-2", "6B-3");
        return true;
    });

    public static async Task SmartFindingsAsync(TestWorld world)
    {
        await SmartGeneralSeedAsync(world);
        services = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
        await FindingsSeedAsync();
        async Task<(SmartEvent Event, ScriptedModel Model)> Ask(AiPrincipal who, ReportAudience audience, string text, params string[] plans)
        {
            // The model stands outside ORBIT here, so every rule about what may leave applies.
            var model = new ScriptedModel(false, local: false);
            foreach (var plan in plans) model.Plans.Enqueue(plan);
            await using var hosted = AssistantServices(model, more: new() { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = who.UserId, ["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true" });
            await Run(hosted, s => s.GetRequiredService<OrbitIdentityContext>().Set<SavedSmartReport>().ExecuteDeleteAsync());
            return (await RoleAsync(hosted, who, audience, text), model);
        }
        static string Story(SmartReport r) => string.Join("\n", r.Narrative.Findings.Concat(r.Narrative.Attention).Concat(r.Narrative.Recommendations).Select(s => s.Text).Prepend(r.Narrative.Summary));
        static string Advice(SmartReport r) => string.Join("\n", r.Narrative.Recommendations.Select(a => a.Text));
        static string Missing(string what, string why, string more = "") => $$"""{"what":"{{what}}","why":"{{why}}"{{more}}}""";
        static string Gaps(params string[] gaps) => $"\"missing\":[{string.Join(",", gaps)}]";
        static SmartTable? Of(SmartReport r, string column) => r.Tables.FirstOrDefault(t => t.Columns[0].Label == column);
        var (school, admin, five) = (Manager, PlatformAdmin, TeacherOf("T5"));
        const ReportAudience Teacher = ReportAudience.Teacher, School = ReportAudience.School, Admin = ReportAudience.Admin;

        Verify.Section("AI Reports: one class with data, one without, and the least submitted assignments");
        var twice = Rows("Section", "SubmissionRate", "Lowest") + "," + Rows("Section", "SubmissionRate", "Lowest");
        foreach (var (text, claims, arabic) in new[]
                 {
                     ("أي شعبة من الشعب التي أدرّسها لديها أقل نسبة تسليم للواجبات؟ قارن أداء الشعب، وحدد الواجبات الأقل تسليماً، وقدم توصيات عملية لتحسين التزام الطلاب بناءً على البيانات الفعلية.",
                         Gaps(Missing("تحديد الواجبات الأقل تسليماً، توصيات للطلاب، بيانات الطلاب", "NotOffered"), Missing("X X", "NotFound")), true),
                     ("رتب شعبي حسب نسبة التسليم، وما هي الواجبات الأقل تسليما، وماذا تقترح؟", Gaps(Missing("الواجبات الأقل تسليما", "NotOffered"), Missing("اقتراحات", "NotOffered")), true),
                     ("Which of my sections hands in the least homework? Compare them, identify the least submitted assignments and give practical recommendations.", Gaps(Missing("least submitted assignments", "NotOffered"), Missing("practical recommendations", "NotOffered")), false),
                     ("Rank my classes by submission rate, show which assignments were handed in least, and what should I do next?", Gaps(Missing("ranking of assignments", "NotOffered", ",\"metric\":\"SubmissionRate\",\"rows\":\"Assignment\"")), false)
                 })
        {
            var (e, model) = await Ask(five, Teacher, text, Plan(twice, claims));
            var report = Made(e);
            var (story, advice) = (Story(report), Advice(report));
            Verify.That(report.Planned, $"the plan of the model was used: {model.Readings.Count} readings {(model.Readings.Count > 1 ? model.Readings[^1].Messages[^1].Content : "")}");
            using (var schema = System.Text.Json.JsonDocument.Parse(model.Readings[0].Schema!.Json)) Verify.That(schema.RootElement.GetProperty("properties").GetProperty("missing").GetRawText().Contains("Assignment"), "the form of the answer is valid, and a missing part can name the calculation that comes closest");
            Console.WriteLine($"sent: {model.Readings[0].Messages[^1].Content}");
            Console.WriteLine($"--- {text}\n{story}\nnotices: {string.Join(" | ", report.Missing)}\nnotes: {string.Join(" | ", report.Tables.SelectMany(t => t.Notes))}\nlimits: {string.Join(" | ", report.Limitations)}");
            Same("one table of the sections and one of the assignments", string.Join("; ", report.Tables.Select(t => $"{t.Columns[0].Label}:{t.Rows.Count}")), arabic ? "الشعبة:2; الواجب:3" : "Section:2; Assignment:3");
            Same("sections by hand", SmartRows(report.Tables[0], "name", "rate", "rateCount", "rateTotal"), "Grade 5 A|12.5|1|8; Grade 1 D|-|0|0");
            var assignments = report.Tables[1];
            Same("assignments by hand, the draft is not among them", string.Join("; ", assignments.Rows.Select(r => $"{r.Values["name"]}|{Text(r.Values["rate"])}|{r.Values["rateCount"]}|{r.Values["rateTotal"]}").Order(StringComparer.Ordinal)), "Patterns|25|1|4; Puzzle|-|0|0; Units|0|0|4");
            Verify.That(!report.Limitations.Any(l => l.Contains("not used") || l.Contains("لم تُستخدم") || l.Contains("لم تُرسل")), "no word of an ordinary request is called unused or a possible name");
            Verify.That(report.Missing.Count == 0, $"nothing is called impossible: {string.Join(" ", report.Missing)}");
            Verify.That(story.Contains("12.5%") && story.Contains(arabic ? "لا يمكن مقارنة" : "cannot be compared") && story.Contains(arabic ? "لا يوجد طلبة ولا واجبات منشورة" : "no students and no published assignments"), "the rate, and why the sections cannot be compared");
            Verify.That(advice.Contains("Units") && advice.Contains("Patterns") && advice.Contains(arabic ? "0 من 4" : "0 of 4") && advice.Contains(arabic ? "1 من 4" : "1 of 4"), $"the advice names the assignments and their figures: {advice}");
            Verify.That(assignments.Notes.Any(n => n.Contains("Puzzle") && n.Contains(arabic ? "نُشر حين" : "no student was enrolled")), "why one assignment is not counted");
            Verify.That(model.Requests.Count == 0 && report.Narrative.Writing == SmartWriting.Private && !new[] { "12.5", "Units", "Qasimi", "Rana", "Grade 5 A" }.Any(model.Sent.Contains), "a class of four: no figure and no name leaves ORBIT, and the findings stand anyway");
            Verify.That(ReportExport.Excel(report).Length > 1000 && ReportExport.Word(report, null).Length > 1000, "the files are made as before");
        }
        var lone = Made((await Ask(five, Teacher, "Submission rate by section", Plan(Rows("Section", "SubmissionRate")))).Event);
        Verify.That(lone.Tables.Count == 1 && lone.Tables[0].Notes.Any(n => n.Contains("Puzzle")), $"a simple request keeps one table: {string.Join(" ", lone.Tables[0].Notes)}");

        Verify.Section("AI Reports: equal values, empty classes and other teachers");
        var six = TeacherOf("T6");
        var tie = Made((await Ask(six, Teacher, "Which section has the lowest submission rate?", Plan(Rows("Section", "SubmissionRate", "Lowest")))).Event);
        Verify.That(SmartRows(tie.Tables[0], "name", "rate") == "Grade 6 A|50; Grade 6 B|50" && Story(tie).Contains("so none is the highest or the lowest"), $"equal classes have no lowest one: {Story(tie)}");
        var empty = Made((await Ask(TeacherOf("T7"), Teacher, "Which section has the lowest submission rate?", Plan(Rows("Section", "SubmissionRate", "Lowest")))).Event);
        Verify.That(empty.Narrative.Writing == SmartWriting.NoData && Story(empty).Contains("no students and no published assignments") && !Story(empty).Contains("0%"), $"nothing recorded is no zero: {Story(empty)}");
        var own = Made((await Ask(six, Teacher, "Show the submission rate for each assignment", Plan(Rows("Assignment", "SubmissionRate")))).Event);
        Same("a teacher sees the own assignments only", string.Join(" ", own.Tables[0].Rows.Select(r => r.Values["name"]).Order()), "Angles Shapes");
        Same("a request about colleagues is refused as before", (await Ask(six, Teacher, "Submission rate by section and the ranking of the teachers", Plan(Rows("Section", "SubmissionRate"), Gaps(Missing("ranking of the teachers", "NotAllowed"))))).Event.Kind.ToString(), "NotAvailable");
        var offered = Made((await Ask(six, Teacher, "Submission rate by section and by instructor", Plan(Rows("Section", "SubmissionRate"), Gaps(Missing("submission rate by teacher", "NotOffered", ",\"metric\":\"SubmissionRate\",\"rows\":\"Teacher\""))))).Event);
        Verify.That(offered.Tables.Count == 1 && offered.Missing.Count == 1, "the check of a claim opens nothing a teacher may not see");

        Verify.Section("AI Reports: the school and the platform");
        var whole = Made((await Ask(school, School, "Which assignments were submitted least? Compare the sections and recommend steps.", Plan(Rows("Section", "SubmissionRate"), Gaps(Missing("least submitted assignments", "NotOffered"), Missing("recommendations", "NotOffered"))))).Event);
        Console.WriteLine($"--- school\n{Story(whole)}\n{SmartRows(Of(whole, "Assignment")!, "name", "class", "rate")}");
        Verify.That(whole.Missing.Count == 0 && SmartRows(Of(whole, "Assignment")!, "name", "rateCount", "rateTotal") is var all && all.Contains("Forces|6|13") && all.Contains("Fractions|0|6") && all.Contains("Units|0|4"), "the assignments of the whole school, by hand");
        Verify.That(Advice(whole).Contains("0 of 6") && Advice(whole).Contains("Ask the teacher"), $"the advice for a manager: {Advice(whole)}");
        var gone = Made((await Ask(school, School, "Submission rate by section, and why did it fall?", Plan(Rows("Section", "SubmissionRate"), Gaps(Missing("why it fell", "NotOffered"), Missing("attendance", "NotRecorded"))))).Event);
        Verify.That(gone.Missing.Count == 2 && gone.Missing.Any(m => m.Contains("does not record") && m.Contains("attendance")) && gone.Missing.Any(m => m.Contains("why")), $"what is really missing is still said: {string.Join(" ", gone.Missing)}");
        var stand = Made((await Ask(school, School, "Submission rate by section and the salaries", Plan(Rows("Section", "SubmissionRate") + "," + Rows("Teacher", "Assignments"), Gaps(Missing("salaries", "NotRecorded"))))).Event);
        Verify.That(stand.Tables.Count == 1 && stand.Missing.Count == 1, "no other table takes the place of a missing part");
        var (answered, platform) = await Ask(admin, Admin, "Accounts by role, which role is the smallest, and what do you recommend?", Views(View("accounts", "role") + "," + View("accounts", "role"), Gaps(Missing("which role is the smallest", "NotOffered"), Missing("recommendations", "NotOffered"))));
        var roles = Made(answered);
        using (var schema = System.Text.Json.JsonDocument.Parse(platform.Readings[0].Schema!.Json)) Verify.That(!schema.RootElement.GetRawText().Contains("SubmissionRate"), "the platform is offered no measure of a school");
        Console.WriteLine($"--- admin\n{Story(roles)}\nnotices: {string.Join(" | ", roles.Missing)}");
        Verify.That(roles.Tables.Count == 1 && roles.Missing.Count == 0 && System.Text.RegularExpressions.Regex.IsMatch(Advice(roles), @"\d+ of the \d+ records"), $"the platform: one table, no false notice, and advice with a figure: {Advice(roles)}");

        Verify.Section("AI Reports: words that may be sent, and words that may be a name");
        foreach (var name in new[] { "تحسين", "زيادة", "أيهم", "منة", "علية", "وضحى", "مفيدة", "أسماء", "رضا", "Major", "Mark", "Grace", "Hope" })
            Verify.That(!SmartRequestReader.Common.Contains(Orbit.Ai.Text.ArabicText.Normalize(name)) && !SmartRequestReader.Vocabulary.Contains(Orbit.Ai.Text.ArabicText.Normalize(name)), $"{name} can be a name and is never sent");
        var hidden = await Ask(six, Teacher, "Submission rate by section for Zorblat", Plan(Rows("Section", "SubmissionRate")));
        Verify.That(!hidden.Model.Sent.Contains("Zorblat") && Made(hidden.Event).Limitations.Any(l => l.Contains("Zorblat") && l.Contains("could be names")), "an unknown word stays here, and the reader is told which one");
        var invented = Made((await Ask(school, School, "Submission rate by section", Plan(Rows("Section", "SubmissionRate").Replace("}", ",\"limit\":{\"is\":\"Above\",\"value\":0}}")))).Event);
        Verify.That(invented.Missing.Count == 0, "a condition that means nothing is no notice");

        Verify.Section("AI Reports: without an answer of a model");
        foreach (var text in new[] { "Which assignments were submitted least?", "ما الواجبات الأقل تسليما؟", "Submission rate per assignment" })
        {
            var ruled = Made((await Ask(five, Teacher, text)).Event);
            Verify.That(ruled.Tables.Count == 1 && ruled.Tables[0].Rows.Any(r => Equals(r.Values["name"], "Units")), $"the rules know the assignments too: {text} -> {string.Join(", ", ruled.Tables.Select(t => t.Title))}");
        }
    }
}
