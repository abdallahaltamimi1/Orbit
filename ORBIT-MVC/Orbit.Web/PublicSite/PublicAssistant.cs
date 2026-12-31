using Microsoft.Extensions.Localization;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Resources;
using Orbit.Web.Routing;

namespace Orbit.Web.PublicSite;

/// <summary>Anonymous guide. No account, database, action engine or model dependencies.
/// Both quick replies and typed directions use this closed list of public destinations.</summary>
public sealed class PublicAssistant(IStringLocalizer<PublicSiteResource> text)
{
    public const int MaxQuestionLength = 300;
    private sealed record Page(string Id, string Label, string Path, params string[] Names);
    public sealed record Link(string Id, string Label, string Url);
    public sealed record Reply(string Text, IReadOnlyList<Link> Links, bool Open = false);

    private static readonly Page[] Pages =
    [
        new("home", "Nav.Home", AppRoutes.Home, "home", "homepage", "home page", "الرئيسية", "الصفحة الرئيسية"),
        new("about", "Nav.About", AppRoutes.About, "about", "about orbit", "عن اوربت", "عن أوربيت", "من نحن"),
        new("features", "Nav.Features", AppRoutes.Features, "features", "services", "المزايا", "الميزات", "الخدمات"),
        new("faq", "Footer.Faq", AppRoutes.Home + "#faq", "faq", "faqs", "frequently asked questions", "الأسئلة الشائعة"),
        new("register", "Nav.Signup", AppRoutes.Register, "register", "registration", "signup", "sign up", "create an account", "create account", "التسجيل", "تسجيل", "أسجل", "إنشاء حساب", "فتح حساب", "أسجل حساب"),
        new("school", "Assistant.Link.SchoolRegister", AppRoutes.SchoolRegister, "school registration", "register a school", "register my school", "تسجيل المدرسة", "تسجيل مدرسة", "أسجل مدرستي", "تسجيل مدرستي"),
        new("login", "Guide.SignIn", AppRoutes.Login, "login", "log in", "sign in", "signin", "تسجيل الدخول", "الدخول", "تسجيل دخول", "أسجل دخول"),
        new("pricing", "Nav.Pricing", AppRoutes.Pricing, "pricing", "prices", "plans", "subscriptions", "plans and subscriptions", "see prices", "see pricing", "الأسعار", "أسعار", "الباقات", "الاشتراكات", "الباقات والاشتراكات", "أسعار الباقات"),
        new("contact", "Guide.ContactLink", AppRoutes.Contact, "contact", "contact us", "contact you", "get in touch", "support", "التواصل", "تواصل معنا", "التواصل معكم", "أتواصل معكم", "اتصل بنا", "الدعم")
    ];

    private static readonly Dictionary<string, string[]> Topics = new()
    {
        ["question"] = [], ["explore"] = [],
        ["register"] = ["register"], ["school"] = ["school"], ["pricing"] = ["pricing"],
        ["contact"] = ["contact"], ["login"] = ["login"],
        ["students"] = ["features", "register"], ["teachers"] = ["features", "register"],
        ["schools"] = ["features", "school"]
    };

    private Link Destination(Page page) => new(page.Id, text[page.Label], page.Path);

    // Render public choices once per page. A button press costs no API call.
    public object Guide() => new
    {
        pages = Pages.Select(Destination),
        topics = Topics.ToDictionary(t => t.Key, t => new
        {
            label = text["Guide.Option." + t.Key].Value,
            answer = text["Guide.Answer." + t.Key].Value,
            targets = t.Value
        })
    };

    public Reply Answer(string? topic, string? question)
    {
        if (topic is not null && Topics.TryGetValue(topic, out var ids))
            return new(text["Guide.Answer." + topic], ids.Select(id => Destination(Pages.Single(p => p.Id == id))).ToList());

        if (question is { Length: <= MaxQuestionLength } && PageRequest.Read(question, visitor: true) is { } request)
        {
            var matches = Pages.Where(p => p.Names.Append(text[p.Label].Value)
                .Any(name => ChatWords.Clean(name) == request.Target)).ToList();
            if (matches is [var page])
            {
                var label = text["Guide.Page." + page.Id];
                return new(text[request.Open ? "Guide.Taking" : "Guide.Here", label.Value], [Destination(page)], request.Open);
            }
        }
        return new(text["Guide.Fallback"], []);
    }
}
