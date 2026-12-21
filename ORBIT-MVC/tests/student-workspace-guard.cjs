// Offline regression checks. Run from ORBIT-MVC, without a web host or database.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const read = path => fs.readFileSync('Orbit.Web/' + path, 'utf8');
const view = file => read('Views/StudentAiLearning/' + file + '.cshtml');
assert.match(view('_ViewStart'), /IsDevelopment\(\) && .*StudentQuizPreview/);
assert.match(view('Session'), /if \(quizPreview\)[^]*_Quiz/);
assert.match(view('Session'), /\/practice"/);
assert.match(view('Index'), /_VideoStudio/);
assert.match(view('Index'), /data-sa-assistant/);
const script = read('wwwroot/student-ai/quiz.js');
assert.doesNotMatch(script, /innerHTML|localStorage|sessionStorage|eval\(/);
assert.match(script, /RequestVerificationToken/);
const keys = suffix => [...read('Resources/StudentAiResource' + suffix + '.resx')
  .matchAll(/<data name="((?:Quiz|Workspace)\.[^"]+)"/g)].map(m => m[1]).sort();
assert.ok(keys('').length > 0);
assert.deepEqual(keys(''), keys('.en'));
assert.equal(new Set(keys('')).size, keys('').length);
console.log('Student workspace gate, legacy practice, video, assistant, privacy and resource parity checks passed.');
