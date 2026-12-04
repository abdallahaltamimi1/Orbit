using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Models;

/// <summary>Everything the AI overview page shows. <see cref="Health"/> is null until the admin presses "Check now".</summary>
public sealed record AiOverviewPage(AiConfigurationView Config, IReadOnlyList<FeatureSwitchRow> Features, AiHealthReport? Health,
    AiUsageSummary Usage, IReadOnlyList<AuditRow> Audit);

public sealed record AiQuotaPage(IReadOnlyList<AiQuotaRule> Rules);

public sealed record AiCurriculumPage(IReadOnlyList<CurriculumRow> Rows);

/// <summary>A curriculum node an admin can attach a source to, ready for a drop-down (Grade › Subject › ...).</summary>
public sealed record CurriculumChoice(Guid Id, string Path);

public sealed record AiSourcesPage(IReadOnlyList<SourceListRow> Sources, IReadOnlyList<AiIngestionJob> Jobs, IReadOnlyList<CurriculumChoice> Choices, long MaxUploadBytes);

public sealed record AiSourceDetailsPage(SourceDetails Details, IReadOnlyList<CurriculumChoice> Choices, long MaxUploadBytes);

/// <summary>What the shared "source fields" partial needs: a prefix for unique element ids, the curriculum drop-down, and the source when editing.</summary>
public sealed record SourceFormFields(string IdPrefix, IReadOnlyList<CurriculumChoice> Choices, AiKnowledgeSource? Source);
