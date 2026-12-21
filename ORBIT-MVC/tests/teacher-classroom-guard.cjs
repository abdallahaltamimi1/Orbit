// Frontend contract checks. No database or network access.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.join(__dirname, '../Orbit.Web', file), 'utf8');
const submissions = read('Areas/Teacher/Views/TeacherAssignments/Submissions.cshtml');
assert.ok(submissions.includes('item.State == "Published" && item.ReleasedAt.HasValue && item.Score.HasValue'));
assert.ok(submissions.includes('published.Count > 0'));
assert.ok(submissions.includes('Class.Scope'));
assert.ok(submissions.includes('aria-current'));
assert.ok(read('Views/Recruitment/Job.cshtml').includes('Model.CanApply'));
assert.ok(read('Views/TeacherWorkspace/Profile.cshtml').includes('/account/teaching-profile#profile-visibility'));
assert.ok(read('Areas/Teacher/Views/TeacherInvitations/Inbox.cshtml').includes('item.Status == "Pending"'));
assert.ok(read('Views/Recruitment/Interview.cshtml').includes('status is "Scheduled" or "Cancelled" or "Completed"'));

// Every first-render link on the teacher journey must carry filters without waiting for JavaScript.
for (const file of [
  'Views/EducationalChannels/Index', 'Views/ChannelWorkspace/Details', 'Views/Shared/Channel/_ChannelAbout',
  'Views/SchoolChannels/Details', 'Views/EducationalAssignments/Index', 'Views/EducationalAssignments/Details',
  'Areas/Teacher/Views/TeacherAssignments/Submissions', 'Areas/Teacher/Views/TeacherAssignments/SubmissionReview'
]) {
  const view = read(file + '.cshtml');
  assert.ok(view.includes('@addTagHelper Orbit.Web.TagHelpers.TeacherChannelLinkTagHelper, Orbit.Web'), file);
  assert.ok(view.includes('orbit-channel-link href='), file);
}
const renderer = read('TagHelpers/TeacherChannelLinkTagHelper.cs');
assert.ok(renderer.includes('["tab", "schoolId", "yearId", "visibility", "search", "page"]'));
assert.ok(!renderer.includes('returnUrl'));
const run = require('node:vm');
const navigation = read('wwwroot/educational-channels/teacher-navigation.js');
const home = 'https://example.test';
function follow(page, target) {
  const link = {href: new URL(target, home).href};
  run.runInNewContext(navigation, {
    URL, URLSearchParams, location: new URL(page, home),
    document: {querySelectorAll: () => [link]}
  });
  return new URL(link.href);
}
const feed = '/channel-workspace/10000000-0000-0000-0000-000000000004';
const source = '/teacher/channels?tab=school&search=sample&page=2';
const target = follow(source + '&returnUrl=https://example.org', feed);
assert.equal(target.searchParams.get('list_page'), '2');
assert.equal(target.searchParams.has('returnUrl'), false);
assert.equal(follow(target, '/teacher/channels').href, home + source);
assert.equal(follow(source, 'https://example.org' + feed).search, '');
assert.equal(follow(source, '/jobs/jobs.html').search, '');
console.log('Teacher classroom and career checks passed');
