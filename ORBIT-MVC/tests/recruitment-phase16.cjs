const assert = require("node:assert/strict");
const {randomUUID} = require("node:crypto");

module.exports = async function verifyRecruitment(fixture) {
    const {sql, token, people, sessions, school, foreignSchool, anonymous, fixtureSubject} = fixture;
    const {manager, foreignManager, teacher, stranger, owner} = sessions;
    const management = "/school-management/school-management.html";
    const manage = value => "/schools/" + value.slice(1,-1) + "/opportunities";
    const root = manage(school), foreignRoot = manage(foreignSchool);
    const jobs = "/jobs/jobs.html", own = "/applications/applications.html";
    const subject = fixtureSubject;
    assert.match(subject,/^[a-f0-9-]{36}$/);
    const read = async (actor,url) => {
        const response = await actor.get(url);
        const html = await response.text();
        assert.equal(response.status(),200,response.ok() ? url : html.slice(0,3500));
        return html;
    };
    const post = (actor, url, csrf, fields) => actor.post(url, {form:{...fields,__RequestVerificationToken:csrf}});
    const id = url => url.split("/").at(-1);
    const version = (table, url) => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.${table} WHERE Id='${id(url)}';`);
    const status = (table,url) => sql(`SELECT Status FROM dbo.${table} WHERE Id='${id(url)}';`);
    const rosterCount = sql(`SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE TeacherId=${people.stranger.profile};`);
    const name = "Recruitment fixture " + school.slice(1,9);
    const draft = {Operation:"save",Title:name,SubjectId:subject,Location:"Amman fixture",Employment:"FullTime",Experience:"2",
        Grades:"7,8",Skills:"Teaching",Qualifications:"Synthetic requirement"};
    const managerStamp = await token(manager,root+"/create");
    const foreignStamp = await token(foreignManager,foreignRoot+"/create");
    const teacherStamp = await token(teacher,"/login");
    const strangerStamp = await token(stranger,"/login");

    assert.match(await read(manager,management+"?schoolId="+school.slice(1,-1)),new RegExp(root));
    assert.match(await read(teacher,"/teacher-dashboard/teacher-dashboard.html"),/\/meetings/);
    assert.equal((await teacher.get(root)).status(),302);
    assert.equal((await owner.get(root)).status(),302);
    assert.equal((await foreignManager.get(root)).status(),302);
    assert.equal((await manager.post(root+"/create",{form:draft})).status(),400);
    assert.equal((await post(manager,root+"/create",managerStamp,{...draft,Employment:"Contract"})).status(),400);
    assert.equal((await post(manager,root+"/create",managerStamp,{...draft,SubjectId:randomUUID()})).status(),400);
    assert.equal((await post(manager,root+"/create",managerStamp,{...draft,Operation:"publish"})).status(),400);
    const created = await post(manager,root+"/create",managerStamp,{...draft,SchoolId:foreignSchool.slice(1,-1),Status:"Published"});
    assert.equal(created.status(),302);
    const a = created.headers().location;
    const publicA = jobs+"?id="+id(a);
    assert.equal(status("Opportunities",a),"Draft");
    assert.equal((await teacher.get(publicA)).status(),404);
    assert.equal((await anonymous.get(publicA)).status(),404);
    assert.equal((await anonymous.get("/jobs")).headers().location,jobs);
    assert.equal((await owner.get("/meetings/meeting.html")).status(),404);
    assert.equal((await foreignManager.get(foreignRoot+"/"+id(a))).status(),404);
    assert.doesNotMatch(await read(teacher,jobs),new RegExp(name));
    const draftVersion = version("Opportunities",a);
    assert.equal((await post(manager,a,managerStamp,{...draft,Version:draftVersion,Description:"Fixture teaching responsibilities"})).status(),302);
    assert.equal((await post(manager,a,managerStamp,{Operation:"publish",Version:draftVersion})).status(),409);
    const publish = (actor,url,csrf) => post(actor,url,csrf,{Operation:"publish",Version:version("Opportunities",url)});
    assert.equal((await publish(manager,a,managerStamp)).status(),302);
    assert.match(await read(teacher,jobs+"?search="+encodeURIComponent(name)),new RegExp(name));
    assert.match(await read(teacher,publicA),/Fixture teaching responsibilities/);

    const apply = (actor,job,csrf,extra={}) => post(actor,"/jobs/"+id(job)+"/apply",csrf,{Consent:"true",Message:"Private application fixture",...extra});
    assert.equal((await apply(teacher,a,teacherStamp)).status(),400);
    sql(`UPDATE dbo.Teachers SET Qualification='Synthetic qualification',ExperienceYears=3,PrimarySubjectId='${subject}'
        WHERE UserId IN (${people.teacher.user},${people.stranger.user});`);
    assert.equal((await apply(teacher,a,teacherStamp,{Consent:"false"})).status(),400);
    assert.equal((await apply(owner,a,teacherStamp)).status(),302);
    assert.equal((await teacher.post("/jobs/"+id(a)+"/apply",{form:{Consent:"true"}})).status(),400);
    const attempts = await Promise.all([apply(teacher,a,teacherStamp,{TeacherId:people.stranger.profile.slice(1,-1),Status:"Accepted"}),apply(teacher,a,teacherStamp)]);
    assert.deepEqual(attempts.map(response=>response.status()).sort(),[302,409]);
    const app = attempts.find(response=>response.status()===302).headers().location;
    assert.equal(status("Applications",app),"Pending");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Applications WHERE Id='${id(app)}' AND TeacherId=${people.teacher.profile};`),"1");
    assert.match(await read(teacher,own),new RegExp(id(app)));
    assert.match(await read(manager,a),new RegExp(id(app)));
    assert.match(await read(manager,app),/Private application fixture/);
    assert.equal((await foreignManager.get(app)).status(),404);
    assert.equal((await stranger.get(app)).status(),404);
    assert.equal((await owner.get(app)).status(),302);

    const make = async (actor, base, csrf, title) => {
        const result = await post(actor,base+"/create",csrf,{...draft,Title:title,Employment:"PartTime"});
        assert.equal(result.status(),302);
        const location = result.headers().location;
        assert.equal((await publish(actor,location,csrf)).status(),302);
        return location;
    };
    const b = await make(manager,root,managerStamp,name+" second");
    const c = await make(foreignManager,foreignRoot,foreignStamp,name+" foreign");
    const noInterview = (await apply(stranger,a,strangerStamp)).headers().location;
    const rejected = (await apply(teacher,b,teacherStamp)).headers().location;
    const foreignApp = (await apply(teacher,c,teacherStamp)).headers().location;
    assert.ok(noInterview && rejected && foreignApp);
    assert.equal((await apply(stranger,b,strangerStamp)).status(),302);
    const secondApplicant = "/applications/" + sql(`SELECT Id FROM dbo.Applications WHERE OpportunityId='${id(b)}'
        AND TeacherId=${people.stranger.profile};`).toLowerCase();

    const base = new Date(Date.now()+86400000);
    base.setUTCMinutes(0,0,0);
    const start = hours => new Date(base.getTime()+(hours+3)*3600000).toISOString().slice(0,16);
    const interviewFields = hours => ({Operation:"schedule",Start:start(hours),Duration:"30",Mode:"InPerson",Location:"Fixture office"});
    const interview = (application, actor, csrf, hours, extra={}) => post(actor,application+"/interviews",csrf,{...interviewFields(hours),...extra});
    assert.equal((await interview(app,foreignManager,foreignStamp,0)).status(),404);
    assert.equal((await interview(app,manager,managerStamp,0,{Mode:"Online",ExternalUrl:"javascript:alert(1)"})).status(),400);
    const paired = await Promise.all([interview(app,manager,managerStamp,0),
        interview(app,manager,managerStamp,1,{Mode:"Online",ExternalUrl:"https://example.test/private-interview",Location:""})]);
    assert.deepEqual(paired.map(response=>response.status()),[302,302]);
    const [one,two] = paired.map(response=>response.headers().location);
    assert.notEqual(one,two);
    assert.equal((await interview(app,manager,managerStamp,0)).status(),409);
    assert.equal((await interview(foreignApp,foreignManager,foreignStamp,0)).status(),409);
    const otherMeeting = await interview(secondApplicant,manager,managerStamp,0);
    assert.equal(otherMeeting.status(),302);
    const completed = otherMeeting.headers().location;
    sql(`UPDATE dbo.RecruitmentInterviews SET StartAt=DATEADD(hour,-2,SYSUTCDATETIME()),EndAt=DATEADD(minute,-90,SYSUTCDATETIME())
        WHERE Id='${id(completed)}' AND SchoolId=${school};`);
    assert.equal((await post(manager,secondApplicant+"/interviews/"+id(completed),managerStamp,
        {Operation:"complete",Version:version("RecruitmentInterviews",completed)})).status(),302);
    assert.match(await read(stranger,"/meetings?status=Completed"),new RegExp(id(completed)));
    const third = await interview(app,manager,managerStamp,2);
    assert.equal(third.status(),302);
    const three = third.headers().location;
    const edit = (url,fields) => post(manager,app+"/interviews/"+id(url),managerStamp,{Version:version("RecruitmentInterviews",url),...fields});
    const old = version("RecruitmentInterviews",one);
    assert.equal((await edit(one,interviewFields(3))).status(),400);
    assert.equal((await edit(one,{...interviewFields(3),Reason:"Fixture reschedule reason"})).status(),302);
    assert.equal((await edit(one,{...interviewFields(4),Reason:"Stale reschedule",Version:old})).status(),409);
    assert.equal((await edit(three,{Operation:"cancel"})).status(),400);
    assert.equal((await edit(three,{Operation:"cancel",Reason:"Fixture cancellation reason"})).status(),302);
    assert.equal(status("RecruitmentInterviews",three),"Cancelled");
    assert.equal((await post(manager,rejected+"/interviews/"+id(one),managerStamp,{...interviewFields(4),Version:version("RecruitmentInterviews",one)})).status(),404);
    assert.equal((await foreignManager.get(one)).status(),404);
    assert.equal((await stranger.get(one)).status(),404);
    assert.match(await read(teacher,two),/https:\/\/example.test\/private-interview/);
    assert.doesNotMatch(await read(teacher,one),/Fixture reschedule reason/);
    assert.match(await read(manager,one),/Fixture reschedule reason/);
    assert.equal((await teacher.get("/meetings/meeting.html")).headers().location,"/meetings");
    const meetingPage = await read(teacher,"/meetings?status=Scheduled");
    for (const link of [one,two,app,publicA]) assert.ok(meetingPage.includes(link));
    assert.ok(!meetingPage.includes(three));
    assert.equal((await foreignManager.get("/meetings?schoolId="+school.slice(1,-1))).status(),302);

    const decide = (application, state, stamp=version("Applications",application)) =>
        post(manager,application+"/decision",managerStamp,{Status:state,Version:stamp,Confirmed:"true",Reason:"Fixture decision reason"});
    assert.equal((await decide(noInterview,"Accepted")).status(),302);
    assert.equal((await decide(rejected,"Rejected")).status(),302);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.RecruitmentInterviews WHERE ApplicationId IN ('${id(noInterview)}','${id(rejected)}');`),"0");
    assert.equal(status("Applications",noInterview),"Accepted");
    assert.equal(status("Applications",rejected),"Rejected");
    const appVersion = version("Applications",app);
    const decision = await Promise.all([decide(app,"Accepted",appVersion),decide(app,"Rejected",appVersion)]);
    assert.deepEqual(decision.map(response=>response.status()).sort(),[302,409]);
    for (const item of [one,two,three]) assert.equal(status("RecruitmentInterviews",item),"Cancelled");
    assert.doesNotMatch(await read(teacher,two),/https:\/\/example.test\/private-interview/);
    assert.equal((await interview(app,manager,managerStamp,4)).status(),409);
    assert.equal((await edit(two,{...interviewFields(4),Reason:"Terminal attempt"})).status(),409);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.RecruitmentAudits WHERE ApplicationId='${id(app)}' AND
        Action='DecisionCancelled' AND ActorId=${people.manager.user} AND DATEPART(tzoffset,OccurredAt)=0;`),"2");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.RecruitmentAudits WHERE InterviewId='${id(one)}' AND Action='InterviewRescheduled'
        AND JSON_VALUE([Before],'$.StartAt')<>JSON_VALUE([After],'$.StartAt') AND Reason='Fixture reschedule reason';`),"1");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE TeacherId=${people.stranger.profile};`),rosterCount);

    sql(`UPDATE dbo.AspNetUsers SET MustChangePassword=1 WHERE Id=${people.stranger.user};`);
    const pending = await apply(stranger,c,strangerStamp);
    assert.equal(pending.status(),302);
    assert.match(pending.headers().location,/change-password/);
    sql(`UPDATE dbo.AspNetUsers SET MustChangePassword=0 WHERE Id=${people.stranger.user};`);

    assert.equal((await post(manager,a,managerStamp,{Operation:"close",Version:version("Opportunities",a)})).status(),302);
    assert.equal(status("Opportunities",a),"Closed");
    assert.equal((await publish(manager,a,managerStamp)).status(),409);
    assert.equal((await apply(stranger,a,strangerStamp)).status(),409);
    assert.equal((await anonymous.get(publicA)).status(),404);
    sql(`UPDATE dbo.AspNetUsers SET AccountStatus='Pending' WHERE Id=${people.stranger.user};`);
    const unapproved = await apply(stranger,c,strangerStamp);
    assert.equal(unapproved.status(),302);
    assert.match(unapproved.headers().location,/\/login/i);
    assert.doesNotMatch(await read(teacher,jobs+"?search="+encodeURIComponent(name)),/Fixture teaching responsibilities/);
    assert.match(await read(teacher,publicA),/Fixture teaching responsibilities/);
    assert.match(await read(manager,a),/Fixture teaching responsibilities/);
    assert.equal(sql(`SELECT COUNT(*) FROM sys.database_permissions WHERE major_id=OBJECT_ID('dbo.RecruitmentAudits')
        AND grantee_principal_id=DATABASE_PRINCIPAL_ID('public') AND state_desc='DENY' AND permission_name IN ('UPDATE','DELETE');`),"2");

    return {pages:[[manager,a],[teacher,"/meetings"],[manager,one],[teacher,own]],async revoked() {
        sql(`UPDATE dbo.SchoolMemberships SET Status='Removed',EndedAt=SYSUTCDATETIME()
            WHERE SchoolId=${school} AND UserId=${people.manager.user};`);
        assert.equal((await manager.get(root)).status(),302);
        const feed = (await read(manager,"/notifications/notifications.html"))
            .replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16)));
        assert.ok(!feed.includes("وصل طلب توظيف جديد لمدرستك."));
        assert.equal((await manager.get(app)).status(),404);
        assert.equal((await manager.get(one)).status(),404);
        assert.equal((await post(manager,a,managerStamp,{Operation:"publish",Version:version("Opportunities",a)})).status(),302);
    }};
};

