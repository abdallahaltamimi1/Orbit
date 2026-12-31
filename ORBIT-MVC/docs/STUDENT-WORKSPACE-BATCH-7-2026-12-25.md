# Student workspace, batch 7 (2026-12-25)

Uncommitted. No migration, no change to the main database, no hosted AI request, no browser test. The AI engines were not changed.

## 1. Channels, likes and comments

- Cause of the fault: a student could open a teacher's public channel without joining it. The server accepts likes and comments from members only, which is right, but the page showed a like count that did nothing, no comment form and no way to join. "My Channels" also listed such channels as if they were the student's own.
- Now the page has a Join button, and the list separates own channels from public channels to join. Endpoints, tokens and tables were correct and stay as they were.
- A student who opens `/school-channels` comes to `/channel-workspace`. One header and one row of tabs for students, teachers and schools: All posts, Lessons, Announcements, Files, Assignments, Plans.
- Editing and deleting an own comment changes only the card. The author of a post is told about a like (once for each student) and about a comment, never about an own action.
- Participation figures already count comments. Likes are not counted, as before.

## 2. Meetings

`/meetings/learning` shows a student the teacher, the subject or channel, and "Individual invitation" or "Whole channel". Access, links and notifications are those of batch 6.

## 3. Book Exchange

- It was never deleted. Its link was shown only to students enrolled in a school, although the server lets every active student use listings without a school.
- New: notifications for a new request and for the answer; subjects in the language of the page.
- Old "sale" and "lend" listings stay hidden from others, as decided earlier. Contacts appear only after a request is accepted.

## 4. Achievements (deferred by the owner on 2026-12-25)

Hidden from the sidebar. The implementation below is kept, and neither proposed table is created.

- `Data/StudentProgress.cs` calculates points, level, badges, challenges and days in a row from recorded activities on every visit. The page writes nothing, so repeating a visit or a form cannot add points.
- Rules are in `appsettings.json`, `Orbit:StudentRewards`: session 20, assignment on time 30, answered comment 5, weekly challenge 50, levels at 100, 300, 700 and 1500.
- Limits: the same lesson once; three lessons in a day; an AI lesson needs a correct answer or half of its quiz; a comment counts only when the teacher or the author of the post answered it, once for each post and five in a week.
- Rows in `StudentAchievements` keep the points they were stored with.
- Days and weeks are those of Jordan. A week begins on Sunday.

### Not possible without a migration

- Laboratory: ORBIT records only the first experiment (15 points, or 20 in old rows). The rule of 25 points and the challenge "two experiments" need a record of each experiment. The third weekly challenge is therefore "learn on four different days".
- Because points are calculated, they can fall when their source is deleted (an AI lesson, a comment) or when the rules change.

Smallest change, deferred, not written:

1. `StudentXpAwards`: Id, UserId, Source varchar(24), SourceKey varchar(80), Xp int, AwardedAt; unique on (UserId, Source, SourceKey). `StudentAchievements` stays as it is.
2. `StudentLabExperiments`: Id, UserId, ExperimentKey varchar(40), ResultJson, CompletedAt. It is of use only when the laboratory sends results to the server, which is deferred.

## 5. Sidebar

Learning, Activities and General as requested. The timetable and the school announcements open from Home, and the assistant can still suggest them (`WorkspaceNavigation.EnrolledStudentPages`).

Checks: `tests/AiIntegrationChecks/ReportFigureChecks.Batch7.cs`.
