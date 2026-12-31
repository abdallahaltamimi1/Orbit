using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Xunit;

namespace Orbit.Ai.Tests;

/// <summary>The engine's own rules for a school's learning material: whose class it is, and that it stays with the local model.</summary>
public class SchoolMaterialTests
{
    private const string Text = "Force equals mass multiplied by acceleration, and force is measured in newtons in this course.";
    private static readonly MaterialPlace WholeGrade = new("physics", "g9", "2026", []);
    private static readonly MaterialPlace OneClass = WholeGrade with { SectionIds = ["9A"] };

    private static KnowledgeSource Material(MaterialPlace place, SourceAudience audience = SourceAudienceDefaults.All)
    {
        var source = T.Source("m", "en", SourceScope.School, "schoolA", audience: audience);
        source.Place = place;
        return source;
    }

    [Theory]
    [InlineData("2026", "g9", "9A", true, true)]
    [InlineData("2026", "g9", "9B", true, false)]
    [InlineData("2026", "g10", "10A", false, false)]
    [InlineData("2025", "g9", "9A", false, false)]
    public void A_student_reads_only_the_material_of_the_own_class(string year, string grade, string section, bool wholeGrade, bool oneClass)
    {
        ClassMembership[] classes = [new(year, grade, section)];
        Assert.Equal(wholeGrade, AccessPolicy.CanRead(T.Student, Material(WholeGrade), classes: classes));
        Assert.Equal(oneClass, AccessPolicy.CanRead(T.Student, Material(OneClass), classes: classes));
        Assert.False(AccessPolicy.CanRead(T.StudentB, Material(WholeGrade), classes: classes));
        Assert.False(AccessPolicy.CanRead(T.Student, Material(WholeGrade, SourceAudience.Teachers), classes: classes));
    }

    [Fact] public void A_teacher_must_teach_the_subject_in_the_class()
    {
        Assert.True(AccessPolicy.CanRead(T.Teacher, Material(OneClass), classes: [new("2026", "g9", "9A", "physics")]));
        Assert.False(AccessPolicy.CanRead(T.Teacher, Material(OneClass), classes: [new("2026", "g9", "9A", "chemistry")]));
        Assert.False(AccessPolicy.CanRead(T.Teacher, Material(OneClass), classes: [new("2026", "g9", "9B", "physics")]));
    }

    [Fact] public void Without_known_classes_the_material_stays_closed()
    {
        Assert.False(AccessPolicy.CanRead(T.Student, Material(WholeGrade)));
        Assert.False(AccessPolicy.CanRead(T.Teacher, Material(WholeGrade), classes: []));
        Assert.False(AccessPolicy.CanRead(T.Admin, Material(WholeGrade)));
        Assert.True(AccessPolicy.CanRead(T.SchoolAdminA, Material(WholeGrade)));
    }

    private static async Task<(RagService Engine, FakeChat Hosted, FakeChat Local)> EngineAsync(bool withLocal)
    {
        var (_, retriever, _) = await T.SeedAsync("phys", Text);
        FakeChat hosted = new() { IsLocal = false, Reply = _ => Text + " [S1]" }, local = new() { Reply = _ => Text + " [S1]" };
        var options = T.Opts(o => { o.Providers.HostedTextbookTransmissionApproved = true; o.Providers.HostedUserTextApproved = true; });
        var inside = withLocal ? new RagService(retriever, local, options, NullLogger<RagService>.Instance) : null;
        return (new RagService(retriever, hosted, options, NullLogger<RagService>.Instance, localEngine: inside), hosted, local);
    }

    private static readonly AiRequest Question = new(T.Student, EducationalTask.Explain, "force mass acceleration newtons", ResponseLanguage: "en");

    [Fact] public async Task A_request_that_must_stay_inside_is_answered_by_the_local_model()
    {
        var (engine, hosted, local) = await EngineAsync(withLocal: true);
        await engine.AskAsync(Question with { KeepLocal = true });
        Assert.NotEmpty(local.Requests);
        Assert.Empty(hosted.Requests);
        await engine.AskAsync(Question);
        Assert.NotEmpty(hosted.Requests);
    }

    [Fact] public async Task Without_a_local_model_it_is_refused_and_never_sent()
    {
        var (engine, hosted, _) = await EngineAsync(withLocal: false);
        Assert.Equal(AnswerProblem.SchoolMaterialPrivate, (await engine.AskAsync(Question with { KeepLocal = true })).Problem);
        Assert.Empty(hosted.Requests);
    }

    [Fact] public async Task Chosen_sources_without_an_id_mean_nothing_and_not_everything()
    {
        var (engine, _, local) = await EngineAsync(withLocal: true);
        Assert.Equal(AnswerStatus.NoRelevantSources, (await engine.AskAsync(Question with { KeepLocal = true, ChosenSources = true })).Status);
        Assert.Empty(local.Requests);
    }
}
