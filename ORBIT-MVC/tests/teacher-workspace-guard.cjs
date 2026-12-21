// Fast, database-free checks for the teacher view contracts. Run from ORBIT-MVC.
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const assert = require('node:assert/strict');
const read = name => readFileSync(join(__dirname, '../Orbit.Web', name), 'utf8');
const teacher = name => read('Areas/Teacher/Views/' + name + '.cshtml');
const hub = read('Views/TeacherLessonWorkspace/Index.cshtml');
assert.match(hub, /href="\/lesson-planner\/new"/);
assert.ok(hub.indexOf('/lesson-planner/new') < hub.indexOf('@if (Model)'));
assert.match(hub, /@if \(Model\)[^}]+teacher\/lessons\/prepare/);
const draft = read('Views/TeacherAiStudio/Draft.cshtml');
assert.match(draft, /checked="@\(shareTargets.Count == 1\)"/);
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
