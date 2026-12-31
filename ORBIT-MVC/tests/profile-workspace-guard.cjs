// Account surface and recruitment boundaries. Does not require a server or student data.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.join(__dirname, '../Orbit.Web', file), 'utf8');
const account = read('Views/Account/Profile.cshtml');
assert.ok(account.includes('_TeacherProfileNav'));
const accountLinks = account + read('Views/Shared/_TeacherProfileNav.cshtml') + read('Views/Account/TeachingProfile.cshtml');
const editor = read('Views/Account/TeachingProfile.cshtml');
const portfolio = read('Views/TeacherWorkspace/Profile.cshtml');
const placements = read('Views/Shared/_ProfilePlacements.cshtml');

for (const role of ['Admin', 'School', 'Teacher', 'Student']) {
  assert.ok(account.includes('IsInRole("' + role + '")'), role);
}
for (const route of ['/account/change-email', '/account/change-password', '/account/notification-preferences',
  'asp-controller="Public" asp-action="Settings"', 'AppRoutes.TeacherProfile', '/account/teaching-profile', '"Logout", "Account"']) {
  assert.ok(accountLinks.includes(route), route);
}
assert.ok(account.includes('!student && !string.IsNullOrWhiteSpace(email)'));
assert.ok(account.includes('item.Status == "Approved" && item.MembershipStatus == "Active"'));
assert.doesNotMatch(placements, /Attendance|Score|Exam|Contact|Email|StudentId|Address|QuizAttempts/);
assert.doesNotMatch(portfolio, /ClaimTypes.Email|Model.Contact|Model.Address|Model.Enrollments/);
assert.ok(portfolio.includes('@if (Model.HasCv)'));
assert.match(portfolio, /@if \(owner\)\s*\{\s*<section[^>]*pf-visibility[\s\S]*?profileCard=sharing/);
assert.ok(portfolio.includes('?id={Model.Id}&schoolId={Model.SchoolId}'));
assert.ok(editor.includes('data-pf-result') && editor.includes('Model.ShareWithSchools'));
assert.ok(!editor.split('return;')[0].includes('Model.Version'));
assert.ok(read('Views/Activity/Preferences.cshtml').includes('asp-for="Version"'));
assert.ok(portfolio.includes('/account/teaching-profile#profile-visibility'));
assert.ok(editor.includes('enctype="multipart/form-data"'));
assert.ok(editor.includes('name="cv"') && editor.includes('name="removeCv"'));
for (const name of ['PrimarySubjectId', 'Version', 'Available', 'ShareWithSchools', 'ShareCV', 'NotifyInterest']) {
  assert.ok(editor.includes('asp-for="' + name + '"'), name);
}
for (const page of ['EditProfile', 'ChangeEmail', 'ChangePassword', 'ConfirmEmailChange', 'TeachingProfile']) {
  const html = read('Views/Account/' + page + '.cshtml');
  assert.match(html, /@Html\.AntiForgeryToken\(\)/);
  assert.match(html, /method="post"/);
}
const resources = ['', '.en'].map(ext => read('Resources/WorkspaceResource' + ext + '.resx'));
const views = ['Account/Profile', 'Account/EditProfile', 'Account/TeachingProfile', 'Account/ChangePassword',
  'Account/ChangeEmail', 'Account/ConfirmEmailChange', 'Account/SecurityMessage', 'Shared/_TeacherProfileNav',
  'Shared/_ProfilePlacements', 'LearningWorkspace/TeachingProfile'];
for (const file of views) {
  const keys = read('Views/' + file + '.cshtml').match(/"Personal\.[a-zA-Z]+"/g) || [];
  for (const key of keys) for (const res of resources) assert.ok(res.includes('name=' + key), file + ' ' + key);
}
console.log('Profile privacy, routes, forms and bilingual resources passed.');
