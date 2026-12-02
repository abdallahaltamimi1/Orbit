const assert = require("node:assert/strict");
const {randomUUID} = require("node:crypto");

module.exports = async function verifyMonitoring(fixture) {
    const {sql, token, people, sessions, school, foreignSchool, year, section, channel, assignments} = fixture;
    const {owner, teacher, manager, foreignManager, stranger} = sessions;
    const root = "/schools/" + school.slice(1,-1) + "/academic-monitoring";
    const create = root + "/create";
    const foreignRoot = "/schools/" + foreignSchool.slice(1,-1) + "/academic-monitoring";
    const key = (query) => sql(query).toLowerCase();
    const placement = key(`SELECT Id FROM dbo.EnrollmentPlacements WHERE EnrollmentId=${people.owner.enrollment};`);
    const otherPlacement = key(`SELECT Id FROM dbo.EnrollmentPlacements WHERE EnrollmentId=${people.otherSection.enrollment};`);
    const foreignPlacement = key(`SELECT Id FROM dbo.EnrollmentPlacements WHERE EnrollmentId=${people.foreign.enrollment};`);
    const teaching = key(`SELECT Id FROM dbo.TeachingAssignments WHERE SchoolId=${school} AND SectionId=${section};`);
    const otherTeaching = key(`SELECT Id FROM dbo.TeachingAssignments WHERE SchoolId=${school} AND SectionId<>${section};`);
    const version = (location) => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
        FROM dbo.MonitoringRecords WHERE Id='${location.split("/").at(-1)}' AND SchoolId=${school};`);
    const ok = async (actor, url) => {
        const response = await actor.get(url);
        const body = await response.text();
        assert.equal(response.status(),200, response.ok() ? url : body.slice(0,4200));
        return body.replace(/&#x([0-9a-f]+);/gi, (_, hex) => String.fromCodePoint(parseInt(hex, 16)));
    };
    const fields = {PlacementId:placement, TeachingAssignmentId:teaching, Kind:"Attendance",
        Classification:"Present", Notes:"Private synthetic attendance"};
    await ok(teacher,create);
    await ok(manager,create);
    const teacherStamp = await token(teacher,create);
    const managerStamp = await token(manager,create);
    const send = (actor,url,stamp,form) => actor.post(url,{form:{...form,__RequestVerificationToken:stamp}});
    const add = (actor, form) => send(actor,create,actor === teacher ? teacherStamp : managerStamp,form);
    assert.equal((await owner.get(root)).status(),302);
    assert.equal((await owner.get(create)).status(),302);
    assert.equal((await foreignManager.get(root)).status(),302);
    assert.equal((await teacher.get(foreignRoot)).status(),302);
    assert.equal((await teacher.post(create,{form:fields})).status(),400);
    for (const invalid of [
        {PlacementId:foreignPlacement}, {PlacementId:randomUUID()}, {PlacementId:otherPlacement},
        {TeachingAssignmentId:otherTeaching}, {TeachingAssignmentId:randomUUID()}, {TeachingAssignmentId:""},
        {Kind:"Behavior",Classification:"Late"}, {Kind:"Performance",Classification:"",Notes:" "},
        {Kind:"Note",Classification:"Present"}, {Kind:"Unexpected"}
    ]) assert.equal((await add(teacher,{...fields,...invalid})).status(),400);

    const attendance = await add(teacher,{...fields,SchoolId:foreignSchool.slice(1,-1),CreatedById:people.stranger.user.slice(1,-1),
        AcademicYearId:randomUUID(),SectionId:randomUUID()});
    assert.equal(attendance.status(),302);
    const record = attendance.headers().location;
    assert.match(await ok(teacher,record),/Private synthetic attendance/);
    assert.match(await ok(manager,record),/Private synthetic attendance/);
    assert.equal((await owner.get(record)).status(),302);
    assert.equal((await foreignManager.get(foreignRoot + "/" + record.split("/").at(-1))).status(),404);
    assert.equal((await teacher.get(root+"/"+randomUUID())).status(),404);

    const behavior = await add(manager,{PlacementId:placement,Kind:"Behavior",Classification:"Concern",Notes:"Behavior observation"});
    assert.equal(behavior.status(),302);
    const behaviorPath = behavior.headers().location;
    assert.match(await ok(teacher,behaviorPath),/Behavior observation/);
    assert.equal((await send(teacher,behaviorPath,teacherStamp,{Version:version(behaviorPath),Classification:"Positive"})).status(),302);
    assert.equal((await send(manager,behaviorPath,managerStamp,{Version:version(behaviorPath),Classification:"Neutral",
        Notes:"Manager edit"})).status(),302);
    const performance = await add(teacher,{...fields,Kind:"Performance",Classification:"",Notes:"Descriptive performance observation"});
    assert.equal(performance.status(),302);

    const original = version(record);
    const edits = await Promise.all(["Absent","Late"].map(Classification => send(teacher,record,teacherStamp,
        {Version:original,Classification,Notes:"Teacher attendance update"})));
    assert.deepEqual(edits.map(response => response.status()).sort(),[302,409]);
    assert.equal((await send(manager,record,managerStamp,{Version:version(record),Classification:"Present",
        Notes:"Manager attendance update",Kind:"Note",PlacementId:otherPlacement})).status(),302);
    const audit = sql(`SELECT CONCAT(a.Action COLLATE DATABASE_DEFAULT,':',COALESCE(a.OldClassification,'NULL'),':',
        a.NewClassification,':',IIF(a.ActorId=${people.teacher.user},'teacher','manager'),':',DATEPART(tzoffset,a.OccurredAt))
        FROM dbo.MonitoringAudits a JOIN dbo.MonitoringRecords r ON r.Id=a.RecordId
        WHERE r.Id='${record.split("/").at(-1)}' AND r.PlacementId='${placement}' AND r.CreatedById=${people.teacher.user}
        AND r.Kind='Attendance' ORDER BY a.OccurredAt;`).split(/\r?\n/);
    assert.equal(audit.length,3);
    assert.equal(audit[0],"Created:NULL:Present:teacher:0");
    assert.match(audit[1],/^Edited:Present:(Absent|Late):teacher:0$/);
    assert.match(audit[2],/^Edited:(Absent|Late):Present:manager:0$/);
    assert.equal(sql(`SELECT COUNT(*) FROM sys.database_permissions WHERE major_id=OBJECT_ID('dbo.MonitoringAudits')
        AND grantee_principal_id=DATABASE_PRINCIPAL_ID('public') AND state_desc='DENY' AND permission_name IN ('UPDATE','DELETE');`),"2");

    // Give the otherwise unauthorized teacher a valid assignment in the other section and a different subject.
    const otherSubject = randomUUID();
    sql(`BEGIN TRANSACTION;
        INSERT dbo.SchoolSubjects(Id,SchoolId,Name,NormalizedName) VALUES ('${otherSubject}',${school},'Other subject','OTHER SUBJECT');
        INSERT dbo.SchoolTeachers(Id,SchoolId,TeacherId) VALUES (${people.stranger.member},${school},${people.stranger.profile});
        INSERT dbo.TeachingAssignments(SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId)
            SELECT ${school},${year},p.SectionId,'${otherSubject}',${people.stranger.member}
            FROM dbo.EnrollmentPlacements p WHERE p.Id='${otherPlacement}';
        COMMIT;`);
    assert.equal((await stranger.get(record)).status(),404);
    const empty = await ok(stranger,root);
    assert.doesNotMatch(empty,/Private synthetic attendance|Manager attendance update/);
    assert.match(empty,/id="submission-rate"><bdi>—<\/bdi> \(0 من 0\)/);
    assert.match(empty,/id="evaluation-average"><bdi>—<\/bdi>/);

    // A 25/50 release and an existing 0/100 release average to 25%, even with a pending 50/50 correction.
    const channelPath = "/school-channels/" + channel.slice(1,-1) + "/assignments";
    const submissionId = key(`SELECT Id FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.concurrent};`);
    const review = channelPath + "/" + assignments.concurrent.slice(1,-1) + "/submissions/" + submissionId;
    const gradeStamp = await token(teacher,review);
    const grade = form => send(teacher,review+"/evaluation",gradeStamp,form);
    const gradeVersion = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
        FROM dbo.AssignmentEvaluations WHERE SubmissionId='${submissionId}';`);
    assert.equal((await grade({Operation:"save",Score:"25",Feedback:"Mixed maximum example"})).status(),302);
    assert.equal((await grade({Operation:"release",Version:gradeVersion(),Confirmed:"true"})).status(),302);
    assert.equal((await grade({Operation:"save",Version:gradeVersion(),Score:"50",Feedback:"Private pending correction"})).status(),302);
    const filters = "?YearId=" + year.slice(1,-1) + "&SectionId=" + section.slice(1,-1);
    for (const actor of [teacher,manager]) {
        const stats = await ok(actor,root+filters);
        assert.match(stats,/id="submission-rate"><bdi>33\.33%<\/bdi> \(4 من 12\)/);
        assert.match(stats,/id="late-rate"><bdi>25%<\/bdi> \(1 من 4\)/);
        assert.match(stats,/id="evaluation-average"><bdi>25%<\/bdi>/);
        assert.doesNotMatch(stats,/Private pending correction/);
    }

    const notes = [];
    for (let i=0;i<26;i++) {
        const response = await add(manager,{PlacementId:placement,Kind:"Note",Notes:"Synthetic monitoring note " + i});
        assert.equal(response.status(),302);
        notes.push(response.headers().location);
    }
    const first = await ok(manager,root+filters+"&Kind=Note");
    assert.ok(first.indexOf(notes.at(-1)) >= 0 && first.indexOf(notes.at(-1)) < first.indexOf(notes.at(-2)));
    assert.ok(!first.includes(notes[0]) && !first.includes(performance.headers().location));
    assert.match(first,/href="[^"]*Page=2"[^>]*>التالية/);
    const second = await ok(manager,root+filters+"&Kind=Note&Page=2");
    assert.ok(second.includes(notes[0]) && !second.includes(notes[1]));
    assert.match(second,/السابقة/);

    return {root, record, async archived() {
        assert.match(await ok(manager,record),/Manager attendance update/);
        assert.match(await ok(teacher,record),/Manager attendance update/);
        assert.match(await ok(manager,root+filters),/id="evaluation-average"><bdi>25%<\/bdi>/);
        assert.equal((await send(manager,record,managerStamp,{Version:version(record),Classification:"Absent"})).status(),409);
        assert.equal((await add(teacher,fields)).status(),400);
    }, async revoked() {
        assert.equal((await teacher.get(record)).status(),302);
        assert.equal((await manager.get(record)).status(),302);
    }};
};

