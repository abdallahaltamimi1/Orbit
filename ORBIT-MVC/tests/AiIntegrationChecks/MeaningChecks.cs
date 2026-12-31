using System.Reflection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Chat;

/// <summary>
/// What a message means, as far as the server can prove it without a model: the words that must stay readable, the order that must never become a list, corrections and pages.
/// No database, no hosted request and no user data.
/// </summary>
internal static class MeaningChecks
{
    public static async Task RunAsync(AiChatService chat, NavigationRegistry nav, AiPrincipal student, AiPrincipal teacher, AiPrincipal manager, AiPrincipal admin)
    {
        Verify.Section("Meaning: verbs, negations and dialect stay readable, names do not");
        foreach (var text in new[]
        {
            "ضيفلي قناة", "بدي أضيف قنوات", "لا، قصدي أضيف واحد جديد", "سويلي قنوات", "ودي أنشئ قناة", "لا تحذف القناة", "ما بدي أحذف القناة", "مش هيك", "بطلت", "كنسل", "بدي أغير موعد الحصة",
            "وديني عالمدارس", "شيل القناة", "بدي أوزع المعلمين عالصفوف", "delete my channel", "no, I meant add a new one", "don't remove it"
        })
            Verify.That(!Hide(text).Contains("[N"), $"{text} => {Hide(text)}");
        foreach (var (text, name) in new[] { ("احذف الطالب عدلي", "عدلي"), ("ضيفلي الطالبة ضحى للشعبة", "ضحى"), ("لا، قصدي رامي مش كريم", "رامي"), ("rename Sara", "Sara") })
            Verify.That(!Hide(text).Contains(name), $"{name} is hidden: {Hide(text)}");

        Verify.Section("Meaning: the operation decides, not the subject");
        ReadIntent Read(string id, string? operation) => AssistantRouter.Settle(new ReadIntent(id, new Dictionary<string, string>()) { Operation = operation });
        foreach (var operation in new[] { Operations.Create, Operations.Edit, Operations.Delete })
            Verify.That(Read("channels", operation).Id == AssistantIntents.Change && Read("open:Nav.Lessons", operation) is { Id: AssistantIntents.Change } page && page[AssistantIntents.OnPage] == "Nav.Lessons", operation + " is a change");
        foreach (var operation in new[] { Operations.List, Operations.Count, Operations.Navigate, Operations.Explain, Operations.Other, null })
            Verify.That(Read("channels", operation).Id == "channels", (operation ?? "no operation") + " keeps the entry");
        Verify.That(Read("channels", Operations.Cancel).Id == AssistantIntents.TakeBack && Read("channels", Operations.Correct).Id == AssistantIntents.Unclear, "cancel and correct are two different things");

        Verify.Section("Meaning: something new is not a page");
        foreach (var question in new[] { "افتح قناة جديدة", "ممكن تفتحلي قناة جديدة", "open a new channel" })
            foreach (var who in new[] { student, teacher, manager })
                Verify.That(await nav.ResolveAsync(who, "id", question, default) is null, $"{who.Role}: {question}");

        Verify.Section("Meaning: \"the page\" is the one we spoke about");
        foreach (var question in new[] { "طيب افتحلي الصفحة", "وديني عليها", "افتحها", "open it", "take me there" })
        {
            Verify.That(await nav.ResolveAsync(teacher, "id", question, default, "Nav.Lessons", true) is { OpenPage: true, Tentative: false, Links.Count: 1 }, question);
            Verify.That(await nav.ResolveAsync(teacher, "id", question, default) is null or { OpenPage: false, Tentative: false }, question + " with nothing before it opens nothing");
        }
        Verify.That(await nav.ResolveAsync(student, "id", "افتح الصفحة", default, "Nav.AdminUsers", true) is { OpenPage: false } foreign && foreign.Links.All(l => !l.Href.StartsWith("/admin")), "a page of another role is not reached that way");
        Verify.That(await nav.ResolveAsync(teacher, "id", "دخلني على قناة الفيزياء", default, null, true) is { Tentative: true, OpenPage: false }, "an unknown place is left to the model");
        Verify.That(await nav.ResolveAsync(student, "id", "افتح إدارة المستخدمين", default, null, true) is { Tentative: false, OpenPage: false, Links.Count: 0 }, "a page of another role is refused at once");

        Verify.Section("Meaning: the scheduling pages");
        var year = Guid.NewGuid();
        foreach (var (key, end) in new[] { ("Nav.SmartScheduling", "/planning"), ("Nav.ClassTimetables", "/timetables") })
        {
            Verify.That(nav.Keys(manager).Contains(key) && new[] { student, teacher, admin }.All(who => !nav.Keys(who).Contains(key)), key + " belongs to the school manager only");
            Verify.That(nav.KeyOf(manager, $"/schools/{manager.SchoolId}/academic-years/{year}{end}") == key && nav.KeyOf(manager, $"/schools/{Guid.NewGuid()}/academic-years/{year}{end}") is null, key + " is recognised in the own school only");
        }
        Verify.That(nav.Keys(manager).Contains("Nav.TeacherDistribution") && !nav.Keys(teacher).Contains("Nav.TeacherDistribution"), "teacher distribution belongs to the school manager only");
        // This test world has no active year, so the way there starts at the academic years.
        foreach (var question in new[] { "وديني على صفحة توزيع المعلمين", "افتح التخطيط الذكي", "افتح الجدول الذكي", "open smart scheduling", "take me to teacher distribution", "open the timetables" })
        {
            Verify.That(await nav.ResolveAsync(manager, "id", question, default) is { OpenPage: false, Links: [{ } link] } && link.Href.EndsWith("/academic-years"), "School: " + question);
            Verify.That(await nav.ResolveAsync(student, "id", question, default) is not { OpenPage: true } || question == "open the timetables", "Student: " + question);
        }
        Verify.That((await chat.SendAsync(admin, null, "وديني عالمدارس", default)).Links is [{ Href: "/admin/schools" }], "the administrator's schools");
    }

    /// <summary>Exactly what both readers send for a message.</summary>
    private static string Hide(string text)
    {
        object Call(string method, params object[] arguments) => typeof(ActionReader).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
        return (string)Call("Hide", Call("Mask"), text);
    }
}
