using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning.Validation;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>Where the learning service asks <see cref="CurriculumGate"/>: for a new title, for a lesson without a valid check, and for the student's own questions.</summary>
public sealed partial class StudentAiLearningService
{
    /// <summary>What to offer after the last refused request of this web request (the service lives as long as one request). Null when nothing was refused.</summary>
    public TopicGuidance? Guidance { get; private set; }

    // The check of a saved lesson is confirmed once per web request, although one request can write several texts.
    private Guid? _confirmed;

    private static CurriculumPlace PlaceOf(AiLearningSession session) => new(session.CurriculumEditionId, session.GradeCode, session.SubjectCode);

    /// <summary>The words to search the sources for: the student's title and, when it is worded differently, the concept it was checked for.</summary>
    private static string SearchTopic(LearningPage page) => page.State.Topic?.Concept(page.Session.Language) is { } concept && !page.Session.Topic.Contains(concept, StringComparison.OrdinalIgnoreCase)
        ? page.Session.Topic + " " + concept : page.Session.Topic;

    /// <summary>
    /// Null when the topic of this session is part of the curriculum. A saved check counts as long as its rules are the present ones, the title is the same and the
    /// sources that proved it may still be read. Otherwise the topic is checked again, so an old lesson never gets a new text that a new lesson would not get.
    /// </summary>
    private async Task<string?> TopicProblemAsync(AiPrincipal who, AiLearningSession session, LearningState state, CancellationToken ct)
    {
        if (_confirmed == session.Id) return null;
        if (state.Topic is not { Rules: CurriculumGate.Rules } saved || saved.Text != session.Topic || saved.Sources.Count > 0 &&
            !await AnyReadableAsync(who, session, saved.Sources, ct))
        {
            var decision = await CheckedAsync(who, await gate.TopicAsync(who, PlaceOf(session), session.Topic, session.Language, ct), ct);
            if (decision.Check is null) return decision.Status;
            state.Topic = decision.Check;   // saved together with the text it allows
        }
        _confirmed = session.Id;
        return null;
    }

    /// <summary>One remaining source is enough: it teaches the concept by itself.</summary>
    private async Task<bool> AnyReadableAsync(AiPrincipal who, AiLearningSession session, List<LearningSourceStamp> stamps, CancellationToken ct)
    {
        foreach (var stamp in stamps)
            if (await materials.StillReadableAsync(who, session.SubjectCode, session.GradeCode, session.CurriculumEditionId, [(stamp.SourceId, stamp.Version)], ct)) return true;
        return false;
    }

    /// <summary>
    /// Why a question of the student may not be answered in this lesson, or null. A lesson from a textbook answers from its passages and has no other knowledge, so this is
    /// asked where a text is written without one.
    /// </summary>
    /// <param name="always">Also before the lesson has its first text, when it is not known yet how it will be written.</param>
    private async Task<string?> QuestionProblemAsync(AiPrincipal who, LearningPage page, string question, CancellationToken ct, bool always = false)
    {
        if (!always && !page.State.General) return null;
        if (!await quota.TryConsumeAsync(who, EducationalTask.AnswerQuestion, ct)) return "QuotaClosed";
        if (await TopicProblemAsync(who, page.Session, page.State, ct) is { } problem) return problem;
        var read = string.Join('\n', new[] { page.State.Explanation }.Concat(page.State.Tutor?.Steps.Where(x => x.Kind is "Explain" or "Reteach" or "Example").Select(x => x.Text) ?? []));
        var decision = await CheckedAsync(who, await gate.QuestionAsync(who, PlaceOf(page.Session), page.State.Topic!, read, question, page.Session.Language, ct), ct);
        return decision.Status == "Ok" ? null : decision.Status;
    }

    /// <summary>Keeps what to offer the student, and counts a refused request in the usage figures. The text of an accepted one is counted when it is written.</summary>
    private async Task<TopicDecision> CheckedAsync(AiPrincipal who, TopicDecision decision, CancellationToken ct)
    {
        if (decision.Status == "Ok") return decision;
        Guidance = decision.Guidance;
        try { await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, EducationalTask.Explain, decision.Answer, decision.Model, decision.Elapsed, 0, DateTimeOffset.UtcNow), ct); }
        catch (Exception error) when (error is not OperationCanceledException) { log.LogWarning(error, "Student AI usage could not be recorded."); }
        return decision;
    }
}
