using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.StudentLearning.Laboratory;
using Orbit.Web.Ai.StudentLearning.Tutor;
using Orbit.Web.Models;

namespace Orbit.Web.Controllers;

public sealed record TutorOpen(string? Doubt, bool Experimental = false);

/// <summary>
/// JSON API of the adaptive tutor (the page is the frontend's). Same gate as the lesson pages: the StudentLearning feature switch, the Student
/// role, and the learning service's owner, school and grade checks on every call (another student's session is 404).
///   GET  student/ai-learning/tutor/options        lessons this student may choose, with the known grade already applied
///   GET  student/ai-learning/tutor/sessions       previous tutor sessions with their progress
///   POST student/ai-learning/tutor/start          { nodeId, topic?, doubt?, language?, experimental? }
///   GET  student/ai-learning/{id}/tutor           the session as it stands (resume)
///   POST student/ai-learning/{id}/tutor/open      { doubt?, experimental? }: start the tutor in an existing lesson session, or retry a failed first step
///   POST student/ai-learning/{id}/tutor/turn      { turnId, version, action, text?, questionId? }
///   GET  student/ai-learning/lab                  whether the laboratory tutor can be used
///   POST student/ai-learning/lab/{id}/tutor       { mode, text?, earlier?, step, agreed }: the tutor of a laboratory session (LabController has the experiment itself)
/// A success returns a TutorView; a failure returns { status, message, retry, sessionId?, view? }.
/// </summary>
[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("student/ai-learning")]
public sealed class StudentAiTutorController(AiFeatureService features, IAiPrincipalResolver principals, StudentAiLearningService learning,
    AiCurriculumService curriculum) : Controller
{
    private const int MaxRequestBytes = 8 * 1024;

    /// <summary>The page of interactive learning for ?session={id}; the addresses below check who owns it. A new lesson starts on the learning page.</summary>
    [HttpGet("tutor")]
    public async Task<IActionResult> Index(Guid? session, CancellationToken ct) => await EnterAsync(ct) is null ? NotFound()
        : session is { } id ? View("~/Views/StudentAiLearning/Tutor.cshtml", id) : Redirect("/student/ai-learning");

    [HttpGet("tutor/options")]
    public async Task<IActionResult> Options(CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        var grade = await learning.SchoolGradeAsync(who, ct);
        var choices = await learning.WithSourceAvailabilityAsync(who, StudentCurriculumChoices.Build(await curriculum.ListAsync(ct), null), ct);
        var arabic = InterfaceLanguage() == "ar";
        return Ok(new
        {
            grade, language = InterfaceLanguage(), experimentalAvailable = learning.ExperimentalTutorAvailable(who), selectedNodeId = StudentCurriculumChoices.Default(choices, grade)?.NodeId,
            lessons = choices.Select(c => new { c.NodeId, path = c.Path(arabic), name = c.Name(arabic), curriculum = c.Curriculum(arabic), gradeCode = c.GradeCode, grade = c.Grade(arabic), subject = c.Subject(arabic), ready = c.HasApprovedSources })
        });
    }

    [HttpGet("tutor/sessions")]
    public async Task<IActionResult> Sessions(CancellationToken ct) =>
        await EnterAsync(ct) is { } who ? Ok(await learning.TutorSessionsAsync(who, ct)) : NotFound();

    [HttpPost("tutor/start")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Start([FromBody] TutorStart? start, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        if (start is null) return Answer("Invalid", null);
        var (status, id, view) = await learning.StartTutorAsync(who, start with { Language = start.Language ?? InterfaceLanguage() }, ct);
        return Answer(status, view, id);
    }

    [HttpGet("{id:guid}/tutor")]
    public async Task<IActionResult> Current(Guid id, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        var (status, view) = await learning.TutorAsync(who, id, ct);
        return Answer(status, view, id);
    }

    [HttpPost("{id:guid}/tutor/open")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Open(Guid id, [FromBody] TutorOpen? request, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        var (status, view) = await learning.OpenTutorAsync(who, id, request?.Doubt, request?.Experimental == true, ct);
        return Answer(status, view, id);
    }

    [HttpPost("{id:guid}/tutor/turn")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Turn(Guid id, [FromBody] TutorTurn? turn, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        if (turn is null) return Answer("Invalid", null, id);
        var (status, view) = await learning.TutorTurnAsync(who, id, turn, ct);
        return Answer(status, view, id);
    }

    [HttpGet("lab")]
    public async Task<IActionResult> LabReady(CancellationToken ct) => await EnterAsync(ct) is { } who ? Ok(new { available = learning.LabTutorAvailable(who) }) : NotFound();

    [HttpPost("lab/{id:guid}/tutor")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(4 * MaxRequestBytes)]   // the last turns come with the question, because the conversation is not stored
    public async Task<IActionResult> LabTutor(Guid id, [FromBody] LabTutorRequest? request, CancellationToken ct)
    {
        if (await EnterAsync(ct) is not { } who) return NotFound();
        if (request is null) return Answer("Invalid", null);
        var (status, reply) = await learning.LabTutorAsync(who, id, request with { Language = InterfaceLanguage() }, ct);
        return status == "Ok" ? Ok(reply) : Answer(status, null);
    }

    private IActionResult Answer(string status, TutorView? view, Guid? sessionId = null)
    {
        if (view is not null) view = Rendered(view);
        if (status == "Ok" && view is not null) return Ok(view);
        var (code, publicStatus, retry, ar, en) = status switch
        {
            "NotFound" => (404, "NotFound", false, "الجلسة غير موجودة.", "The session was not found."),
            "Busy" => (409, "Busy", true, "تغيّرت الجلسة في نافذة أخرى. حدّث الصفحة ثم أعد المحاولة.", "The session changed in another window. Refresh it and try again."),
            "SourcesChanged" => (409, "SourcesChanged", false, "تغيّرت مصادر هذا الدرس. ابدأ جلسة جديدة.", "The sources of this lesson changed. Start a new session."),
            "NotCovered" or "SourcesUnavailable" => (422, "NotCovered", false, "لا تغطي المصادر المعتمدة هذا الموضوع.", "The approved sources do not cover this topic."),
            "NotVerified" => (422, "NotVerified", true, "لم أتمكن من كتابة خطوة دقيقة هذه المرة، ولم يُحتسب شيء. حاول مرة أخرى.", "An accurate step could not be written this time and nothing was charged. Try again."),
            "QuotaClosed" => (403, "Quota", false, "لا يوجد رصيد كافٍ لمتابعة التعلّم الآن.", "There is not enough credit to continue learning now."),
            "Limit" => (409, "Limit", false, "وصلت هذه الجلسة إلى حدها. أنهِها وابدأ جلسة جديدة.", "This session has reached its limit. Finish it and start a new one."),
            "ExperimentalNotAllowed" => (403, "ExperimentalNotAllowed", false, "التعلّم التفاعلي غير متاح لهذا الحساب.", "Interactive learning is not available to this account."),
            "ExternalNotAllowed" => (403, "ExternalNotAllowed", false, "التعلّم التفاعلي غير متاح لهذا الحساب.", "Interactive learning is not available to this account."),
            "ConsentNeeded" => (403, "ConsentNeeded", false, "يُرسل نص هذا الدرس إلى خدمة ذكاء اصطناعي خارجية. وافق على ذلك لتبدأ أو تتابع.", "The text of this lesson is sent to an external AI service. Agree to it to start or continue."),
            "PersonalDetails" => (422, "PersonalDetails", false, "يبدو أن النص يحتوي على اسم أو بريد أو رقم شخصي، فلم يُرسل. احذفه ثم أعد المحاولة.", "The text seems to hold a name, an e-mail address or a personal number, so it was not sent. Remove it and try again."),
            "TextbookNotApproved" => (422, "TextbookNotApproved", false, "لا يمكن استخدام كتاب هذا الدرس السابق في نص جديد. ابدأ درسًا جديدًا بالعنوان نفسه لتتابع. لم يُحتسب شيء.", "The textbook of this earlier lesson cannot be used for new text. Start a new lesson with the same title to continue. Nothing was charged."),
            "TopicUnclear" => (422, "TopicUnclear", false, "لم نعرف ما الذي تحب أن تتعلّمه هنا. اكتب الفكرة أو سؤالك عنها.", "We are not sure what you would like to learn here. Write the idea or your question about it."),
            "TopicMisspelled" => (422, "TopicMisspelled", false, "يبدو أن في الكتابة خطأ إملائيًا صغيرًا. راجع الكلمة واكتبها مرة أخرى.", "There seems to be a small spelling mistake. Check the word and write it again."),
            "TopicUnrelated" => (422, "TopicUnrelated", false, "هذا ليس من موضوعات هذه المادة. اكتب موضوعًا أو سؤالًا من مادة درسك.", "This is not part of this subject. Write a topic or a question from the subject of your lesson."),
            "TopicNotCovered" => (422, "TopicNotCovered", false, "لم نجد هذا الموضوع في منهاج هذا الصف. جرّب موضوعًا آخر من كتابك.", "We did not find this topic in the curriculum of this grade. Try another topic from your book."),
            "SchoolMaterialPrivate" => (422, "SchoolMaterialPrivate", false, "يعتمد هذا الدرس على ملفات خاصة بالمدرسة، ولا تُرسل هذه الملفات خارج ORBIT.", "This lesson uses your school's private documents, which are never sent outside ORBIT."),
            "SchoolMaterialsOnly" => (422, "SchoolMaterialsOnly", false, "لا تغطي مواد مدرستك هذا الموضوع، واختارت المدرسة استخدام موادها فقط.", "Your school's materials do not cover this topic, and your school uses only its own materials."),
            "SchoolSourcesChanged" => (409, "SchoolSourcesChanged", false, "تغيّرت المصادر التي تسمح بها مدرستك لهذا الدرس. ابدأ درسًا جديدًا.", "The sources your school allows for this lesson have changed. Start a new lesson."),
            "ProviderKey" => (503, "ProviderKey", false, "التعلّم التفاعلي متوقف مؤقتًا، ولم يُحتسب شيء. أخبر مسؤول ORBIT.", "Interactive learning is paused and nothing was charged. Tell an ORBIT administrator."),
            "ProviderBusy" => (503, "ProviderBusy", true, "الخدمة مشغولة الآن، ولم يُحتسب شيء. انتظر دقيقة ثم أعد المحاولة.", "The service is busy right now and nothing was charged. Wait a minute and try again."),
            "ReassessFirst" => (409, "ReassessFirst", false, "لنتأكد أولًا من الفكرة الحالية بسؤال جديد، ثم ننتقل إلى فكرة أخرى.", "Let us first check the current idea with a new question, then move on to another one."),
            "Timeout" => (504, "Timeout", true, "استغرق الرد وقتًا أطول من المسموح، ولم يُحتسب شيء. حاول مرة أخرى.", "The answer took too long and nothing was charged. Try again."),
            "ProviderUnavailable" or "ModelMissing" or "Rejected" or "Error" or "Cancelled" =>
                (503, "ProviderUnavailable", true, "الخدمة غير متاحة الآن. إجابتك وتقدمك محفوظان، ولم يُحتسب شيء.", "The service is not available now. Your progress is saved and nothing was charged."),
            _ => (400, "Invalid", false, "الطلب غير صالح.", "The request is not valid.")
        };
        return StatusCode(code, new { status = publicStatus, message = ServerText.Say(ar, en), retry, sessionId, view });
    }

    /// <summary>Adds the readable form of every text with a formula, a unit or a source marker.</summary>
    private static TutorView Rendered(TutorView view)
    {
        var texts = view.Steps.SelectMany(step => new[] { step.Text, step.Question?.Hint, step.Feedback?.Explanation, step.Feedback?.Gap, step.Feedback?.CorrectAnswer, step.Feedback?.Given }
            .Concat(step.Question?.Options ?? [])).Concat(view.Steps.Where(step => step.Kind == "Summary").SelectMany(step => step.Text.Split('\n')));
        return view with { Html = LessonText.Rich(texts, view.Steps.SelectMany(step => step.Citations).DistinctBy(citation => citation.Marker).ToList()) };
    }

    private static string InterfaceLanguage() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ar";

    private async Task<AiPrincipal?> EnterAsync(CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.StudentLearning, ct)) return null;
        var who = await principals.ResolveAsync(User, ct);
        return who.Role == AiRole.Student ? who : null;
    }
}
