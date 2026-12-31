using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Ai.TeacherStudio;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>
/// A bare page for testing the unified lesson endpoints by hand before Codex's page exists. It is not part of the product: it works only in
/// the Development and isolated test environments, no menu links to it, and it has no design on purpose. Remove it when the real page is accepted.
/// </summary>
[Authorize(Roles = "Teacher")]
[Route("teacher/lessons/test")]
public sealed class TeacherLessonTestController(IAntiforgery antiforgery, IWebHostEnvironment environment, TeacherStudioAccess access,
    TeacherLessonCatalog catalog, TeacherStudioService studio) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest")) return NotFound();
        if (await access.EnterAsync(User, ct) is not { } who) return NotFound();
        var choices = await catalog.BuildAsync(who, ct);
        var arabic = Say("ar", "en") == "ar";
        // The default encoder escapes "<", so a lesson title can never close the script block.
        var data = JsonSerializer.Serialize(new
        {
            token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
            lessons = from lesson in choices.Lessons
                      join unit in choices.Units on lesson.Parent equals unit.Id
                      join grade in choices.Grades on unit.Parent equals grade.Id
                      select new { lesson.Id, grade = grade.Id, name = arabic ? $"{grade.Ar} / {unit.Ar} / {lesson.Ar}" : $"{grade.En} / {unit.En} / {lesson.En}" },
            assignments = choices.Assignments.Select(x => new { x.Id, grade = x.GradeId, name = x.Label }),
            strategies = TeacherLessonOptions.Strategies.Select(x => new { x.Code, name = Ai.TeacherStudio.Planning.TeachingStrategies.Find(x.Code)!.Name.In(arabic) }),
            saved = (await studio.ListAsync(who, ct)).Where(x => x.Workflow == "Create").Select(x => new { x.Id, name = x.Topic })
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return Content($$"""
            <!DOCTYPE html><html lang="{{Say("ar", "en")}}" dir="{{Say("rtl", "ltr")}}"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Unified lesson test</title>
            <style>body{font:15px/1.6 system-ui;margin:1rem;max-width:65rem}label{display:block;margin:.4rem 0}label.i{display:inline-block;margin-inline-end:1rem}select,textarea,input:not([type=checkbox]):not([type=radio]){width:100%;font:inherit}button{font:inherit;margin:.3rem}article{border:1px solid;padding:.4rem .7rem;margin:.5rem 0}pre{white-space:pre-wrap;font:inherit}</style>
            <p>{{Say("صفحة اختبار بلا تصميم، للتطوير فقط.", "Undesigned test page, Development only.")}}</p>
            <form id="form"><label>{{Say("الدرس", "Lesson")}} <select name="NodeId" id="lessons"></select></label>
            <label>{{Say("الصف المسند (لازم للتحضير الرسمي في المدارس)", "Class assignment (needed for the official preparation in schools)")}} <select name="AssignmentId" id="assignments"><option value="">-</option></select></label>
            <label>{{Say("اللغة", "Language")}} <select name="Language"><option>ar<option>en</select></label>
            <label>{{Say("المدة بالدقائق", "Minutes")}} <input name="DurationMinutes" type="number" min="10" max="240" value="45"></label>
            <label class="i"><input type="radio" name="StrategyMode" value="recommend" checked> {{Say("اقتراح الذكاء الاصطناعي", "AI recommendation")}}</label>
            <label class="i"><input type="radio" name="StrategyMode" value="manual"> {{Say("اختياري", "My choice")}}</label><div id="strategies"></div>
            <label>{{Say("استراتيجية أخرى", "Custom strategy")}} <input name="CustomStrategy" maxlength="100"></label>
            <label>{{Say("الوسائل المتوفرة", "Available resources")}} <input name="AvailableResources" maxlength="200"></label>
            <label>{{Say("تعليمات إضافية", "Additional instructions")}} <textarea name="Instructions" rows="2" maxlength="500"></textarea></label>
            <label class="i"><input type="checkbox" name="Outputs" value="preparation"> {{Say("التحضير الرسمي للوزارة", "Official Ministry preparation")}}</label>
            <label class="i"><input type="checkbox" name="Outputs" value="pptx"> PowerPoint</label><br>
            <button type="button" id="preview">{{Say("معاينة المراحل", "Preview phases")}}</button><button>{{Say("أنشئ الدرس", "Create the lesson")}}</button></form>
            <p id="message" role="status"></p><pre id="phases"></pre>
            <h2>{{Say("درس محفوظ", "Saved lesson")}}</h2><select id="saved"><option value="">-</option></select><div id="lesson"></div>
            <script>
            const data = {{data}}, $ = id => document.getElementById(id), form = $('form');
            const add = (parent, tag, text, more) => { const e = Object.assign(document.createElement(tag), { textContent: text }, more); parent.append(e); return e; };
            const option = (id, x) => add($(id), 'option', x.name, { value: x.id });
            data.lessons.forEach(x => option('lessons', x)); data.saved.forEach(x => option('saved', x));
            // Only the classes that study the grade and subject of the chosen lesson.
            const classes = () => { const l = data.lessons.find(x => x.id === $('lessons').value); $('assignments').length = 1; data.assignments.filter(x => l && x.grade === l.grade).forEach(x => option('assignments', x)); };
            $('lessons').onchange = classes; classes();
            data.strategies.forEach(x => { const l = add($('strategies'), 'label', ' ' + x.name, { className: 'i' }); l.prepend(Object.assign(document.createElement('input'), { type: 'checkbox', name: 'Strategies', value: x.code })); });
            async function call(url, body, headers) {
              const json = body && !(body instanceof FormData);
              const r = await fetch(url, body ? { method: 'POST', body: json ? JSON.stringify(body) : body, headers: { RequestVerificationToken: data.token, ...(json ? { 'Content-Type': 'application/json' } : {}), ...headers } } : {});
              const result = await r.json().catch(() => ({}));
              $('message').textContent = `HTTP ${r.status} ${r.ok ? '' : (result.status ?? '') + ' ' + (result.message ?? '') + ' ' + JSON.stringify(result.errors ?? '')}`;
              return r.ok ? result : null;
            }
            $('preview').onclick = async () => {
              const f = new FormData(form), r = await call('/teacher/lessons/strategies/preview', { strategies: f.getAll('Strategies'), customStrategy: f.get('CustomStrategy'), durationMinutes: +f.get('DurationMinutes'), language: f.get('Language') });
              $('phases').textContent = r ? r.phases.map((p, i) => `${i + 1}. ${p.name} (${p.minutes}) [${p.stage}, ${p.strategy}]\n   ${p.teacher}\n   ${p.students}`).join('\n') : '';
            };
            form.onsubmit = async e => {
              e.preventDefault(); const input = await call('/teacher/lessons/create/job-input', new FormData(form)); if (!input) return;
              let job = await call('/ai/jobs', { kind: 'TeacherLesson', input }, { 'Idempotency-Key': crypto.randomUUID() });
              while (job && !['Completed', 'Failed', 'Cancelled'].includes(job.status)) {
                $('message').textContent = `${job.status} ${job.stage} ${job.progress}%`; await new Promise(r => setTimeout(r, 5000)); job = await fetch('/ai/jobs/' + job.id).then(r => r.json()).catch(() => job);
              }
              if (!job) return; $('message').textContent = `${job.status} ${job.outcome ?? ''} ${job.errorCode ?? ''}`;
              if (job.status === 'Completed') { const id = job.resultUrl.split('/').pop(); option('saved', { id, name: '* ' + id }); $('saved').value = id; show(id); }
            };
            $('saved').onchange = () => $('saved').value ? show($('saved').value) : $('lesson').replaceChildren();
            async function show(id) {
              const base = '/teacher/ai-studio/' + id, plan = await call(base + '/plan'), outputs = await call(base + '/outputs'), box = $('lesson'); box.replaceChildren(); if (!plan || !outputs) return;
              add(box, 'a', '{{Say("افتح صفحة الدرس", "Open the lesson page")}}', { href: base, target: '_blank' });
              add(box, 'p', `${plan.strategies.map(s => s.name).concat(plan.customStrategy ?? []).join(' + ')} [${plan.chosenBy}] ${plan.reason ?? ''} | ${plan.totalMinutes}/${plan.durationMinutes}`);
              for (const p of plan.phases) {
                const a = add(box, 'article', `${p.number}. ${p.stage}, ${p.strategyName}${p.general ? ' ({{Say("صياغة عامة", "general wording")}})' : ''}`);
                for (const key of ['name', 'minutes', 'teacher', 'students']) { const i = add(a, key.length > 7 || key === 'teacher' ? 'textarea' : 'input', ''); i.value = p[key]; i.title = key; i.oninput = () => p[key] = key === 'minutes' ? +i.value : i.value; }
              }
              const check = add(box, 'textarea', ''); check.value = plan.check; check.title = 'check';
              const act = (name, run) => add(box, 'button', name, { onclick: async () => { const ok = await run(); const said = $('message').textContent; if (ok) { await show(id); $('message').textContent = said; } } });
              if (plan.hasPlan) act('{{Say("احفظ المراحل", "Save phases")}}', () => call(base + '/plan', { version: plan.version, phases: plan.phases, check: check.value }));
              act('{{Say("استبدل الاستراتيجية بالمحددة أعلاه", "Replace the strategy with the ones ticked above")}}', () => { const f = new FormData(form); return call(base + '/plan/strategy', { version: plan.version, strategies: f.getAll('Strategies'), customStrategy: f.get('CustomStrategy') }); });
              add(box, 'p', `{{Say("أسئلة مؤكدة", "confirmed questions")}}: ${plan.questionCount} ${plan.assessmentProblem ?? ''} ${plan.missingContent.length ? '| {{Say("غير موجود", "missing")}}: ' + plan.missingContent.join(', ') : ''}`);
              add(box, 'p', `{{Say("نتيجة الفحص", "check result")}}: ${plan.outcome}`);
              for (const x of plan.toReview) { add(box, 'p', `${x.kind} | ${x.reason} | ${x.text} ${x.detail ?? ''}`); act('{{Say("راجعته وأعتمده", "I checked it, accept")}}', () => call(`${base}/review/${x.id}/accept?version=${plan.version}`, {})); }
              for (const x of plan.alignment) add(box, 'p', `${x.objective} | {{Say("المراحل", "phases")}}: ${x.phases.join(', ') || '-'} | {{Say("الأسئلة", "questions")}}: ${x.questions.length}`);
              for (const o of outputs) {
                add(box, 'p', `${o.kind}: ${o.status} ${o.message ?? ''} ${o.outdated ? '({{Say("قديم", "outdated")}})' : ''} ${o.edited ? '({{Say("عدّله المعلم", "edited")}})' : ''} ${o.warningMessage ?? ''}`);
                for (const url of [o.openUrl, o.downloadUrl]) if (url) add(box, 'a', url, { href: url, target: '_blank', style: 'display:block' });
                if (o.canBuild) act('{{Say("أنشئ أو أعد المحاولة", "Make or try again")}}: ' + o.kind, () => call(`${base}/outputs/${o.kind}?replace=${o.edited && confirm('{{Say("استبدال التحضير الذي عدّلته؟", "Overwrite the preparation you edited?")}}')}`, {}));
              }
            }
            </script></html>
            """, "text/html", Encoding.UTF8);
    }
}
