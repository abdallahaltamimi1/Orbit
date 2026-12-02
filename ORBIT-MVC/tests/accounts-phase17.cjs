const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const {randomUUID} = require("node:crypto");
const preferences = "/account/notification-preferences";
const history = "/notifications/notifications.html";
const account = "/account";
const change = "/account/change-password";
const forgot = "/account/forgot-password";
const reset = "/account/reset-password";
const emailChange = "/account/change-email";
const confirm = "/account/confirm-email-change";

const post = (actor,url,csrf,fields) => actor.post(url,{form:{...fields,__RequestVerificationToken:csrf}});
const version = (sql, table, field, user) => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.${table} WHERE ${field}=${user};`);
const safeBody = async response => (await response.text()).replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16)));
const password = () => "Aa1!" + randomUUID();

exports.prepare = async function prepare({sql,token,people,sessions,fixtureSubject}) {
    const {peer} = sessions;
    assert.equal((await post(peer,preferences,await token(peer,preferences),
        {Academic:"false",Recruitment:"false",Interviews:"false",Security:"false",UserId:people.owner.user.slice(1,-1)})).status(),302);
    assert.equal(sql(`SELECT Academic FROM dbo.NotificationPreferences WHERE UserId=${people.peer.user};`),"0");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.NotificationPreferences WHERE UserId=${people.owner.user};`),"0");
    assert.equal((await post(peer,preferences,await token(peer,preferences),{Academic:"true",Version:""})).status(),409);
    sql(`INSERT dbo.UserProfiles(UserId) VALUES (${people.teacher.user}),(${people.owner.user});
        UPDATE dbo.Teachers SET Available=1,NotifyInterest=1,Qualification='Fixture opt-in qualification',
          PrimarySubjectId='${fixtureSubject}'
        WHERE UserId=${people.stranger.user};`);
};

exports.verify = async function verify(fixture) {
    const {sql,token,people,sessions,school,assignments,anonymous,session,pickup,fixturePassword} = fixture;
    const {teacher,owner,peer,manager,otherSection} = sessions;
    const count = (user,extra="1=1") => sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE RecipientId=${user} AND ${extra};`);
    const signIn = async (actor,address,secret) => assert.equal((await post(actor,"/login",await token(actor,"/login"),
        {Email:address,Password:secret})).status(),302);
    const messages = () => fs.readdirSync(pickup).map(file => JSON.parse(fs.readFileSync(path.join(pickup,file),"utf8")));
    const extract = (mail) => Object.fromEntries(new URLSearchParams(new URL(mail.body).hash.slice(1)).entries());
    const getMail = address => messages().filter(item=>item.recipient===address).at(-1);
    const linkFields = mail => {
        assert.ok(mail);
        const {id,token:Token} = extract(mail);
        assert.ok(id && Token);
        return {Id:id,Token};
    };
    const verifyText = async (response,text) => assert.ok((await safeBody(response)).includes(text));
    const csrf = await token(teacher,"/account/edit");
    const personal = version(sql,"UserProfiles","UserId",people.teacher.user);
    const edit = {Version:personal,Address:"Fixture contact address",UserId:people.owner.user.slice(1,-1),Role:"Admin",
        AccountStatus:"Suspended",MustChangePassword:"true",ProvisionedSchoolId:school.slice(1,-1)};
    assert.equal((await teacher.post("/account/edit",{form:edit})).status(),400);
    assert.equal((await post(teacher,"/account/edit",csrf,edit)).status(),302);
    assert.equal((await post(teacher,"/account/edit",csrf,edit)).status(),409);
    assert.equal(sql(`SELECT Address FROM dbo.UserProfiles WHERE UserId=${people.teacher.user};`),"Fixture contact address");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.UserProfiles WHERE UserId=${people.owner.user} AND Address IS NULL;`),"1");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Id=${people.teacher.user}
        AND AccountStatus='Active' AND MustChangePassword=0 AND ProvisionedSchoolId IS NULL;`),"1");
    const teaching = "/account/teaching-profile";
    assert.equal((await owner.get(teaching)).status(),302);
    const professional = version(sql,"Teachers","UserId",people.teacher.user);
    assert.equal((await post(teacher,teaching,await token(teacher,teaching),{Version:professional,Bio:"Fixture professional bio",
        Qualification:"Fixture qualifications",ExperienceYears:"4",FullName:"Forged Name",PrimarySubjectId:randomUUID()})).status(),302);
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Teachers WHERE UserId=${people.teacher.user}
        AND FullName='teacher' AND Bio='Fixture professional bio' AND PrimarySubjectId IS NOT NULL;`),"1");

    const saved = assignments.draft.replaceAll("'","");
    assert.equal(count(people.owner.user,`EventKey='assignment:${saved.replaceAll("-","")}:published'`),"1");
    assert.equal(count(people.peer.user,"Category='Academic'"),"0");
    assert.equal(count(people.otherSection.user,"Category='Academic'"),"0");
    assert.equal(count(people.foreign.user,"Category='Academic'"),"0");
    const early = assignments.early;
    const submission = sql(`SELECT Id FROM dbo.AssignmentSubmissions WHERE AssignmentId=${early} AND StudentId=${people.owner.profile};`)
        .replaceAll("-","").toLowerCase();
    assert.equal(count(people.teacher.user,`EventKey LIKE 'submission:${submission}:%'`),"2");
    assert.equal(count(people.owner.user,"EventKey LIKE 'evaluation:%'"),"2");
    assert.ok(Number(count(people.manager.user,"Category='Recruitment'")) >= 2);
    assert.ok(Number(count(people.teacher.user,"Category='Interviews'")) >= 4);
    assert.ok(Number(count(people.stranger.user,"EventKey LIKE 'job:%:published'")) >= 1);
    assert.equal(count(people.owner.user,"Category IN ('Interviews','Recruitment')"),"0");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE SchoolId=${school}
        AND (Message LIKE '%Private application fixture%' OR Message LIKE '%Corrected evidence%');`),"0");
    const notification = sql(`SELECT TOP(1) Id FROM dbo.Notifications WHERE RecipientId=${people.owner.user}
        AND EventKey LIKE 'assignment:%' ORDER BY CreatedAt DESC;`).toLowerCase();
    const notifyStamp = await token(owner,history);
    assert.equal((await owner.post("/notifications/"+notification+"/read",{form:{}})).status(),400);
    assert.equal((await post(teacher,"/notifications/"+notification+"/read",await token(teacher,history),{})).status(),404);
    const opened = await post(owner,"/notifications/"+notification+"/read",notifyStamp,{open:"true"});
    assert.equal(opened.status(),302);
    assert.match(opened.headers().location,/^\/school-channels\//);
    assert.equal((await owner.get(opened.headers().location)).status(),200);
    assert.equal(count(people.owner.user,`Id='${notification}' AND ReadAt IS NOT NULL`),"1");
    sql(`WITH numbers AS (SELECT TOP(23) ROW_NUMBER() OVER (ORDER BY object_id) AS n FROM sys.objects)
        INSERT dbo.Notifications(Id,RecipientId,Category,EventKey,Message,CreatedAt)
        SELECT NEWID(),${people.owner.user},'Security',CONCAT('phase17-test:',n),N'Fixture pagination',
        DATEADD(second,n,SYSUTCDATETIME()) FROM numbers;`);
    assert.ok((await (await owner.get(history)).text()).includes("page=2"));
    assert.ok((await (await owner.get(history+"?page=2")).text()).includes("page=1"));
    assert.equal((await post(owner,"/notifications/read-all",notifyStamp,{})).status(),302);
    assert.equal(count(people.owner.user,"ReadAt IS NULL"),"0");
    const bell = await owner.get(account);
    assert.match(bell.headers()["cache-control"],/no-store/);
    assert.ok((await safeBody(bell)).includes("الإشعارات، 0 غير مقروءة"));
    assert.ok(Number(count(people.teacher.user,"ReadAt IS NULL")) > 0);

    const parallel = await session();
    await signIn(parallel,people.teacher.email,fixturePassword);
    const teacherPassword = password();
    const changeStamp = await token(teacher,change);
    await verifyText(await post(teacher,change,changeStamp,{CurrentPassword:"Wrong-fixture-password",NewPassword:teacherPassword,
        ConfirmPassword:teacherPassword}),"Incorrect password");
    assert.equal((await post(teacher,change,changeStamp,{CurrentPassword:fixturePassword,NewPassword:teacherPassword,
        ConfirmPassword:teacherPassword})).status(),302);
    assert.equal((await parallel.get(account)).status(),302);
    assert.equal((await teacher.get(account)).status(),200);

    sql(`UPDATE dbo.AspNetUsers SET MustChangePassword=1 WHERE Id=${people.peer.user};`);
    assert.match((await peer.get(account)).headers().location,/change-password/);
    const peerPassword = password();
    assert.equal((await post(peer,change,await token(peer,change),{CurrentPassword:fixturePassword,NewPassword:peerPassword,
        ConfirmPassword:peerPassword})).status(),302);
    assert.equal((await peer.get(history)).status(),200);
    assert.equal(count(people.peer.user,"Category='Security'"),"1");

    const forgetStamp = await token(anonymous,forgot);
    const request = address => post(anonymous,forgot,forgetStamp,{Email:address});
    const unknown = await request("missing-"+randomUUID()+"@example.test");
    const known = await request(people.owner.email);
    assert.equal(unknown.status(),known.status());
    const message = body => body.match(/<p role="status">([^<]+)/)?.[1];
    assert.equal(message(await unknown.text()),message(await known.text()));
    const recovery = linkFields(getMail(people.owner.email));
    await request(people.owner.email);
    assert.equal(messages().filter(mail=>mail.recipient===people.owner.email).length,1);
    await request(people.otherSection.email);
    const expired = linkFields(getMail(people.otherSection.email));
    const resetStamp = await token(anonymous,reset);
    const newPassword = password();
    const resetTo = (link, secret) => post(anonymous,reset,resetStamp,{...link,NewPassword:secret,ConfirmPassword:secret});
    assert.equal((await resetTo({...recovery,Token:"YWJj"},newPassword)).status(),200);
    assert.equal((await resetTo(recovery,newPassword)).status(),302);
    assert.equal((await resetTo(recovery,password())).status(),200);
    assert.equal((await owner.get(account)).status(),302);
    await signIn(owner,people.owner.email,newPassword);

    const mailA = "phase17-"+randomUUID()+"@example.test", mailB = "phase17-"+randomUUID()+"@example.test";
    const emailStamp = await token(teacher,emailChange);
    const requestEmail = Email => post(teacher,emailChange,emailStamp,{Email,CurrentPassword:teacherPassword});
    await requestEmail(people.peer.email);
    assert.ok(!getMail(people.peer.email));
    const changes = await Promise.all([requestEmail(mailA),requestEmail(mailB)]);
    assert.deepEqual(changes.map(result=>result.status()),[200,200]);
    assert.equal(sql(`SELECT Email FROM dbo.AspNetUsers WHERE Id=${people.teacher.user};`),people.teacher.email);
    const currentEmail = sql(`SELECT NewEmail FROM dbo.PendingEmailChanges WHERE UserId=${people.teacher.user};`);
    assert.ok([mailA,mailB].includes(currentEmail));
    const superseded = currentEmail===mailA ? mailB : mailA;
    const confirmStamp = await token(teacher,confirm);
    const finish = link => post(teacher,confirm,confirmStamp,link);
    await verifyText(await finish(linkFields(getMail(superseded))),"الرابط غير صالح");
    await verifyText(await finish(linkFields(getMail(currentEmail))),"تم تأكيد البريد الإلكتروني الجديد.");
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Id=${people.teacher.user} AND Email='${currentEmail}'
        AND UserName=Email AND NormalizedEmail=UPPER(Email) AND NormalizedUserName=UPPER(Email);`),"1");
    assert.ok(messages().some(mail=>mail.recipient===people.teacher.email && !mail.body.includes("https://")));
    assert.equal((await teacher.get(account)).status(),200);
    const newSession = await session();
    await signIn(newSession,currentEmail,teacherPassword);
    const third = "phase17-"+randomUUID()+"@example.test";
    await requestEmail(third);
    const expiredEmail = linkFields(getMail(third));
    sql(`UPDATE dbo.PendingEmailChanges SET RequestedAt=DATEADD(minute,-31,SYSUTCDATETIME()) WHERE UserId=${people.teacher.user};`);
    await verifyText(await finish(expiredEmail),"الرابط غير صالح");

    await new Promise(resolve=>setTimeout(resolve,8500));
    await verifyText(await resetTo(expired,password()),"الرابط غير صالح");
    let limited = false;
    for (let attempt=0;attempt<22;attempt++) {
        if ((await request("missing-"+randomUUID()+"@example.test")).status()===429) { limited=true; break; }
    }
    assert.ok(limited);
    return {pages:[[teacher,history],[teacher,emailChange],[owner,preferences]]};
};


exports.offline = async function offline({sql,token,people,anonymous}) {
    const csrf = await token(anonymous,forgot);
    const known = await post(anonymous,forgot,csrf,{Email:people.owner.email});
    const unknown = await post(anonymous,forgot,csrf,{Email:"offline-"+randomUUID()+"@example.test"});
    assert.equal(known.status(),200);
    assert.equal(unknown.status(),200);
    const status = html => html.match(/<p role="status">([^<]+)/)?.[1];
    const message = status(await known.text());
    assert.ok(message);
    assert.equal(message,status(await unknown.text()));
    assert.equal(sql(`SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Id=${people.owner.user} AND LastRecoveryMailAt IS NULL;`),"1");
};

exports.registration = async function registration({sql,token,session,registrationEmail,fixturePassword}) {
    const actor = await session();
    const csrf = await token(actor,"/register");
    const registration = await post(actor,"/register",csrf,{Role:"School",Name:"Pending "+registrationEmail.slice(0,34),
        Email:registrationEmail,Password:fixturePassword,ConfirmPassword:fixturePassword,
        SchoolType:"Private",Location:"Amman",Contact:"Synthetic registration",Levels:"Primary"});
    assert.equal(registration.status(),302);
    const school = sql(`SELECT s.Id FROM dbo.Schools s JOIN dbo.SchoolMemberships m ON s.Id=m.SchoolId
        JOIN dbo.AspNetUsers u ON u.Id=m.UserId JOIN dbo.SchoolRegistrationReviews r ON r.SchoolId=s.Id
        WHERE u.Email='${registrationEmail}' AND s.Status='Pending' AND m.Status='Pending' AND r.Status='Pending';`);
    assert.match(school,/^[a-f0-9-]{36}$/i);
    assert.equal((await post(actor,"/school-login/school-login.html",await token(actor,"/school-login/school-login.html"),
        {Email:registrationEmail,Password:fixturePassword})).status(),302);
    assert.equal((await actor.get("/account")).status(),200);
    assert.equal((await actor.get("/schools/"+school+"/opportunities")).status(),302);
    assert.equal((await actor.get("/schools/"+school+"/academic-years")).status(),302);
};