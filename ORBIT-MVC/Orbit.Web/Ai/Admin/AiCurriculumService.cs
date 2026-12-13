using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>What the admin types when adding a node. Names are given in both languages because ORBIT is bilingual.</summary>
public sealed record CurriculumNodeInput(Guid? ParentId, string Kind, string Code, string NameAr, string NameEn, int SortOrder);

/// <summary>A wizard choice: an existing node, or the two names needed to create one.</summary>
public sealed record CurriculumSelection(Guid? Id, string? NameAr, string? NameEn);

/// <summary>A node plus where it sits, ready to draw as an indented list.</summary>
public sealed record CurriculumRow(AiCurriculumNode Node, int Depth, string PathEn, string PathAr = "");

/// <summary>
/// Manages the global curriculum tree: Country > Curriculum > Edition > Grade > Subject > Unit > Lesson. Sources attach to a node, and the
/// node's grade and subject codes become the filters the AI engine uses ("answer from Grade 9 Physics").
/// Nodes are never deleted, only deactivated, because sources and history may point at them.
/// </summary>
public sealed partial class AiCurriculumService(OrbitIdentityContext db)
{
    // Each level has one clear parent. This prevents two countries' Grade 9 books from sharing an identity.
    private static readonly Dictionary<string, string?> ParentKindOf = new()
    {
        ["Country"] = null, ["Curriculum"] = "Country", ["Edition"] = "Curriculum",
        ["Grade"] = "Edition", ["Subject"] = "Grade", ["Unit"] = "Subject", ["Lesson"] = "Unit"
    };

    // Codes are used as filter values, so keep them to simple ASCII: "9", "Physics", "unit-1".
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$")]
    private static partial Regex CodePattern();

    /// <summary>The whole tree as a flat list in display order (children directly under their parent).</summary>
    public async Task<IReadOnlyList<CurriculumRow>> ListAsync(CancellationToken ct)
    {
        var nodes = await db.Set<AiCurriculumNode>().AsNoTracking().ToListAsync(ct);
        var rows = new List<CurriculumRow>();
        AddChildren(null, 0, "", "");
        return rows;

        // Both the English and the Arabic path are built, so a page can show the one that matches the reader's language.
        void AddChildren(Guid? parentId, int depth, string parentPath, string parentPathAr)
        {
            foreach (var node in nodes.Where(n => n.ParentId == parentId).OrderBy(n => n.SortOrder).ThenBy(n => n.Code))
            {
                var path = parentPath.Length == 0 ? node.NameEn : $"{parentPath} › {node.NameEn}";
                var pathAr = parentPathAr.Length == 0 ? node.NameAr : $"{parentPathAr} › {node.NameAr}";
                rows.Add(new CurriculumRow(node, depth, path, pathAr));
                AddChildren(node.Id, depth + 1, path, pathAr);
            }
        }
    }

    public async Task<AiAdminResult> AddAsync(Guid adminId, CurriculumNodeInput input, CancellationToken ct)
    {
        var kind = input.Kind?.Trim() ?? "";
        if (!ParentKindOf.TryGetValue(kind, out var requiredParentKind)) return AiAdminResult.Fail("Error.Curriculum.Kind");
        var problem = CheckTexts(input.Code, input.NameAr, input.NameEn, input.SortOrder);
        if (problem is not null) return AiAdminResult.Fail(problem);

        var parent = input.ParentId is null ? null
            : await db.Set<AiCurriculumNode>().SingleOrDefaultAsync(x => x.Id == input.ParentId, ct);
        if (requiredParentKind is null && input.ParentId is not null) return AiAdminResult.Fail("Error.Curriculum.Parent");
        if (requiredParentKind is not null && (parent is null || parent.Kind != requiredParentKind || !parent.IsActive))
            return AiAdminResult.Fail("Error.Curriculum.Parent");

        var code = input.Code.Trim();
        if (await db.Set<AiCurriculumNode>().AnyAsync(x => x.ParentId == input.ParentId && x.Code == code, ct))
            return AiAdminResult.Fail("Error.Curriculum.DuplicateCode");

        var now = DateTimeOffset.UtcNow;
        var node = new AiCurriculumNode
        {
            Id = Guid.NewGuid(), ParentId = input.ParentId, Kind = kind, Code = code, NameAr = input.NameAr.Trim(),
            NameEn = input.NameEn.Trim(), SortOrder = input.SortOrder, IsActive = true, CreatedAt = now, UpdatedAt = now
        };
        db.Add(node);
        AiAdminAudit.Record(db, adminId, "CurriculumAdded", "Curriculum", node.Id.ToString(), $"{kind} {code}");
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success(node.Id.ToString());
    }

    /// <summary>Manual unit and lesson forms ask for names; the internal code and order are generated here.</summary>
    public async Task<AiAdminResult> AddWithSuggestedCodeAsync(Guid adminId, CurriculumNodeInput input, CancellationToken ct)
    {
        var siblings = await db.Set<AiCurriculumNode>().Where(node => node.ParentId == input.ParentId).ToListAsync(ct);
        if (siblings.Any(node => node.Kind == input.Kind &&
            (string.Equals(node.NameAr, input.NameAr?.Trim(), StringComparison.OrdinalIgnoreCase) ||
             string.Equals(node.NameEn, input.NameEn?.Trim(), StringComparison.OrdinalIgnoreCase))))
            return AiAdminResult.Fail("Error.Curriculum.DuplicateCode");
        var code = SuggestedCode(input.Kind, input.NameEn ?? "");
        var baseCode = code;
        var suffix = 2;
        while (siblings.Any(node => string.Equals(node.Code, code, StringComparison.OrdinalIgnoreCase)))
            code = $"{baseCode[..Math.Min(baseCode.Length, 36)]}-{suffix++}";
        var order = siblings.Count == 0 ? 0 : Math.Min(9999, siblings.Max(node => node.SortOrder) + 1);
        return await AddAsync(adminId, input with { Code = code, SortOrder = order }, ct);
    }

    /// <summary>Reuses the selected path and creates only missing nodes after the admin confirms the wizard review.</summary>
    public async Task<AiAdminResult> EnsureTextbookSubjectAsync(Guid adminId, IReadOnlyList<CurriculumSelection> selections, CancellationToken ct)
    {
        string[] kinds = ["Country", "Curriculum", "Edition", "Grade", "Subject"];
        if (selections.Count != kinds.Length) return AiAdminResult.Fail("Error.Curriculum.Parent");

        // Keep this tree update atomic. A source upload happens after commit, when the ingestion worker can see every node.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        Guid? parentId = null;
        for (var index = 0; index < kinds.Length; index++)
        {
            var choice = selections[index];
            var kind = kinds[index];
            var siblings = await db.Set<AiCurriculumNode>().Where(node => node.ParentId == parentId).ToListAsync(ct);
            if (choice.Id is { } existingId)
            {
                var selected = siblings.SingleOrDefault(node => node.Id == existingId && node.Kind == kind && node.IsActive);
                if (selected is null) return AiAdminResult.Fail("Error.Curriculum.Parent");
                parentId = selected.Id;
                continue;
            }

            var nameAr = choice.NameAr?.Trim();
            var nameEn = choice.NameEn?.Trim();
            if (string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn))
                return AiAdminResult.Fail("Error.Curriculum.Names");
            var reused = siblings.FirstOrDefault(node => node.Kind == kind && node.IsActive &&
                string.Equals(node.NameAr, nameAr, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(node.NameEn, nameEn, StringComparison.OrdinalIgnoreCase));
            if (reused is not null) { parentId = reused.Id; continue; }
            if (siblings.Any(node => node.Kind == kind &&
                (string.Equals(node.NameAr, nameAr, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(node.NameEn, nameEn, StringComparison.OrdinalIgnoreCase))))
                return AiAdminResult.Fail("Error.Curriculum.DuplicateCode");

            var code = SuggestedCode(kind, nameEn);
            var baseCode = code;
            var suffix = 2;
            while (siblings.Any(node => string.Equals(node.Code, code, StringComparison.OrdinalIgnoreCase)))
                code = $"{baseCode[..Math.Min(baseCode.Length, 36)]}-{suffix++}";
            var order = siblings.Count == 0 ? 0 : Math.Min(9999, siblings.Max(node => node.SortOrder) + 1);
            var added = await AddAsync(adminId, new CurriculumNodeInput(parentId, kind, code, nameAr, nameEn, order), ct);
            if (!added.Ok) return added;
            parentId = Guid.Parse(added.Value!);
        }
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success(parentId!.Value.ToString());
    }

    private static string SuggestedCode(string kind, string name)
    {
        // Grade codes are often digits ("Grade 9" → "9"); all other codes come from the English name.
        var grade = kind == "Grade" ? Regex.Match(name, @"\d+").Value : "";
        var code = grade.Length > 0 ? grade : Regex.Replace(name.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return code.Length == 0 ? "item" : code[..Math.Min(code.Length, 40)];
    }

    /// <summary>Changes names and order. The code never changes: sources already carry a copy of it as their filter value.</summary>
    public async Task<AiAdminResult> UpdateAsync(Guid adminId, Guid id, string nameAr, string nameEn, int sortOrder, CancellationToken ct)
    {
        var problem = CheckTexts("x", nameAr, nameEn, sortOrder);
        if (problem is not null) return AiAdminResult.Fail(problem);
        var node = await db.Set<AiCurriculumNode>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (node is null) return AiAdminResult.Fail("Error.NotFound");

        node.NameAr = nameAr.Trim();
        node.NameEn = nameEn.Trim();
        node.SortOrder = sortOrder;
        node.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, "CurriculumEdited", "Curriculum", id.ToString(), $"{node.Kind} {node.Code}");
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success();
    }

    public async Task<AiAdminResult> SetActiveAsync(Guid adminId, Guid id, bool active, CancellationToken ct)
    {
        var node = await db.Set<AiCurriculumNode>().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (node is null) return AiAdminResult.Fail("Error.NotFound");

        if (active && node.ParentId is not null &&
            !await db.Set<AiCurriculumNode>().AnyAsync(x => x.Id == node.ParentId && x.IsActive, ct))
            return AiAdminResult.Fail("Error.Curriculum.ParentInactive");
        // Deactivating a branch node with live children would leave them hanging; ask the admin to do it bottom-up.
        if (!active && await db.Set<AiCurriculumNode>().AnyAsync(x => x.ParentId == id && x.IsActive, ct))
            return AiAdminResult.Fail("Error.Curriculum.HasActiveChildren");

        node.IsActive = active;
        node.UpdatedAt = DateTimeOffset.UtcNow;
        AiAdminAudit.Record(db, adminId, active ? "CurriculumActivated" : "CurriculumDeactivated", "Curriculum", id.ToString(), $"{node.Kind} {node.Code}");
        await db.SaveChangesAsync(ct);
        return AiAdminResult.Success();
    }

    /// <summary>
    /// Resolves a node into the grade, subject and edition identity stored on a knowledge source.
    /// Works for a Subject, Unit or Lesson node (a Grade alone is too broad to attach a book to). Returns null when the
    /// node is missing, inactive, or has no grade/subject above it.
    /// </summary>
    public async Task<(string GradeCode, string SubjectCode, Guid EditionId)?> ResolveIdentityAsync(Guid nodeId, CancellationToken ct)
    {
        var nodes = await db.Set<AiCurriculumNode>().AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        if (!nodes.TryGetValue(nodeId, out var node) || !node.IsActive || node.Kind == "Grade") return null;

        AiCurriculumNode? subject = null, grade = null, edition = null;
        for (var current = node; current is not null; current = current.ParentId is { } p ? nodes.GetValueOrDefault(p) : null)
        {
            if (current.Kind == "Subject") subject = current;
            if (current.Kind == "Grade") grade = current;
            if (current.Kind == "Edition") edition = current;
        }
        return subject is null || grade is null || edition is null ? null : (grade.Code, subject.Code, edition.Id);
    }

    // Kept for existing callers that only display the grade and subject. Retrieval uses the edition id as well.
    public async Task<(string GradeCode, string SubjectCode)?> ResolveSubjectAsync(Guid nodeId, CancellationToken ct)
    {
        var identity = await ResolveIdentityAsync(nodeId, ct);
        return identity is null ? null : (identity.Value.GradeCode, identity.Value.SubjectCode);
    }

    /// <summary>
    /// The title of the curriculum Unit a Lesson node belongs to (walking up from the Lesson until a Unit-kind ancestor is found), in the
    /// requested language. Null for a node with no Unit ancestor (for example a Subject node, used by a custom lesson) - the Prepare Lesson
    /// page then falls back to the teacher's own typed unit title, if any.
    /// </summary>
    public async Task<string?> ResolveUnitTitleAsync(Guid nodeId, bool arabic, CancellationToken ct)
    {
        var nodes = await db.Set<AiCurriculumNode>().AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        if (!nodes.TryGetValue(nodeId, out var node)) return null;
        for (var current = node; current is not null; current = current.ParentId is { } p ? nodes.GetValueOrDefault(p) : null)
            if (current.Kind == "Unit") return arabic ? current.NameAr : current.NameEn;
        return null;
    }

    private static string? CheckTexts(string? code, string? nameAr, string? nameEn, int sortOrder)
    {
        if (code is null || !CodePattern().IsMatch(code.Trim())) return "Error.Curriculum.Code";
        if (string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn) || nameAr.Trim().Length > 160 || nameEn.Trim().Length > 160)
            return "Error.Curriculum.Names";
        if (sortOrder is < 0 or > 9999) return "Error.Curriculum.Order";
        return null;
    }
}
