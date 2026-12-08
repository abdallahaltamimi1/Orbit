namespace Orbit.Web.Ai.Admin;

// ------------------------------------------------------------------------------------------------------------------
// The shapes used by "Curriculum extraction": reading a textbook's table of contents and proposing its units and lessons.
// They are plain classes because the proposal is stored as JSON (AiCurriculumExtraction.DraftJson) and edited on the
// admin review page, which posts the same JSON back.
// ------------------------------------------------------------------------------------------------------------------

/// <summary>One lesson of the proposed hierarchy. Titles are kept exactly as printed in the book.</summary>
public sealed class ExtractedLesson
{
    /// <summary>A short id that only identifies the row while the admin edits it. It is not stored in the curriculum.</summary>
    public string Key { get; set; } = "";
    public string TitleAr { get; set; } = "";
    public string TitleEn { get; set; } = "";
    /// <summary>Printed page numbers from the table of contents. Null when the book does not show them.</summary>
    public int? PageStart { get; set; }
    public int? PageEnd { get; set; }
    /// <summary>Set by the server (never trusted from the page): the curriculum lesson that already has this title, if any.</summary>
    public Guid? ExistingNodeId { get; set; }
}

public sealed class ExtractedUnit
{
    public string Key { get; set; } = "";
    public string TitleAr { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public int? PageStart { get; set; }
    public int? PageEnd { get; set; }
    public Guid? ExistingNodeId { get; set; }
    public List<ExtractedLesson> Lessons { get; set; } = [];
}

public sealed class ExtractedCurriculum
{
    public List<ExtractedUnit> Units { get; set; } = [];
}

/// <summary>The kind of entry found in a table of contents.</summary>
public enum TocKind { Unit, Lesson }

/// <summary>What the model may call a printed line: skip it, or treat it as a unit or a lesson.</summary>
public enum TocRole { Skip, Unit, Lesson }

/// <summary>One printed line of the table of contents ("title ... page"), numbered from 1 in printed order.</summary>
public sealed record TocLine(int Number, string Title, int Page);

/// <summary>One line of the table of contents: what it is, its printed title, and the printed page next to it.</summary>
public sealed record TocEntry(TocKind Kind, string Title, int? Page, int? PageEnd = null);

/// <summary>The text of the table of contents, cleaned of the overlap between neighbouring chunks, and the pages it was read from.</summary>
public sealed record TocText(string Text, int FirstPdfPage, int LastPdfPage);

/// <summary>One stored chunk of a book, reduced to what table-of-contents detection needs.</summary>
public sealed record BookChunk(int Ordinal, int PageStart, int PageEnd, string Text);
