using Orbit.Web.Data;
using Orbit.Web.Ai.Admin;

namespace Orbit.Web.Areas.School.Models;

/// <summary>
/// A curriculum item a school source can be attached to, with its path in both languages
/// (Country › Curriculum › Edition › Grade › Subject › Unit › Lesson) so each page shows the reader's own language.
/// </summary>
public sealed record SchoolAiChoice(Guid Id, string PathEn, string PathAr);

/// <summary>The knowledge base page: this school's sources, the processing queue and the form choices.</summary>
public sealed record SchoolKnowledgePage(Guid SchoolId, IReadOnlyList<SourceListRow> Sources, IReadOnlyList<SourceListRow> AllSources,
    string? KindFilter, IReadOnlyList<AiIngestionJob> Jobs, IReadOnlyList<SchoolAiChoice> Choices, long MaxUploadBytes)
{
    public SchoolMaterialsPage? Materials { get; init; }
}

/// <summary>One source: details, versions with their review workflow, processing history and recent activity.</summary>
public sealed record SchoolSourceDetailsPage(Guid SchoolId, SourceDetails Details, IReadOnlyList<SchoolAiChoice> Choices, long MaxUploadBytes,
    SchoolMaterialFields? Material = null);

/// <summary>The school's own learning materials: their places, the processing queue, the form choices and the school's decision about how AI uses them.</summary>
public sealed record SchoolMaterialsPage(Guid SchoolId, IReadOnlyList<SourceListRow> Sources, IReadOnlyDictionary<string, MaterialPlaceView> Places,
    IReadOnlyList<AiIngestionJob> Jobs, MaterialChoices Choices, SchoolMaterialSettings Settings, long MaxUploadBytes);

/// <summary>What the material fields need: an id prefix, the choices and (when editing) the material with its place.</summary>
public sealed record SchoolMaterialFields(string IdPrefix, MaterialChoices Choices, AiKnowledgeSource? Source, MaterialPlaceView? Place);

/// <summary>What the audience partial needs: an id prefix, the current choice and whether the classification suggests a starting choice (add form).</summary>
public sealed record SchoolAudienceFields(string IdPrefix, Orbit.Ai.Knowledge.SourceAudience Selected, bool SuggestFromKind);

/// <summary>What the shared "source fields" partial needs: an id prefix, the curriculum choices and (when editing) the source.</summary>
public sealed record SchoolSourceFormFields(string IdPrefix, IReadOnlyList<SchoolAiChoice> Choices, AiKnowledgeSource? Source);
