using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Models;

/// <summary>Everything the AI overview page shows. <see cref="Health"/> is null until the admin presses "Check now".</summary>
public sealed record AiOverviewPage(AiConfigurationView Config, IReadOnlyList<FeatureSwitchRow> Features, AiHealthReport? Health,
    AiUsageSummary Usage, IReadOnlyList<AuditRow> Audit);

public sealed record AiQuotaPage(IReadOnlyList<AiQuotaRule> Rules);

public sealed record AiCurriculumPage(IReadOnlyList<CurriculumRow> Rows,
    IReadOnlyDictionary<Guid, IReadOnlyList<ExtractionSourceChoice>> TextbooksBySubject);

/// <summary>A curriculum node an admin can attach a source to, ready for a drop-down (Grade › Subject › ...).</summary>
public sealed record CurriculumChoice(Guid Id, string Path);

public sealed record AiSourcesPage(IReadOnlyList<SourceListRow> Sources, IReadOnlyList<AiIngestionJob> Jobs,
    IReadOnlyList<CurriculumChoice> Choices, IReadOnlyList<CurriculumRow> Curriculum, long MaxUploadBytes);

public sealed class TextbookCreateInput
{
    public Guid? CountryId { get; set; }
    public string? CountryNameAr { get; set; }
    public string? CountryNameEn { get; set; }
    public Guid? CurriculumId { get; set; }
    public string? CurriculumNameAr { get; set; }
    public string? CurriculumNameEn { get; set; }
    public Guid? EditionId { get; set; }
    public string? EditionNameAr { get; set; }
    public string? EditionNameEn { get; set; }
    public Guid? GradeId { get; set; }
    public string? GradeNameAr { get; set; }
    public string? GradeNameEn { get; set; }
    public Guid? SubjectId { get; set; }
    public string? SubjectNameAr { get; set; }
    public string? SubjectNameEn { get; set; }
    public string? Title { get; set; }
    public string? Scope { get; set; }
    public string? Language { get; set; }
    public string? Publisher { get; set; }
    public string? Semester { get; set; }
    public string? BookType { get; set; }
    public bool Confirmed { get; set; }
    public IFormFile? File { get; set; }

    public IReadOnlyList<CurriculumSelection> Path =>
    [
        new(CountryId == Guid.Empty ? null : CountryId, CountryNameAr, CountryNameEn),
        new(CurriculumId == Guid.Empty ? null : CurriculumId, CurriculumNameAr, CurriculumNameEn),
        new(EditionId == Guid.Empty ? null : EditionId, EditionNameAr, EditionNameEn),
        new(GradeId == Guid.Empty ? null : GradeId, GradeNameAr, GradeNameEn),
        new(SubjectId == Guid.Empty ? null : SubjectId, SubjectNameAr, SubjectNameEn)
    ];
}

public sealed record AiSourceDetailsPage(SourceDetails Details, IReadOnlyList<CurriculumChoice> Choices, long MaxUploadBytes,
    IReadOnlyList<ExtractionSummary> Extractions, bool CanExtract);

/// <summary>What the shared "source fields" partial needs: a prefix for unique element ids, the curriculum drop-down, and the source when editing.</summary>
public sealed record SourceFormFields(string IdPrefix, IReadOnlyList<CurriculumChoice> Choices, AiKnowledgeSource? Source);
