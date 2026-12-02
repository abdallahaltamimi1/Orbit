const assert = require("node:assert/strict");

module.exports = async function verifyEvaluations(fixture) {
    const {sql, token, people, sessions, sid, review, early, school, foreignSchool, year, section, assignments, root} = fixture;
    const {owner, peer, teacher, stranger, manager, foreignManager} = sessions;
    const endpoint = review + "/evaluation";
    const managerPath = "/schools/" + school.slice(1, -1) + "/evaluations";
    const foreignPath = "/schools/" + foreignSchool.slice(1, -1) + "/evaluations";
    const stamp = await token(teacher, review);
    const version = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
        FROM dbo.AssignmentEvaluations WHERE SubmissionId='${sid}';`);
    const post = (fields, actor=teacher, url=endpoint) => actor.post(url, {
        form:{Operation:"save", Feedback:"Evaluation draft evidence", __RequestVerificationToken:stamp, ...fields}
    });
    const release = fields => post({Operation:"release", Confirmed:"true", Version:version(), ...fields});

    const maximum = sql(`SELECT MaximumScore FROM dbo.EducationalAssignments WHERE Id=${assignments.early};`);
    assert.equal(maximum, "100.00");
    const draftInput = {Operation:"draft",Title:"Phase 13 score limit", Instructions:"Synthetic instructions", SectionIds:section.slice(1,-1),
        Deadline:"2090-06-01T12:00", __RequestVerificationToken:await token(teacher, root)};
    for (const MaximumScore of ["0","-1","10000.01","0.001"])
        assert.equal((await teacher.post(root,{form:{...draftInput, MaximumScore}})).status(),400);
    const draft = await teacher.post(root,{form:{...draftInput,MaximumScore:"25.75"}});
    assert.equal(draft.status(),302);
    const draftId = draft.headers().location.split("/").at(-1);
    assert.equal(sql(`SELECT MaximumScore FROM dbo.EducationalAssignments WHERE Id='${draftId}' AND SchoolId=${school};`), "25.75");
    assert.equal((await teacher.post(review.split("/submissions/")[0],{form:{...draftInput,MaximumScore:"50",
        Version:sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
            FROM dbo.EducationalAssignments WHERE Id=${assignments.early};`)}})).status(),409);

    assert.equal((await teacher.post(endpoint,{form:{Operation:"save",Score:"0"}})).status(),400);
    assert.equal((await stranger.get(review)).status(),404);
    assert.equal((await foreignManager.get(managerPath)).status(),302);
    assert.equal((await manager.get(foreignPath)).status(),302);
    assert.equal((await manager.post(endpoint,{form:{Operation:"save",Score:"0"}})).status(),302);
    assert.equal((await owner.post(endpoint,{form:{Operation:"save",Score:"0"}})).status(),302);
    const strangerStamp = await token(stranger,"/login");
    assert.equal((await post({Score:"0",__RequestVerificationToken:strangerStamp},stranger)).status(),404);
    assert.equal((await post({Score:"0"},teacher,endpoint.replace(sid.toLowerCase(),require("node:crypto").randomUUID()))).status(),404);
    for (const Score of ["-0.01","100.01","1.005","not-a-number"])
        assert.equal((await post({Score})).status(),400);

    const creates = await Promise.all([post({Score:"0", EvaluatorId:people.stranger.user.slice(1,-1),
        State:"Published", ReleasedAt:"2090-01-01"}), post({Score:"0"})]);
    assert.deepEqual(creates.map(r => r.status()).sort(), [302,409]);
    const initialVersion = version();
    const pending = await owner.get(early);
    assert.equal(pending.status(),200);
    assert.match(await pending.text(),/بانتظار التقييم/);
    for (const url of [early, root, root + "/submissions/mine", review.split("/submissions/")[0]]) {
        assert.doesNotMatch(await (await owner.get(url)).text(), /Evaluation draft evidence/);
    }
    assert.equal((await peer.get(review)).status(),302);
    assert.equal((await release({Confirmed:"false"})).status(),400);
    const updated = await post({Score:"100", Feedback:"First published evidence", Version:initialVersion});
    assert.equal(updated.status(),302);
    assert.equal((await release({Version:initialVersion})).status(),409);
    assert.equal((await release({Score:"0", Feedback:"Ignored release overpost"})).status(),302);
    let result = await (await owner.get(early)).text();
    assert.match(result,/First published evidence/);
    assert.match(result,/100 \/ 100/);
    assert.doesNotMatch(result,/Ignored release overpost|Evaluation draft evidence/);
    assert.doesNotMatch(await (await peer.get(early)).text(),/First published evidence/);

    assert.equal((await post({Score:"0", Feedback:"Corrected evidence", Version:version()})).status(),302);
    result = await (await owner.get(early)).text();
    assert.match(result,/First published evidence/);
    assert.doesNotMatch(result,/Corrected evidence/);
    const filters = new URLSearchParams({
        YearId:year.slice(1,-1), SectionId:section.slice(1,-1), TeacherId:people.teacher.user.slice(1,-1),
        AssignmentId:assignments.early.slice(1,-1), State:"Draft"
    });
    const overview = await manager.get(managerPath + "?" + filters);
    assert.equal(overview.status(),200, overview.ok() ? "" : (await overview.text()).slice(0,5000));
    assert.match(await overview.text(),/Corrected evidence/);
    assert.match(await overview.text(),/First published evidence/);
    assert.doesNotMatch(await (await foreignManager.get(foreignPath)).text(),/Corrected evidence/);
    assert.doesNotMatch(await (await manager.get(managerPath + "?YearId=" + require("node:crypto").randomUUID())).text(),/Corrected evidence/);
    assert.equal((await manager.post(managerPath,{form:{}})).status(),405);
    const correctionVersion = version();
    const releases = await Promise.all([release({Version:correctionVersion}), release({Version:correctionVersion})]);
    assert.deepEqual(releases.map(r => r.status()).sort(), [302,409]);
    result = await (await owner.get(early)).text();
    assert.match(result,/Corrected evidence/);
    assert.match(result,/0 \/ 100/);
    assert.doesNotMatch(result,/First published evidence/);
    filters.set("State","Corrected");
    assert.match(await (await manager.get(managerPath + "?" + filters)).text(),/Corrected evidence/);

    const history = sql(`SELECT CONCAT(a.Revision,':',a.Action COLLATE DATABASE_DEFAULT,':',COALESCE(CONVERT(varchar(10),a.OldScore),'NULL'),':',a.NewScore,':',
        COALESCE(a.OldState,'NULL'),':',a.NewState,':',IIF(a.ActorId=${people.teacher.user},1,0),':',DATEPART(tzoffset,a.OccurredAt))
        FROM dbo.AssignmentEvaluationAudits a JOIN dbo.AssignmentEvaluations e ON a.EvaluationId=e.Id
        WHERE e.SubmissionId='${sid}' ORDER BY a.Revision;`).split(/\r?\n/);
    assert.deepEqual(history,["1:Created:NULL:0.00:NULL:Draft:1:0","2:Edited:0.00:100.00:Draft:Draft:1:0",
        "3:Published:100.00:100.00:Draft:Published:1:0","4:Edited:100.00:0.00:Published:Draft:1:0",
        "5:Corrected:0.00:0.00:Draft:Published:1:0"]);
    assert.equal(sql(`SELECT COUNT(*) FROM sys.database_permissions
        WHERE major_id=OBJECT_ID('dbo.AssignmentEvaluationAudits') AND grantee_principal_id=DATABASE_PRINCIPAL_ID('public')
        AND state_desc='DENY' AND permission_name IN ('UPDATE','DELETE');`),"2");
    const reviewed = await (await teacher.get(review)).text();
    assert.match(reviewed,/Evaluation draft evidence/);
    assert.match(reviewed,/First published evidence/);
    assert.match(reviewed,/Corrected evidence/);

    return { managerPath, async archived() {
        assert.equal((await post({Score:"0",Version:version()})).status(),409);
        assert.match(await (await teacher.get(review)).text(),/Corrected evidence/);
        assert.match(await (await manager.get(managerPath)).text(),/Corrected evidence/);
        const eligible = await owner.get(early);
        assert.equal(eligible.status(),200);
        assert.match(await eligible.text(),/Corrected evidence/);
        sql(`UPDATE dbo.SchoolMemberships SET Status='Removed', EndedAt=SYSUTCDATETIME()
              WHERE SchoolId=${school} AND UserId=${people.manager.user};`);
        assert.equal((await manager.get(managerPath)).status(),302);
    }};
};

