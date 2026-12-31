using Orbit.Ai.Knowledge;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning.General;

namespace Orbit.Web.Ai.Materials;

/// <summary>One answer with the sources it comes from: the school's material, or ORBIT's curriculum. The two are never written into one text.</summary>
public sealed record MaterialAnswerPart(bool School, string Text, IReadOnlyList<Citation> Citations);
public sealed record MaterialAnswer(string Status, IReadOnlyList<MaterialAnswerPart> Parts, IReadOnlyList<SourceDifference> Differences)
{
    public static MaterialAnswer Refused(string status) => new(status, [], []);
}

/// <summary>
/// A question of a student or a teacher about the learning materials of one subject and grade. The school's material answers first. ORBIT's curriculum answers only
/// when the material does not have it and the school allows that, or as a second, separate answer when both sources disagree. The question is not stored.
/// </summary>
public sealed class MaterialQuestions(SchoolMaterialSources materials, SourceComparison comparison, IKnowledgeStore knowledge, RagService engine, StudentGeneralWriter hosted,
    ChatCapacity capacity, IAiQuotaPolicy quota, IAiUsageConfirmation confirmation, IAiUsageLog usage, ILogger<MaterialQuestions> log)
{
    public const int MinLength = 2, MaxLength = 500;
    private const EducationalTask Task = EducationalTask.AnswerQuestion;

    /// <param name="subjectId">The school subject and grade of the materials, as the page offered them. They only choose among what this person may read.</param>
    public async Task<MaterialAnswer> AskAsync(AiPrincipal who, Guid subjectId, Guid gradeId, string? question, CancellationToken ct)
    {
        var text = (question ?? "").Trim();
        if (who.Role is not (AiRole.Student or AiRole.Teacher) || text.Length is < MinLength or > MaxLength || !text.Any(char.IsLetter)) return MaterialAnswer.Refused("Invalid");
        var chosen = (await materials.ReadableAsync(who, ct)).Where(x => x.Place!.SubjectId == subjectId.ToString() && x.Place.GradeId == gradeId.ToString()).ToList();
        if (chosen.Count == 0) return MaterialAnswer.Refused("NoMaterial");
        if (!capacity.TryEnter()) return MaterialAnswer.Refused("Busy");
        try
        {
            if (!await quota.TryConsumeAsync(who, Task, ct)) return MaterialAnswer.Refused("QuotaClosed");
            var answer = await AnswerAsync(who, chosen, text, ct);
            // Charged once per question, after a verified answer, also when both sources had to answer.
            if (answer.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, Task, CancellationToken.None);
            return answer;
        }
        finally { capacity.Leave(); }
    }

    private async Task<MaterialAnswer> AnswerAsync(AiPrincipal who, IReadOnlyList<KnowledgeSource> chosen, string question, CancellationToken ct)
    {
        var plan = await materials.PlanAsync(who, chosen, ct);
        var arabic = ArabicText.ContainsArabic(question);
        var request = new AiRequest(who, Task, question, Subject: chosen[0].Subject, GradeLevel: chosen[0].GradeLevel, ResponseLanguage: arabic ? "ar" : "en");
        var own = await RecordedAsync(who, await engine.AskAsync(plan.FromSchool(request), ct), ct);
        if (IsAnswer(own))
        {
            MaterialAnswerPart school = new(true, own.Text, Cited(own));
            if (!plan.OrbitAllowed || await OrbitSourcesAsync(who, chosen[0], ct) is not { Count: > 0 } books) return new("Ok", [school], []);
            var differences = await comparison.FindAsync(own.Text, NamedSource.Of(own.Citations), question, new RetrievalFilter(who, SourceIds: books), ct);
            if (differences.Count == 0) return new("Ok", [school], []);
            return new("Ok", await FromOrbitAsync(who, request, books, ct) is { } second && IsAnswer(second) ? [school, new(false, second.Text, Cited(second))] : [school], differences);
        }
        // Only "the material does not have it" lets another source answer. A refused or failed answer is reported as what it is.
        if (!SchoolMaterialSources.NotCovered(own)) return MaterialAnswer.Refused(own.Status == AnswerStatus.Grounded ? "NotVerified" : own.Code);
        if (!plan.OrbitAllowed) return MaterialAnswer.Refused(SchoolMaterialSources.NotInMaterials);
        var orbit = await OrbitSourcesAsync(who, chosen[0], ct) is { Count: > 0 } found ? await FromOrbitAsync(who, request, found, ct) : null;
        if (orbit is null || SchoolMaterialSources.NotCovered(orbit)) return MaterialAnswer.Refused("NotCovered");
        return IsAnswer(orbit) ? new("Ok", [new(false, orbit.Text, Cited(orbit))], []) : MaterialAnswer.Refused(orbit.Status == AnswerStatus.Grounded ? "NotVerified" : orbit.Code);
    }

    private static bool IsAnswer(AiAnswer answer) => answer.Status == AnswerStatus.Grounded && answer.Citations.Any(x => x.Cited);
    private static IReadOnlyList<Citation> Cited(AiAnswer answer) => [.. answer.Citations.Where(x => x.Cited)];

    /// <summary>ORBIT's approved sources of the same subject and grade.</summary>
    private async Task<IReadOnlyList<string>> OrbitSourcesAsync(AiPrincipal who, KnowledgeSource material, CancellationToken ct) =>
        [.. (await knowledge.GetReadableSourcesAsync(new RetrievalFilter(who, GlobalOnly: true), ct))
            .Where(source => SchoolMaterialSources.IsFor(source, material.Subject, material.GradeLevel)).Select(source => source.Id)];

    /// <summary>The same question to ORBIT's curriculum. Nothing of the school is in this request. Null when no book may be used for it.</summary>
    private async Task<AiAnswer?> FromOrbitAsync(AiPrincipal who, AiRequest request, IReadOnlyList<string> books, CancellationToken ct)
    {
        if (hosted.Hosted(Task))
        {
            if (!hosted.MayUse(who, Task)) return null;
            if (await hosted.SendableSourcesAsync(ct) is { } sendable) books = [.. books.Where(id => sendable.Contains(id, StringComparer.OrdinalIgnoreCase))];
        }
        return books.Count == 0 ? null : await RecordedAsync(who, await engine.AskAsync(request with { SourceIds = books, ChosenSources = true, GlobalOnly = true, SingleEdition = true }, ct), ct);
    }

    private async Task<AiAnswer> RecordedAsync(AiPrincipal who, AiAnswer answer, CancellationToken ct)
    {
        try { await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, Task, answer.Status, answer.Model, answer.Elapsed, answer.Citations.Count, DateTimeOffset.UtcNow), ct); }
        catch (Exception error) when (error is not OperationCanceledException) { log.LogWarning(error, "AI usage of a material question could not be recorded."); }
        return answer;
    }
}
