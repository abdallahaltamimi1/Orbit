using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

internal static class T
{
    public static readonly AiPrincipal Student = new("s1", AiRole.Student, "schoolA");
    public static readonly AiPrincipal StudentB = new("s2", AiRole.Student, "schoolB");
    public static readonly AiPrincipal Teacher = new("t1", AiRole.Teacher, "schoolA");
    public static readonly AiPrincipal Teacher2 = new("t2", AiRole.Teacher, "schoolA");
    public static readonly AiPrincipal SchoolAdminA = new("a1", AiRole.SchoolAdmin, "schoolA");
    public static readonly AiPrincipal Admin = new("root", AiRole.PlatformAdmin);

    public static IOptions<AiOptions> Opts(Action<AiOptions>? c = null) { var o = new AiOptions(); o.Ollama.EmbeddingModel = ""; c?.Invoke(o); return Options.Create(o); }

    /// <summary>School sources default to a learner-visible kind (educational material) so the older tests keep their meaning; pass a kind to test staff-only material.</summary>
    public static KnowledgeSource Source(string id, string lang = "ar", SourceScope scope = SourceScope.Curriculum, string? school = null, string? user = null, bool authorized = true, SchoolSourceKind? schoolKind = null, SourceAudience? audience = null)
    {
        var source = new KnowledgeSource
        { Id = id, Title = "Title " + id, Subject = "Physics", GradeLevel = "9", Language = lang, Scope = scope, OwnerSchoolId = school, OwnerUserId = user, Authorization = authorized ? AuthorizationStatus.Authorized : AuthorizationStatus.Unverified,
          SchoolKind = scope == SourceScope.School ? schoolKind ?? SchoolSourceKind.EducationalMaterial : null };
        // The audience is separate from the kind; unless a test chooses one, a source gets the kind's conservative default.
        if (scope == SourceScope.School) source.Audience = audience ?? SourceAudienceDefaults.For(source.SchoolKind);
        return source;
    }

    public static Stream Text(string s) => new MemoryStream(Encoding.UTF8.GetBytes(s));

    public const string ArabicPhysics =
        "الدرس الأول: النظام الدولي للوحدات. الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية. " +
        "تستخدم البادئات مثل كيلو وميلي للتعامل مع الكميات الكبيرة والصغيرة جدا. \f" +
        "الدرس الثاني: القياس والأرقام المعنوية. الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا. " +
        "عند الضرب نحتفظ بعدد من الأرقام المعنوية يساوي أقل عدد في الأرقام المعطاة. \f" +
        "الدرس الثالث: أخطاء القياس. الخطأ العشوائي يحدث بسبب ظروف غير متحكم بها ويقل بتكرار القياس وأخذ المتوسط.";

    public static async Task<(SqliteKnowledgeStore Store, HybridRetriever Retriever, IngestionService Ingest)> SeedAsync(
        string id = "phys", string? text = null, SourceScope scope = SourceScope.Curriculum, string? school = null, string? user = null, IEmbeddingProvider? emb = null, Action<AiOptions>? cfg = null, bool requireAuthorized = true, bool authorized = true, SchoolSourceKind? schoolKind = null, SourceAudience? audience = null)
    {
        var store = new SqliteKnowledgeStore(":memory:", requireAuthorized);
        var opts = Opts(cfg);
        var ingest = new IngestionService(new IDocumentTextExtractor[] { new PlainTextExtractor() }, store, opts, NullLogger<IngestionService>.Instance, emb);
        await ingest.IngestAsync(scope == SourceScope.TeacherPrivate ? Teacher : Admin, Source(id, scope: scope, school: school, user: user, authorized: authorized, schoolKind: schoolKind, audience: audience), Text(text ?? ArabicPhysics), id + ".txt");
        return (store, new HybridRetriever(store, opts, emb), ingest);
    }
}

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _fn;
    public int Calls;
    public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) => _fn = fn;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Interlocked.Increment(ref Calls); return _fn(request, cancellationToken); }
    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class FakeChat : IChatModelProvider
{
    public string Name => "fake";
    public bool IsLocal { get; init; } = true;
    public Func<ChatRequest, string> Reply { get; init; } = _ => "نص [S1]";
    public Exception? Throw { get; init; }
    public List<ChatRequest> Requests { get; } = new();
    public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (Throw is not null) throw Throw;
        return Task.FromResult(new ChatResponse(Reply(request), "fake-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false));
    }
    public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) { yield return (await ChatAsync(request, cancellationToken)).Text; }
    public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ProviderHealth(true, "fake", new[] { "fake-model" }, null));
}

/// <summary>Deterministic bag-of-hashed-words embedder: lets tests exercise the vector path without a model.</summary>
internal sealed class FakeEmbedder : IEmbeddingProvider
{
    public string Name => "fake-embed"; public bool IsLocal => true; public string DefaultModel => "fake";
    public bool Fail { get; set; }
    public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken ct = default)
    {
        if (Fail) throw new AiProviderException(AiErrorKind.Unavailable, Name, "down");
        var vectors = inputs.Select(t =>
        {
            var v = new float[64];
            foreach (var tok in Orbit.Ai.Text.ArabicText.Tokenize(t)) v[(tok.GetHashCode() & 0x7fffffff) % 64] += 1;
            return v;
        }).ToList();
        return Task.FromResult(new EmbeddingResult(vectors, "fake", Name, TimeSpan.Zero));
    }
}
