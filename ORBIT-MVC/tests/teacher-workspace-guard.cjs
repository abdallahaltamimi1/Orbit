// Fast, database-free checks for the teacher view contracts. Run from ORBIT-MVC.
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const assert = require('node:assert/strict');
const read = name => readFileSync(join(__dirname, '../Orbit.Web', name), 'utf8');
const teacher = name => read('Areas/Teacher/Views/' + name + '.cshtml');
const hub = read('Views/TeacherLessonWorkspace/Index.cshtml');
// Owner decision 2026-12-22: no manual entry and no separate video card here; saved plans stay, video is part of Lesson Studio.
for (const view of [hub, teacher('TeacherDashboard/Dashboard'), teacher('TeacherDashboard/Resources'), teacher('LessonPlans/Index'), read('Views/TeacherLessons/_LessonHeader.cshtml')])
  assert.doesNotMatch(view, /\/lesson-planner\/new/);
assert.doesNotMatch(hub, /studio=video/);
assert.match(read('Areas/Teacher/Controllers/LessonPlansController.cs'), /HttpGet\("new"\)\]\s+public IActionResult Create\(\) => Redirect/);
// Opening a page never creates an order: every purchase starts with a POST.
for (const view of ['Views/Subscriptions/Details.cshtml', 'Views/Subscriptions/Student.cshtml', 'Views/Public/Plans.cshtml'])
  assert.doesNotMatch(read(view), /<a [^>]*href="(@upgradeUrl|@renewUrl|@buyUrl|\/commercial\/)/);
assert.ok(hub.includes('asp-controller="LessonPlans" asp-action="Index"') && !hub.includes('ls-video-title'));
assert.match(hub, /@if \(Model\)[^}]+teacher\/lessons\/prepare/);
const draft = read('Views/TeacherAiStudio/_LessonDocuments.cshtml') + read('Views/TeacherAiStudio/_LessonChannels.cshtml');
assert.match(draft, /data-job="TeacherLessonVideo"[\s\S]*?name="lesson" value="@id"/);
assert.doesNotMatch(read('Views/Recruitment/Meetings.cshtml') + teacher('TeacherDashboard/Dashboard'), /\/meetings\/learning/);
assert.match(draft, /checked="@\(Model.Count == 1\)"/);
assert.match(draft, /name="approved" value="true" required/);
assert.match(draft, /id="tl-share-dialog"[\s\S]*?name="version" value="@version"/);
assert.doesNotMatch(read('wwwroot/shared/ai-jobs.js'), /job\.progress/);
assert.doesNotMatch(teacher('TeacherDashboard/Dashboard'), /ProfilePercent/);
assert.match(read('Views/Recruitment/Job.cshtml'), /else if \(Model.CanApply\)[^}]+method="post"/);
assert.match(teacher('TeacherInvitations/Inbox'), /<dialog[\s\S]*?data-o-close autofocus/);
assert.doesNotMatch(teacher('TeacherAssignments/Submissions'), /EvaluationStatus\(/);
for (const view of ['LessonTemplates/Index','LessonTemplates/Editor']) {
  assert.doesNotMatch(teacher(view), /[\u0600-\u06ff]/);
}
console.log('Teacher planning, draft sharing, jobs, recruitment and localization guards passed.');
