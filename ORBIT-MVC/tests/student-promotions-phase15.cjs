const assert = require("node:assert/strict");
const {randomUUID} = require("node:crypto");

module.exports = async function verifyPromotions(fixture) {
    const {sql,token,people,sessions,school,foreignSchool,year,section,promotionStudents} = fixture;
    const {manager,foreignManager,teacher,owner,otherSection} = sessions;
    const schoolId = school.slice(1,-1);
    const yearId = year.slice(1,-1);
    const root = "/schools/" + schoolId + "/promotions";
    const years = "/schools/" + schoolId + "/academic-years";
    const sourceRoster = years + "/" + yearId + "/roster";
    const [promoted,repeated,excluded,duplicate] = promotionStudents;
    const targetGrade = randomUUID(), finalGrade = randomUUID(), finalSection = randomUUID();
    const promotedSection = randomUUID(), repeatedSection = randomUUID(), alternateSection = randomUUID();
    const guid = () => "'" + randomUUID() + "'";
    const fixtures = [promoted,repeated,excluded,duplicate].map(student => ({student,member:guid(),enrollment:guid()}));
    const grade = sql(`SELECT GradeId FROM dbo.Sections WHERE Id=${section};`).toLowerCase();
    const form = (actor,url,csrf,fields) => actor.post(url,{form:{...fields,__RequestVerificationToken:csrf}});
    const read = async (actor,url) => {
        const response = await actor.get(url);
        const html = await response.text();
        assert.equal(response.status(),200,response.ok() ? url : html.slice(0,4200));
        return html;
    };
    const yearStamp = await token(manager,years);
    const targetName = "Phase 15 upcoming";
    assert.equal((await form(manager,years+"/save",yearStamp,{Name:targetName,StartDate:"2100-01-01",EndDate:"2100-12-31"})).status(),302);
    const target = sql(`SELECT Id FROM dbo.AcademicYears WHERE SchoolId=${school} AND Name='${targetName}';`).toLowerCase();
    assert.match(target,/^[a-f0-9-]{36}$/);
    const targetRoster = years + "/" + target + "/roster";
    const index = root + "?SourceYearId=" + yearId + "&TargetYearId=" + target;
    assert.equal((await manager.get(root+"?SourceYearId="+yearId+"&TargetYearId="+yearId)).status(),400);
    assert.equal((await teacher.get(root)).status(),302);
    assert.equal((await owner.get(root)).status(),302);
    assert.equal((await manager.get("/schools/"+foreignSchool.slice(1,-1)+"/promotions")).status(),302);
    sql(`BEGIN TRANSACTION;
        UPDATE dbo.Grades SET NumericLevel=8 WHERE SchoolId=${school} AND Id='${grade}';
        INSERT dbo.Grades(Id,SchoolId,Name,NormalizedName,NumericLevel) VALUES
          ('${targetGrade}',${school},'Grade 9','GRADE 9',9),('${finalGrade}',${school},'Grade 12','GRADE 12',12);
        INSERT dbo.Sections(Id,SchoolId,AcademicYearId,GradeId,Name,NormalizedName) VALUES
          ('${finalSection}',${school},${year},'${finalGrade}','Final section','FINAL SECTION'),
          ('${promotedSection}',${school},'${target}','${targetGrade}','Next section','NEXT SECTION'),
          ('${repeatedSection}',${school},'${target}','${grade}','Repeat section','REPEAT SECTION'),
          ('${alternateSection}',${school},'${target}','${grade}','Alternate section','ALTERNATE SECTION');
        INSERT dbo.SchoolMemberships(SchoolId,UserId,MembershipRole,Status)
            VALUES (${school},${people.foreignManager.user},'Manager','Pending');
        ${fixtures.map((row,i)=>`INSERT dbo.Students(Id,FullName) VALUES (${row.student},'Promotion student ${i}');
            INSERT dbo.SchoolStudents(Id,SchoolId,StudentId,StudentCode,NormalizedCode)
              VALUES (${row.member},${school},${row.student},'promotion-${i}','PROMOTION-${i}');
            INSERT dbo.StudentEnrollments(Id,SchoolId,AcademicYearId,SchoolStudentId,StudentId)
              VALUES (${row.enrollment},${school},${year},${row.member},${row.student});
            INSERT dbo.EnrollmentPlacements(SchoolId,AcademicYearId,EnrollmentId,SectionId,EffectiveFrom,GradeNameSnapshot,SectionNameSnapshot,ActorId)
              VALUES (${school},${year},${row.enrollment},${section},SYSUTCDATETIME(),'Fixture','Section A',${people.manager.user});`).join("\n")}
        COMMIT;`);
    assert.equal((await foreignManager.get(root)).status(),302);
    const sourceVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
        FROM dbo.StudentEnrollments WHERE Id=${people.otherSection.enrollment};`);
    const move = await form(manager,sourceRoster+"/save",await token(manager,sourceRoster),{
        EnrollmentId:people.otherSection.enrollment.slice(1,-1),GradeId:finalGrade,SectionId:finalSection,
        Version:sourceVersion,Reason:"Fixture move to final grade",Confirmed:"true"
    });
    assert.equal(move.status(),302);
    const sourceHistory = () => sql(`SELECT COUNT(*) FROM dbo.EnrollmentPlacements WHERE SchoolId=${school} AND AcademicYearId=${year};`);
    const originalHistory = sourceHistory();

    const rosterStamp = await token(manager,targetRoster);
    const enroll = (row, GradeId=targetGrade, SectionId=promotedSection) => form(manager,targetRoster+"/save",rosterStamp,
        {SchoolStudentId:row.member.slice(1,-1),GradeId,SectionId,Confirmed:"true"});
    assert.equal((await enroll(fixtures[3])).status(),302);
    const page = await read(manager,index);
    assert.match(page,/name="Choices\[0\]\.EnrollmentId"/);
    assert.match(page,/<option value="Graduate" selected="selected">/);
    const csrf = await token(manager,index);
    const choice = (row,Outcome,SectionId) => ({EnrollmentId:row.enrollment.slice(1,-1),Selected:"true",Outcome,SectionId:SectionId || ""});
    const choices = [
        choice(fixtures[0],"Promote",promotedSection), choice(fixtures[1],"Repeat",repeatedSection),
        choice(fixtures[2],"Exclude"), choice(people.otherSection,"Graduate")
    ];
    const preview = (items,targetYear=target) => form(manager,root+"/preview",csrf,{
        SourceYearId:yearId,TargetYearId:targetYear,
        ...Object.fromEntries(items.flatMap((row,i)=>Object.entries(row).map(([name,value])=>[`Choices[${i}].${name}`,value])))
    });
    const ticket = async (items) => {
        const response = await preview(items);
        const body = await response.text();
        assert.equal(response.status(),200,response.ok() ? "" : body.slice(0,4000));
        return {body,token:body.match(/name="Token" value="([^"]+)"/)?.[1]};
    };
    for (const item of [
        choice(fixtures[0],"Promote"), choice(fixtures[0],"Promote",repeatedSection),
        choice(fixtures[0],"Graduate"), choice(fixtures[3],"Promote",promotedSection),
        choice(people.foreign,"Promote",promotedSection), choice(people.otherSection,"Promote",promotedSection),
        choice(fixtures[0],"Promote",randomUUID())
    ]) assert.equal((await ticket([item])).token,undefined);
    assert.equal((await preview(choices,yearId)).status(),400);
    assert.equal((await preview([choices[0],choices[0]])).status(),400);
    assert.equal((await manager.post(root+"/preview",{form:{SourceYearId:yearId,TargetYearId:target}})).status(),400);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.PromotionBatches WHERE SchoolId=${school};`),"0");
    const execute = (Token,Confirmed="true") => form(manager,root+"/execute",csrf,{Token,Confirmed});
    const stale = await ticket(choices);
    assert.ok(stale.token);
    assert.equal((await execute(stale.token,"false")).status(),400);
    assert.equal((await execute(stale.token+"Z")).status(),409);
    sql(`UPDATE dbo.Sections SET Name='Updated next section' WHERE SchoolId=${school} AND Id='${promotedSection}';`);
    assert.equal((await execute(stale.token)).status(),409);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.StudentEnrollments WHERE SchoolId=${school} AND AcademicYearId='${target}';`),"1");

    const first = await ticket(choices), competing = await ticket(choices);
    assert.ok(first.token && competing.token && first.token !== competing.token);
    const executed = await Promise.all([execute(first.token),execute(competing.token)]);
    assert.deepEqual(executed.map(result=>result.status()).sort(),[302,409]);
    const winner = executed.findIndex(result=>result.status()===302);
    const batch = executed[winner].headers().location;
    assert.equal((await execute(winner===0 ? first.token : competing.token)).headers().location,batch);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.PromotionBatches WHERE SchoolId=${school};`),"1");
    const batchId = batch.split("/").at(-1);
    assert.match(await read(manager,batch),/Updated next section/);
    assert.equal((await foreignManager.get(batch)).status(),302);
    assert.equal((await manager.get(root+"/"+randomUUID())).status(),404);
    const outcome = sql(`SELECT CONCAT(d.Outcome COLLATE DATABASE_DEFAULT,':',IIF(d.TargetEnrollmentId IS NULL,0,1),':',
        IIF(b.ExecutedById=${people.manager.user},1,0),':',DATEPART(tzoffset,b.ExecutedAt))
        FROM dbo.PromotionDecisions d JOIN dbo.PromotionBatches b ON d.BatchId=b.Id
        WHERE b.Id='${batchId}' AND d.SchoolId=${school} ORDER BY d.Outcome;`).split(/\r?\n/);
    assert.deepEqual(outcome,["Exclude:0:1:0","Graduate:0:1:0","Promote:1:1:0","Repeat:1:1:0"]);
    assert.equal(sourceHistory(),originalHistory);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.StudentEnrollments WHERE SchoolId=${school} AND AcademicYearId='${target}';`),"3");
    assert.equal((await enroll(people.otherSection)).status(),409);
    assert.equal((await otherSection.get("/account")).status(),200);

    const decision = Outcome => sql(`SELECT Id FROM dbo.PromotionDecisions WHERE SchoolId=${school} AND BatchId='${batchId}' AND Outcome='${Outcome}';`).toLowerCase();
    const correction = Outcome => batch+"/decisions/"+decision(Outcome)+"/correct";
    const correctionStamp = await token(manager,batch);
    const correct = (Outcome,Reason,Confirmed="true") => form(manager,correction(Outcome),correctionStamp,{Reason,Confirmed});
    assert.equal((await correct("Promote"," ")).status(),400);
    assert.equal((await correct("Promote","Fixture correction","false")).status(),400);
    assert.equal((await correct("Promote","Withdraw incorrect future placement")).status(),302);
    assert.equal((await correct("Promote","Duplicate correction")).status(),409);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.StudentEnrollments e JOIN dbo.EnrollmentPlacements p ON e.Id=p.EnrollmentId
        WHERE e.SchoolId=${school} AND e.StudentId=${promoted} AND e.AcademicYearId='${target}'
            AND e.Status='Withdrawn' AND p.EffectiveTo=e.EndedAt AND p.EffectiveTo>p.EffectiveFrom;`),"1");
    assert.equal((await correct("Graduate","Revoke incorrect graduation")).status(),302);
    assert.equal((await enroll(people.otherSection)).status(),302);

    const [repeatId,repeatStamp] = sql(`SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2))
        FROM dbo.StudentEnrollments WHERE SchoolId=${school} AND StudentId=${repeated} AND AcademicYearId='${target}';`).split(":");
    assert.equal((await form(manager,targetRoster+"/save",rosterStamp,{EnrollmentId:repeatId,GradeId:grade,SectionId:alternateSection,
        Version:repeatStamp,Reason:"Fixture downstream placement",Confirmed:"true"})).status(),302);
    assert.equal((await correct("Repeat","Unsafe automatic rollback")).status(),409);
    assert.equal(sql(`SELECT Status FROM dbo.AcademicYears WHERE SchoolId=${school}
        AND Id IN (${year},'${target}') ORDER BY StartDate;`),"Active\r\nUpcoming");
    assert.equal((await form(manager,years+"/save",yearStamp,{Name:"Fixture later year",StartDate:"2101-01-01",EndDate:"2101-12-31"})).status(),302);
    const laterYear = sql(`SELECT Id FROM dbo.AcademicYears WHERE SchoolId=${school} AND Name='Fixture later year';`).toLowerCase();
    const laterSection = randomUUID();
    sql(`INSERT dbo.Sections(Id,SchoolId,AcademicYearId,GradeId,Name,NormalizedName)
        VALUES ('${laterSection}',${school},'${laterYear}','${grade}','Later section','LATER SECTION');`);
    const laterRoster = years + "/" + laterYear + "/roster";
    assert.equal((await form(manager,laterRoster+"/save",await token(manager,laterRoster),{
        SchoolStudentId:fixtures[1].member.slice(1,-1),GradeId:grade,SectionId:laterSection,Confirmed:"true"
    })).status(),302);
    const blocked = await correct("Repeat","Cannot withdraw with later enrollment");
    assert.equal(blocked.status(),409);
    const blockedMessage = (await blocked.text()).replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16)));
    assert.match(blockedMessage,/يوجد تسجيل لاحق يمنع التصحيح الآلي/);
    assert.match(await read(manager,batch),/Withdraw incorrect future placement/);
    assert.match(await read(manager,batch),/Revoke incorrect graduation/);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.PromotionCorrections c JOIN dbo.PromotionDecisions d ON c.DecisionId=d.Id
        WHERE d.SchoolId=${school} AND c.ActorId=${people.manager.user} AND DATEPART(tzoffset,c.CorrectedAt)=0;`),"2");
    assert.equal(sql(`SELECT COUNT(*) FROM sys.database_permissions WHERE major_id IN (OBJECT_ID('dbo.PromotionBatches'),
        OBJECT_ID('dbo.PromotionDecisions'),OBJECT_ID('dbo.PromotionCorrections')) AND grantee_principal_id=DATABASE_PRINCIPAL_ID('public')
        AND state_desc='DENY' AND permission_name IN ('UPDATE','DELETE');`),"6");
    assert.equal(sourceHistory(),originalHistory);

    return {index,batch,async archived() {
        assert.equal((await preview(choices)).status(),400);
        sql(`UPDATE dbo.AcademicYears SET Status='Archived',ArchivedAt=SYSUTCDATETIME() WHERE SchoolId=${school} AND Id='${target}';`);
        assert.match(await read(manager,batch),/Revoke incorrect graduation/);
        assert.equal((await correct("Exclude","Archived destination")).status(),409);
        assert.equal(sourceHistory(),originalHistory);
    }};
};

