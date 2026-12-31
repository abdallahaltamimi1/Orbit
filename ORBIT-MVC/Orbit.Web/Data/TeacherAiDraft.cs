using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>A private, teacher-owned AI document. Sections and source stamps are bounded JSON.</summary>
public sealed class TeacherAiDraft
{
    public Guid Id { get; set; }
    public Guid TeacherUserId { get; set; }
    public Guid? SchoolId { get; set; }
    public Guid CurriculumNodeId { get; set; }
    public Guid CurriculumEditionId { get; set; }
    public Guid? LessonPlanId { get; set; }
    public string GradeCode { get; set; } = "";
    public string SubjectCode { get; set; } = "";
    public string Topic { get; set; } = "";
    /// <summary>
    /// Official: the lesson is a real curriculum Lesson node (<see cref="CurriculumNodeId"/>). Custom: the teacher typed the lesson (and
    /// maybe the unit) because the official list had no match; <see cref="CurriculumNodeId"/> is then the Subject node (it still fixes
    /// the edition, grade and subject). The teacher's own titles live only in this private draft, never in the curriculum tree.
    /// </summary>
    public string LessonSource { get; set; } = "Official";
    /// <summary>The unit title the teacher chose or typed. Null when no unit was given.</summary>
    public string? UnitTitle { get; set; }
    public string Workflow { get; set; } = "Create";
    public string Language { get; set; } = "ar";
    public string Strategy { get; set; } = "direct";
    public string Format { get; set; } = "docx";
    public int DurationMinutes { get; set; } = 45;
    /// <summary>
    /// The class section this Prepare Lesson is for (e.g. "9 - B"), chosen from one of the teacher's own active
    /// <see cref="TeachingAssignment"/> rows - never typed, never any section. Null for an older draft (saved before
    /// this field existed) or a Create Lesson draft, which has no single class in mind. See
    /// <see cref="Ai.TeacherStudio.TeacherStudioService.ResolveAssignmentAsync"/> for how it is validated and set.
    /// </summary>
    public Guid? SectionId { get; set; }
    /// <summary>
    /// When the teacher marked this prepared lesson as actually delivered (a real timestamp they set, never guessed).
    /// Only once this is set can the official export show a real delivery date and a real recorded attendance count
    /// (see <see cref="Ai.TeacherStudio.LessonPreparationTemplate.Values"/>); before that, both stay blank.
    /// </summary>
    public DateTimeOffset? DeliveredAt { get; set; }
    public string SectionsJson { get; set; } = "[]";
    public string SourcesJson { get; set; } = "[]";
    /// <summary>Teacher-editable questions (with their answer key) and learning activities; null until the teacher generates or adds them.
    /// The answer key never leaves the teacher's own pages (see TeacherAssessment).</summary>
    public string? AssessmentJson { get; set; }
    /// <summary>Set while the draft is archived: hidden from the active list, read-only, and not counted against the active-draft limit.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

internal static class TeacherAiDraftConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<TeacherAiDraft>(row =>
        {
            row.ToTable("TeacherStudioDrafts", "ai", table =>
            {
                table.HasCheckConstraint("CK_TeacherStudioDrafts_Workflow", "[Workflow] IN ('Create','Prepare')");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_LessonSource", "[LessonSource] IN ('Official','Custom')");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_Language", "[Language] IN ('ar','en')");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_Format", "[Format] IN ('docx','pptx','pdf')");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_Duration", "[DurationMinutes] BETWEEN 10 AND 240");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_JsonSize", "DATALENGTH([SectionsJson]) <= 131072 AND DATALENGTH([SourcesJson]) <= 32768");
                table.HasCheckConstraint("CK_TeacherStudioDrafts_AssessmentSize", "[AssessmentJson] IS NULL OR DATALENGTH([AssessmentJson]) <= 131072");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.TeacherUserId, x.UpdatedAt });
            row.Property(x => x.Topic).HasMaxLength(200);
            row.Property(x => x.LessonSource).HasMaxLength(8).IsUnicode(false).HasDefaultValue("Official");
            row.Property(x => x.UnitTitle).HasMaxLength(200);
            row.Property(x => x.GradeCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.SubjectCode).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Workflow).HasMaxLength(8).IsUnicode(false);
            row.Property(x => x.Language).HasMaxLength(2).IsUnicode(false);
            row.Property(x => x.Strategy).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Format).HasMaxLength(5).IsUnicode(false);
            row.Property(x => x.SectionsJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.SourcesJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.CreatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.UpdatedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.DeliveredAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.AssessmentJson).HasColumnType("nvarchar(max)");
            row.Property(x => x.ArchivedAt).HasColumnType("datetimeoffset(3)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.TeacherUserId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumNodeId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<AiCurriculumNode>().WithMany().HasForeignKey(x => x.CurriculumEditionId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<LessonPlan>().WithMany().HasForeignKey(x => x.LessonPlanId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<Section>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
