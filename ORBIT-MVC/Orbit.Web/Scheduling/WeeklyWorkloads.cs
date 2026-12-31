using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Areas.School.Models.AcademicYears;
using Orbit.Web.Data;

namespace Orbit.Web.Scheduling;

public sealed record GradeWork(Guid GradeId, Guid SubjectId, int? Periods);
public sealed record TeacherWork(Guid TeacherId, int? MaxPerWeek);
public sealed record WorkloadChanges(string Version, List<GradeWork> Grades, List<TeacherWork> Teachers, bool ReplaceExceptions = false);

/// <summary>School-year data shared by the matrix, the Excel templates and the save checks.</summary>
public sealed record WorkloadCatalog(Dictionary<Guid, string> Grades, Dictionary<Guid, string> Specializations, string Version)
{
    public static async Task<WorkloadCatalog> ReadAsync(OrbitIdentityContext db, Guid schoolId, Guid yearId,
        SchoolFacts facts, List<SchedulingRequirement> needs, CancellationToken ct)
    {
        // Allow preparation even before the school creates a grade's first section.
        var grades = await db.Set<Grade>().AsNoTracking().Where(g => g.SchoolId == schoolId && g.Status == "Active")
            .OrderBy(g => g.NumericLevel).ThenBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new { g.Id, g.Name }).ToListAsync(ct);
        var primary = await (from roster in db.Set<SchoolTeacher>().AsNoTracking()
                             join person in db.Set<TeacherRecord>() on roster.TeacherId equals person.Id
                             join entry in db.Set<SubjectCatalogEntry>() on person.PrimarySubjectId equals entry.Id
                             where roster.SchoolId == schoolId
                             select new { roster.Id, entry.NameAr, entry.NameEn }).ToListAsync(ct);

        // A second director must not overwrite a newer workload or a changed roster from an old open tab.
        var snapshot = new
        {
            schoolId, yearId, facts.Week.Open,
            Grades = grades.Select(g => g.Id),
            Subjects = facts.Subjects.Keys.Order(),
            Sections = facts.Sections.Values.OrderBy(s => s.Id).Select(s => new { s.Id, s.GradeId }),
            Assignments = facts.Assignments.Values.OrderBy(a => a.Id).Select(a => new { a.Id, a.SubjectId, a.TeacherId, a.SectionId }),
            Teachers = facts.Teachers.Values.OrderBy(t => t.Id).Select(t => new { t.Id, t.Active, t.MaxPerWeek }),
            Needs = needs.OrderBy(n => n.Id).Select(n => new { n.Id, n.GradeId, n.SectionId, n.SubjectId, n.Periods })
        };
        string version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
        return new(grades.ToDictionary(g => g.Id, g => AcademicLabels.Grade(g.Name)),
            primary.ToDictionary(t => t.Id, t => ServerText.Say(t.NameAr ?? t.NameEn, t.NameEn)), version);
    }
}

/// <summary>Called under the controller's school lock and transaction. Validate the entire batch before making any edits.</summary>
public static class WeeklyWorkloads
{
    public static async Task<PlanOutcome> SaveAsync(OrbitIdentityContext db, Guid schoolId, Guid yearId, WorkloadChanges input, CancellationToken ct)
    {
        if (input?.Grades is null || input.Teachers is null || input.Grades.Any(g => g is null) || input.Teachers.Any(t => t is null))
            return Invalid();
        var facts = await new SchedulingStore(db).ReadAsync(schoolId, yearId, ct);
        var needs = await db.Set<SchedulingRequirement>().Where(n => n.SchoolId == schoolId && n.AcademicYearId == yearId).ToListAsync(ct);
        var catalog = await WorkloadCatalog.ReadAsync(db, schoolId, yearId, facts, needs, ct);
        if (input.Version != catalog.Version)
            return new(409, ServerText.Say("تغيّرت بيانات المدرسة. أعد تحميل الصفحة قبل الحفظ.", "School data changed. Reload the page before saving."), Code: "WorkloadChanged");

        if (input.Grades.Any(g => !catalog.Grades.ContainsKey(g.GradeId) || !facts.Subjects.ContainsKey(g.SubjectId) || g.Periods is < 0 or > WeekGrid.Slots) ||
            input.Teachers.Any(t => facts.Teachers.GetValueOrDefault(t.TeacherId) is not { Active: true } || t.MaxPerWeek is < 1 or > WeekGrid.Slots) ||
            input.Grades.DistinctBy(g => (g.GradeId, g.SubjectId)).Count() != input.Grades.Count ||
            input.Teachers.DistinctBy(t => t.TeacherId).Count() != input.Teachers.Count)
            return Invalid();

        var active = needs.Where(n => facts.Subjects.ContainsKey(n.SubjectId) &&
            (n.SectionId is null || facts.Sections.GetValueOrDefault(n.SectionId.Value)?.GradeId == n.GradeId)).ToList();
        var changes = input.Grades.ToDictionary(g => (g.GradeId, g.SubjectId));
        var affected = active.Where(n => changes.ContainsKey((n.GradeId, n.SubjectId))).ToList();
        if (!input.ReplaceExceptions && affected.Any(n => n.SectionId != null && n.Periods != changes[(n.GradeId, n.SubjectId)].Periods))
            return new(409, ServerText.Say("أكّد تطبيق النصاب على كل الشعب.", "Confirm applying the workload to all sections."));

        var defaults = active.Where(n => n.SectionId == null).ToDictionary(n => (n.GradeId, n.SubjectId), n => (int)n.Periods);
        foreach (var g in input.Grades) defaults[(g.GradeId, g.SubjectId)] = g.Periods ?? 0;
        var totals = defaults.GroupBy(x => x.Key.GradeId).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var changedGrades = input.Grades.Select(x => x.GradeId).ToHashSet();
        var sectionTotals = facts.Sections.Values.Where(s => changedGrades.Contains(s.GradeId))
            .ToDictionary(s => s.Id, s => totals[s.GradeId]);
        foreach (var n in active)
        {
            if (n.SectionId is not { } id || !sectionTotals.ContainsKey(id) || changes.ContainsKey((n.GradeId, n.SubjectId))) continue;
            sectionTotals[id] += n.Periods - defaults.GetValueOrDefault((n.GradeId, n.SubjectId));
        }
        if (changedGrades.Any(id => totals[id] > facts.Week.OpenCount) || sectionTotals.Values.Any(n => n > facts.Week.OpenCount))
            return new(422, ServerText.Say("مجموع الحصص يتجاوز سعة الأسبوع لصف أو شعبة.", "A grade or section exceeds the school week."));

        // The grade row supplies every section. Keep existing exception IDs and other settings in sync on explicit edits.
        var rows = affected.ToLookup(n => (n.GradeId, n.SubjectId));
        foreach (var g in input.Grades)
        {
            var existing = rows[(g.GradeId, g.SubjectId)];
            if (g.Periods is null) { db.RemoveRange(existing); continue; }
            if (!existing.Any(n => n.SectionId == null))
                db.Add(new SchedulingRequirement { Id = Guid.NewGuid(), SchoolId = schoolId, AcademicYearId = yearId,
                    GradeId = g.GradeId, SubjectId = g.SubjectId, Periods = (byte)g.Periods });
            foreach (var n in existing)
            {
                n.Periods = (byte)g.Periods;
                // Existing room counts cannot exceed the new weekly count under the database constraint.
                if (n.ResourcePeriods > n.Periods) n.ResourcePeriods = n.Periods;
                if (n.Periods == 0) n.ResourceId = null;
            }
        }
        var limits = await db.Set<SchedulingTeacher>().Where(t => t.SchoolId == schoolId && t.AcademicYearId == yearId)
            .ToDictionaryAsync(t => t.SchoolTeacherId, ct);
        foreach (var t in input.Teachers)
        {
            if (!limits.TryGetValue(t.TeacherId, out var row))
            {
                if (t.MaxPerWeek is null) continue;
                db.Add(row = new SchedulingTeacher { SchoolId = schoolId, AcademicYearId = yearId, SchoolTeacherId = t.TeacherId });
            }
            row.MaxPerWeek = (byte?)t.MaxPerWeek;
        }
        await db.SaveChangesAsync(ct);
        return PlanOutcome.Ok;
    }

    private static PlanOutcome Invalid() => new(400, ServerText.Say(
        "تحقق من الصفوف والمواد والمعلمين والقيم المدخلة.", "Check the grades, subjects, teachers and entered values."));
}

