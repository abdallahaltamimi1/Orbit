using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Actions;

/// <summary>
/// Asks a school for missing information while its request is reviewed. Decisions about a school or an account (approve, reject, suspend, verify) are not actions of the
/// assistant on purpose: they stay on their own pages, which show the documents and the history they need.
/// </summary>
public sealed class RequestInformationAction(OrbitIdentityContext db, NativePages pages) : AssistantAction
{
    public override string Id => "admin.information";
    public override AiRole Role => AiRole.PlatformAdmin;
    public override string Meaning => "Ask a school whose registration is under review for missing information or documents.";
    public override IReadOnlyList<RecordParameter> Inputs => [new("school", "name of the school"), new("text", "what is missing, as a message to the school")];
    public override string Title => Say("طلب معلومات من مدرسة", "Ask a school for information");
    public override string Confirm => Say("إرسال الطلب", "Send the request");
    public override string? Page => "Nav.AdminSchoolReviews";
    public override string[][] Cues => [["information", "document", "missing", "معلومات", "وثيقة", "وثائق", "مستند", "ناقص"], ["school", "مدرسة"]];

    public override async Task FormAsync(ActionForm form, CancellationToken ct)
    {
        var page = new ChatLink(Say("طلبات المدارس", "School requests"), "/admin/school-reviews");
        var open = await (from review in db.Set<SchoolRegistrationReview>().AsNoTracking() join school in db.Set<School>().AsNoTracking() on review.SchoolId equals school.Id
                          where review.Status == "Pending" && !db.Set<SchoolInformationRequest>().Any(r => r.ReviewId == review.Id && r.AnsweredAt == null)
                          orderby review.CreatedAt select new { review.Id, school.Name, school.Location }).Take(300).ToListAsync(ct);
        if (open.Count == 0) { form.Block(Say("لا يوجد طلب قيد المراجعة يمكن سؤال مدرسته الآن.", "No request under review can be asked for information right now."), page); return; }
        var chosen = form.Pick("school", Say("المدرسة", "School"), open.Select(r => new ActionOption(r.Id, $"{r.Name} · {r.Location}", r.Name)).ToList());
        form.LongText("text", Say("الرسالة إلى المدرسة", "Message to the school"), 1000);
        form.Fact(Say("ما سيحدث", "What will happen"), Say("تصل الرسالة إلى مقدم الطلب، وينتظر الطلب رده.", "The applicant receives the message and the request waits for the answer."));
        if (chosen is not null) form.Link(new(Say("افتح الطلب", "Open the request"), $"/admin/school-reviews/{chosen.Value}"));
    }

    public override async Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct)
    {
        var id = form.Id("school");
        var result = await pages.RunAsync<SchoolReviewController>(nameof(SchoolReviewController.RequestInformation), null, (page, _) => page.RequestInformation(id, form["text"], ct));
        var link = new ChatLink(Say("افتح الطلب", "Open the request"), $"/admin/school-reviews/{id}");
        return result.Ok ? ActionOutcome.Done(Say("أُرسل الطلب إلى المدرسة.", "The school was asked for the information."), link) : ActionOutcome.Failed(result.Message, link);
    }
}
