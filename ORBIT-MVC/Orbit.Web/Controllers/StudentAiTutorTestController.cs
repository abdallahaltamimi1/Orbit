using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Ai.StudentLearning.Tutor;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Controllers;

/// <summary>
/// A bare page for testing the tutor's endpoints by hand before the real page exists. It is not part of the product: it works only in the
/// Development and isolated test environments, no menu links to it, and it has no design on purpose. Remove it when Codex's tutor page is accepted.
/// </summary>
[Authorize(Roles = "Student")]
[Route("student/ai-learning/tutor/test")]
public sealed class StudentAiTutorTestController(IAntiforgery antiforgery, IWebHostEnvironment environment) : Controller
{
    [HttpGet("")]
    public IActionResult Index()
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest")) return NotFound();
        var token = System.Text.Json.JsonSerializer.Serialize(antiforgery.GetAndStoreTokens(HttpContext).RequestToken);
        var labels = System.Text.Json.JsonSerializer.Serialize(TutorLabels.For(Say("ar", "en") == "ar"));
        return Content($$"""
            <!DOCTYPE html><html lang="{{Say("ar", "en")}}" dir="{{Say("rtl", "ltr")}}"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Tutor test</title>
            <style>body{font:15px/1.6 system-ui;margin:1rem;max-width:60rem}pre{white-space:pre-wrap;font:inherit;margin:.2rem 0}article{border:1px solid;padding:.4rem .7rem;margin:.4rem 0}textarea,select{width:100%;font:inherit}button{margin:.3rem;font:inherit}</style>
            <p>{{Say("صفحة اختبار بلا تصميم، للتطوير فقط.", "Undesigned test page, Development only.")}}</p>
            <form id="start"><label>{{Say("الدرس", "Lesson")}} <select id="node"></select></label>
            <label>{{Say("الموضوع (اختياري)", "Topic (optional)")}} <textarea id="topic" rows="1" maxlength="200"></textarea></label>
            <label>{{Say("ما الذي لا تفهمه؟ (اختياري)", "What do you not understand? (optional)")}} <textarea id="doubt" rows="2" maxlength="500"></textarea></label>
            <label>{{Say("لغة الشرح", "Language")}} <select id="language"><option>ar<option>en</select></label>
            <label id="experimentalRow" hidden><input id="experimental" type="checkbox"> {{Say("أوافق على إرسال نص هذه الجلسة إلى نموذج NVIDIA Nemotron Super التجريبي. لا تكتب معلومات شخصية.", "I approve sending this session's text to the experimental NVIDIA Nemotron Super model. Do not type personal information.")}}</label>
            <button>{{Say("ابدأ", "Start")}}</button></form>
            <h2>{{Say("الجلسات السابقة", "Previous sessions")}}</h2><div id="sessions"></div>
            <p id="message" role="status"></p><div id="steps"></div><p id="progress"></p>
            <textarea id="text" rows="2" maxlength="500" aria-label="text"></textarea><div id="actions"></div>
            <script>
            const token = {{token}}, base = '/student/ai-learning/', $ = id => document.getElementById(id);
            const labels = {{labels}}, L = code => (view?.labels ?? labels)[code] ?? code;
            let view = null;
            const add = (parent, tag, text) => { const e = document.createElement(tag); e.textContent = text; parent.append(e); return e; };
            async function call(url, body) {
              $('message').textContent = '...'; const started = performance.now();
              document.querySelectorAll('button').forEach(b => b.disabled = true);
              try {
                const r = await fetch(base + url, body ? { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: token }, body: JSON.stringify(body) } : {});
                const data = await r.json().catch(() => ({}));
                $('message').textContent = `HTTP ${r.status}, ${((performance.now() - started) / 1000).toFixed(1)} s ${r.ok ? '' : (data.status ?? '') + ': ' + (data.message ?? '')}`;
                if (!r.ok && data.view) show(data.view);
                if (!r.ok && data.sessionId && !view) $('message').append(' ', Object.assign(document.createElement('button'), { textContent: L('Retry'), onclick: () => run(data.sessionId + '/tutor/open', { doubt: $('doubt').value || null, experimental: $('experimental').checked }) }));
                return r.ok ? data : null;
              } catch (e) { $('message').textContent = e; return null; }
              finally { document.querySelectorAll('button').forEach(b => b.disabled = false); }
            }
            async function run(url, body) { const data = await call(url, body); if (data) { show(data); $('text').value = ''; } }
            function show(v) {
              view = v; $('steps').replaceChildren(); $('actions').replaceChildren();
              for (const s of v.steps) {
                const box = add($('steps'), 'article', ''); add(box, 'strong', `${s.number}. ${L(s.kind)} ${s.feedback ? L(s.feedback.result) : ''} ${s.question ? L('LevelNumber') + ' ' + s.question.level + ', ' + L(s.question.kind) : ''} [${s.model ?? 'ORBIT'}]`);
                add(box, 'pre', s.text);
                if (s.question?.hint) add(box, 'pre', L('Hint') + ': ' + s.question.hint);
                if (s.feedback?.gap) add(box, 'pre', L('Gap') + ': ' + s.feedback.gap);
                if (s.feedback?.correctAnswer) add(box, 'pre', L('CorrectAnswer') + ': ' + s.feedback.correctAnswer);
                for (const c of s.citations) add(box, 'small', `${c.marker} ${c.sourceTitle}, p. ${c.pageStart}-${c.pageEnd} `);
              }
              $('progress').textContent = `${v.experimental ? L('Experimental') + '. ' : ''}${L(v.state)}. ${v.concepts.map(c => `${c.name}: ${L(c.mastery.level)} ${c.mastery.percent ?? '-'}% (${c.mastery.correct}/${c.mastery.answers}), ${L('LevelNumber')} ${c.level}, ${L(c.status)}` +
                (c.misconceptions ?? []).map(m => `, ${L('Misconception')}: ${m.text ?? '-'} (${L(m.status)})`).join('')).join(' | ')}. ${v.suggestion ? L(v.suggestion) : ''} ${v.masteryNote}`;
              const open = v.steps.map(s => s.question).filter(q => q?.open).pop();
              for (const action of v.allowedActions) add($('actions'), 'button', L(action)).onclick = () =>
                run(v.sessionId + '/tutor/turn', { turnId: crypto.randomUUID(), version: v.version, action, text: $('text').value || null, questionId: open?.id ?? null });
            }
            $('start').onsubmit = e => { e.preventDefault(); view = null; $('steps').replaceChildren(); $('actions').replaceChildren(); $('progress').textContent = '';
              run('tutor/start', { nodeId: $('node').value, topic: $('topic').value || null, doubt: $('doubt').value || null, language: $('language').value, experimental: $('experimental').checked }); };
            (async () => {
              const options = await call('tutor/options');
              for (const l of options?.lessons ?? []) { const o = add($('node'), 'option', l.path + (l.ready ? '' : ' (no sources)')); o.value = l.nodeId; o.disabled = !l.ready; o.selected = l.nodeId === options.selectedNodeId; }
              if (options) { $('language').value = options.language; $('experimentalRow').hidden = !options.experimentalAvailable; }
              for (const s of await call('tutor/sessions') ?? []) add($('sessions'), 'button', `${s.topic} (${L(s.state)}, ${s.correct}/${s.answers})`).onclick = () => run(s.sessionId + '/tutor');
            })();
            </script></html>
            """, "text/html", Encoding.UTF8);
    }
}
