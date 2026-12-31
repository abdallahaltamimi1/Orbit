const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const view = name => readFileSync(join(__dirname, '../Orbit.Web/Views', name + '.cshtml'), 'utf8');
assert.match(view('TeacherLessons/Index'), /Redirect\("\/teacher\/lesson-workspace"\)/);
for (const name of ['TeacherAiStudio/_LessonHead', 'TeacherLessons/_LessonHeader', 'TeacherAiStudio/Index']) {
  assert.ok(view(name).includes('/teacher/lesson-workspace'), name);
  assert.ok(!view(name).includes('href="/teacher/lessons"'), name);
}
assert.ok(view('TeacherAiStudio/_LessonHead').includes('?view=archived'));
// Both kinds of saved lesson use the shared header, and sharing is a section of the documents stage.
for (const name of ['TeacherAiStudio/Lesson', 'TeacherAiStudio/Draft']) assert.ok(view(name).includes('_LessonHead'), name);
assert.ok(view('TeacherAiStudio/_LessonDocuments').includes('id="lw-share-t"'));
assert.ok(view('TeacherAiStudio/Index').includes('VideoSettings.Value.Enabled'));
console.log('Teacher navigation, saved list, share and video checks passed.');
