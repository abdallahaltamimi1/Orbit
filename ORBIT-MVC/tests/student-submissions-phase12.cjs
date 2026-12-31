const assert = require("node:assert/strict");
const catalog = require('./isolated-catalog.cjs');
catalog.provision(); // creates the isolated instance and catalog when missing (idempotent)
const { execFileSync, spawn } = require("node:child_process");
const { randomUUID, randomBytes, pbkdf2Sync } = require("node:crypto");
const { once } = require("node:events");
const { createServer } = require("node:net");
const path = require("node:path");
const { request, chromium } = require(catalog.playwrightPath);

const fs = require("node:fs");
const os = require("node:os");
const verificationDatabase = "ORBIT_FinalVerification_20261202";
const verificationInstance = catalog.instance;
const accounts = process.argv.includes("--accounts");
const finalAudit = process.argv.includes("--audit");
const offline = process.argv.includes("--accounts-offline");
const recruitment = accounts || process.argv.includes("--recruitment");
const promotions = process.argv.includes("--promotions");
const monitoring = promotions || process.argv.includes("--monitoring");
const evaluations = accounts || monitoring || process.argv.includes("--evaluations");
const schoolManagers = finalAudit || recruitment || evaluations;
const machine = require("node:os").hostname();
assert.match(machine, /^[a-z0-9-]+$/i);
const guard = `SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'${verificationDatabase}'
   OR CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')) <> N'${machine}'
    THROW 50000, 'Unexpected database identity.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111161313_StudentAssignmentSubmissions')
    THROW 50001, 'Phase 12 migration is missing.', 1;
${evaluations ? `IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111164400_AssignmentEvaluationRelease')
    THROW 50003, 'Phase 13 migration is missing.', 1;` : ""}
${monitoring ? `IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111172341_AcademicMonitoring')
    THROW 50004, 'Phase 14 migration is missing.', 1;` : ""}
${promotions ? `IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111174254_StudentPromotionAndGraduation')
    THROW 50005, 'Phase 15 migration is missing.', 1;` : ""}
${recruitment ? `IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111184457_RecruitmentAndInterviews')
    THROW 50006, 'Phase 16 migration is missing.', 1;` : ""}
IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='20261111192259_AccountSecurityAndNotifications')
    THROW 50007, 'Phase 17 migration is missing.', 1;`;
function sql(statement) {
    try {
        return execFileSync("sqlcmd", ["-S", verificationInstance, "-d", verificationDatabase, "-E", "-b", "-I", "-W", "-h", "-1"],
            { input: guard + "\n" + statement + "\nGO\n", encoding: "utf8", stdio: ["pipe", "pipe", "pipe"] }).trim();
    } catch (error) {
        throw new Error("Fixture SQL failed. " + (error.stdout || error.stderr || "Check local SQL Server."));
    }
}

const key = randomUUID();
const id = () => "'" + randomUUID() + "'";
const school = "'" + key + "'";
const foreignSchool = id();
const fixtureSubject = recruitment ? randomUUID() : null;
const registrationEmail = accounts ? `phase17-registration-${key}@example.test` : null;
const promotionStudents = promotions ? Array.from({length:4},id) : [];
const year = id(), foreignYear = id(), grade = id(), foreignGrade = id();
const section = id(), otherSection = id(), foreignSection = id(), subject = id(), channel = id();
const work = ["early", "late", "draft", "closed", "otherSection", "concurrent", "freshClosed"].map(name => [name, id()]);
const assignments = Object.fromEntries(work);
const people = Object.fromEntries(["owner", "peer", "otherSection", "foreign", "teacher", "stranger", ...(schoolManagers ? ["manager", "foreignManager"] : [])].map(name => [
    name, { user: id(), profile: id(), member: id(), enrollment: id(), email: `phase12-${key}-${name}@example.test`,
        role: ["teacher", "stranger"].includes(name) ? "Teacher" : ["manager", "foreignManager"].includes(name) ? "School" : "Student" }
]));
const password = "Aa1!" + randomUUID();
const salt = randomBytes(16);
const header = Buffer.alloc(13);
header[0] = 1;
header.writeUInt32BE(2, 1);
header.writeUInt32BE(100000, 5);
header.writeUInt32BE(salt.length, 9);
const hash = Buffer.concat([header, salt, pbkdf2Sync(password, salt, 100000, 32, "sha512")]).toString("base64");

function seed() {
    sql(`BEGIN TRANSACTION;
    ${fixtureSubject ? `INSERT dbo.SubjectCatalog(Id,Code,NormalizedCode,NameEn,IsActive)
      VALUES ('${fixtureSubject}','Q-${fixtureSubject}',UPPER('Q-${fixtureSubject}'),'Isolated recruitment subject',1);` : ""}
    INSERT dbo.Schools(Id,Name,NormalizedName,Type,Location,Contact,Status) VALUES
      (${school},'Phase12 ${key}','PHASE12 ${key}','Private','Amman','Synthetic','Approved'),
      (${foreignSchool},'Foreign ${key}','FOREIGN ${key}','Private','Amman','Synthetic','Approved');
    INSERT dbo.AcademicYears(Id,SchoolId,Name,NormalizedName,StartDate,EndDate,Status,ActivatedAt) VALUES
      (${year},${school},'Fixture','FIXTURE','2020-01-01','2099-12-31','Active',SYSUTCDATETIME()),
      (${foreignYear},${foreignSchool},'Fixture','FIXTURE','2020-01-01','2099-12-31','Active',SYSUTCDATETIME());
    INSERT dbo.Grades(Id,SchoolId,Name,NormalizedName) VALUES
      (${grade},${school},'Fixture','FIXTURE'),(${foreignGrade},${foreignSchool},'Fixture','FIXTURE');
    INSERT dbo.Sections(Id,SchoolId,AcademicYearId,GradeId,Name,NormalizedName) VALUES
      (${section},${school},${year},${grade},'Section A','SECTION A'),
      (${otherSection},${school},${year},${grade},'Section B','SECTION B'),
      (${foreignSection},${foreignSchool},${foreignYear},${foreignGrade},'Section A','SECTION A');
    INSERT dbo.SchoolSubjects(Id,SchoolId,Name,NormalizedName) VALUES (${subject},${school},'Fixture','FIXTURE');
    ${Object.entries(people).map(([name, p]) => `
    INSERT dbo.AspNetUsers(Id,DisplayName,UserName,NormalizedUserName,Email,NormalizedEmail,PasswordHash,SecurityStamp,
        EmailConfirmed,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnabled,AccessFailedCount)
      VALUES (${p.user},'${name}','${p.email}',UPPER('${p.email}'),'${p.email}',UPPER('${p.email}'),'${hash}',NEWID(),1,0,0,1,0);
    INSERT dbo.AspNetUserRoles(UserId,RoleId) SELECT ${p.user},Id FROM dbo.AspNetRoles WHERE Name='${p.role}';
    ${p.role === "Teacher"
      ? `INSERT dbo.Teachers(Id,UserId,FullName) VALUES (${p.profile},${p.user},'${name}');`
      : p.role === "School" ? `INSERT dbo.SchoolMemberships(SchoolId,UserId,MembershipRole,Status,JoinedAt)
         VALUES (${name === "manager" ? school : foreignSchool},${p.user},'Manager','Active',SYSUTCDATETIME());`
      : `INSERT dbo.Students(Id,UserId,FullName) VALUES (${p.profile},${p.user},'${name}');
         INSERT dbo.SchoolStudents(Id,SchoolId,StudentId,StudentCode,NormalizedCode)
            VALUES (${p.member},${name === "foreign" ? foreignSchool : school},${p.profile},'${name}',UPPER('${name}'));
         INSERT dbo.StudentEnrollments(Id,SchoolId,AcademicYearId,SchoolStudentId,StudentId)
            VALUES (${p.enrollment},${name === "foreign" ? foreignSchool : school},${name === "foreign" ? foreignYear : year},${p.member},${p.profile});
         INSERT dbo.EnrollmentPlacements(SchoolId,AcademicYearId,EnrollmentId,SectionId,EffectiveFrom,GradeNameSnapshot,SectionNameSnapshot,ActorId)
            VALUES (${name === "foreign" ? foreignSchool : school},${name === "foreign" ? foreignYear : year},${p.enrollment},
                ${name === "foreign" ? foreignSection : name === "otherSection" ? otherSection : section},
                DATEADD(day,-1,SYSUTCDATETIME()),'Fixture','Section',${p.user});`}
    `).join("\n")}
    INSERT dbo.SchoolTeachers(Id,SchoolId,TeacherId) VALUES (${people.teacher.member},${school},${people.teacher.profile});
    INSERT dbo.TeachingAssignments(SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId) VALUES
      (${school},${year},${section},${subject},${people.teacher.member}),
      (${school},${year},${otherSection},${subject},${people.teacher.member});
    INSERT dbo.Channels(Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt)
      VALUES (${channel},${school},${year},${subject},${people.teacher.user},'School','Phase12 channel','${key}',1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME());
    INSERT dbo.ChannelSections(ChannelId,SectionId,SchoolId,AcademicYearId,SubjectId) VALUES
      (${channel},${section},${school},${year},${subject}),(${channel},${otherSection},${school},${year},${subject});
    ${work.map(([name, aid]) => `
    INSERT dbo.EducationalAssignments(Id,SchoolId,AcademicYearId,ChannelId,SubjectId,CreatedById,Title,Instructions,
        Status,DueAt,CreatedAt,UpdatedAt,PublishedAt,ClosedAt)
      VALUES (${aid},${school},${year},${channel},${subject},${people.teacher.user},'${name}','Synthetic instructions',
        '${name === "draft" ? "Draft" : name === "closed" ? "Closed" : "Published"}',
        DATEADD(day,${name === "late" ? -1 : 1},SYSUTCDATETIME()),SYSUTCDATETIME(),SYSUTCDATETIME(),
        ${name === "draft" ? "NULL" : "SYSUTCDATETIME()"},${name === "closed" ? "SYSUTCDATETIME()" : "NULL"});
    ${monitoring && name === "concurrent" ? `UPDATE dbo.EducationalAssignments SET MaximumScore=50 WHERE Id=${aid} AND SchoolId=${school};` : ""}
    INSERT dbo.AssignmentSections(AssignmentId,ChannelId,SectionId)
      VALUES (${aid},${channel},${name === "otherSection" ? otherSection : section});`).join("\n")}
    COMMIT;`);
}

function cleanup() {
    const schools = `(${school},${foreignSchool})`;
    const users = "(" + Object.values(people).map(p => p.user).join(",") + ")";
    sql(`BEGIN TRANSACTION;
    ${registrationEmail ? `DECLARE @registeredUser uniqueidentifier =
        (SELECT Id FROM dbo.AspNetUsers WHERE NormalizedEmail=UPPER('${registrationEmail}'));
    DECLARE @registeredSchool uniqueidentifier =
        (SELECT SchoolId FROM dbo.SchoolMemberships WHERE UserId=@registeredUser AND MembershipRole='Manager');
    DELETE dbo.SchoolApplicationDocuments WHERE SchoolId=@registeredSchool;
    DELETE dbo.SchoolInformationRequests WHERE ReviewId IN (SELECT Id FROM dbo.SchoolRegistrationReviews WHERE SchoolId=@registeredSchool);
    DELETE dbo.SchoolApplications WHERE SchoolId=@registeredSchool;
    DELETE dbo.SchoolRegistrationReviews WHERE SchoolId=@registeredSchool AND RequestedById=@registeredUser;
    DELETE dbo.SchoolLevels WHERE SchoolId=@registeredSchool;
    DELETE dbo.SchoolMemberships WHERE SchoolId=@registeredSchool AND UserId=@registeredUser;
    DELETE dbo.Schools WHERE Id=@registeredSchool;
    DELETE dbo.UserProfiles WHERE UserId=@registeredUser;
    DELETE dbo.AspNetUserRoles WHERE UserId=@registeredUser;
    DELETE dbo.AspNetUsers WHERE Id=@registeredUser;` : ""}
    DELETE dbo.Notifications WHERE RecipientId IN ${users} OR SchoolId IN ${schools};
    DELETE dbo.NotificationPreferences WHERE UserId IN ${users};
    DELETE dbo.PendingEmailChanges WHERE UserId IN ${users};
    DELETE dbo.UserProfiles WHERE UserId IN ${users};
    DELETE dbo.SubscriptionUsageEvents WHERE ActorUserId IN ${users}
      OR SubscriptionId IN (SELECT Id FROM dbo.Subscriptions WHERE SchoolId IN ${schools} OR TeacherUserId IN ${users});
    DELETE dbo.SubscriptionLabSessions WHERE ActorUserId IN ${users}
      OR SubscriptionId IN (SELECT Id FROM dbo.Subscriptions WHERE SchoolId IN ${schools} OR TeacherUserId IN ${users});
    DELETE dbo.SubscriptionAdminAudits WHERE SubscriptionId IN
      (SELECT Id FROM dbo.Subscriptions WHERE SchoolId IN ${schools} OR TeacherUserId IN ${users});
    DELETE dbo.Subscriptions WHERE SchoolId IN ${schools} OR TeacherUserId IN ${users};
    ${recruitment ? `DELETE dbo.RecruitmentAudits WHERE SchoolId IN ${schools};
    DELETE dbo.RecruitmentInterviews WHERE SchoolId IN ${schools};
    DELETE dbo.Applications WHERE SchoolId IN ${schools};
    DELETE dbo.Opportunities WHERE SchoolId IN ${schools};` : ""}
    ${promotions ? `DELETE c FROM dbo.PromotionCorrections c JOIN dbo.PromotionDecisions d ON c.DecisionId=d.Id WHERE d.SchoolId=${school};
    DELETE dbo.PromotionDecisions WHERE SchoolId=${school};
    DELETE dbo.PromotionBatches WHERE SchoolId=${school};` : ""}
    ${monitoring ? `DELETE a FROM dbo.MonitoringAudits a JOIN dbo.MonitoringRecords r ON a.RecordId=r.Id WHERE r.SchoolId=${school};
    DELETE dbo.MonitoringRecords WHERE SchoolId=${school};` : ""}
    ${evaluations ? `DELETE a FROM dbo.AssignmentEvaluationAudits a
        JOIN dbo.AssignmentEvaluations e ON a.EvaluationId=e.Id
        JOIN dbo.AssignmentSubmissions s ON e.SubmissionId=s.Id WHERE s.SchoolId=${school};
    DELETE e FROM dbo.AssignmentEvaluations e JOIN dbo.AssignmentSubmissions s ON e.SubmissionId=s.Id WHERE s.SchoolId=${school};` : ""}
    ${schoolManagers ? `DELETE dbo.SchoolMemberships WHERE SchoolId IN ${schools} AND UserId IN ${users};` : ""}
    DELETE f FROM dbo.SubmissionAttachments f JOIN dbo.AssignmentSubmissions s ON s.Id=f.SubmissionId WHERE s.SchoolId=${school};
    DELETE dbo.AssignmentSubmissions WHERE SchoolId=${school};
    DELETE s FROM dbo.AssignmentSections s JOIN dbo.EducationalAssignments a ON a.Id=s.AssignmentId WHERE a.SchoolId=${school};
    DELETE dbo.EducationalAssignments WHERE SchoolId=${school};
    DELETE dbo.ChannelSections WHERE SchoolId=${school};
    DELETE dbo.Channels WHERE SchoolId=${school};
    DELETE dbo.TeachingAssignments WHERE SchoolId=${school};
    DELETE dbo.SchoolTeachers WHERE SchoolId=${school};
    DELETE dbo.EnrollmentPlacements WHERE SchoolId IN ${schools};
    DELETE dbo.StudentEnrollments WHERE SchoolId IN ${schools};
    DELETE dbo.SchoolStudents WHERE SchoolId IN ${schools};
    DELETE dbo.SchoolSubjects WHERE SchoolId=${school};
    DELETE dbo.Sections WHERE SchoolId IN ${schools};
    DELETE dbo.Grades WHERE SchoolId IN ${schools};
    DELETE dbo.AcademicYears WHERE SchoolId IN ${schools};
    DELETE dbo.Schools WHERE Id IN ${schools};
    DELETE dbo.Teachers WHERE UserId IN ${users};
    DELETE dbo.Students WHERE UserId IN ${users};
    ${promotions ? `DELETE dbo.Students WHERE Id IN (${promotionStudents.join(",")});` : ""}
    DELETE dbo.AspNetUserRoles WHERE UserId IN ${users};
    DELETE dbo.AspNetUsers WHERE Id IN ${users};
    ${fixtureSubject ? `DELETE dbo.SubjectCatalog WHERE Id='${fixtureSubject}';` : ""}
    COMMIT;
    IF EXISTS (SELECT 1 FROM dbo.Schools WHERE Id IN ${schools}) OR EXISTS (SELECT 1 FROM dbo.AspNetUsers WHERE Id IN ${users})
        THROW 50002, 'Fixture cleanup incomplete.', 1;`);
}

const root = "/school-channels/" + channel.slice(1, -1) + "/assignments";
const assignment = name => root + "/" + assignments[name].slice(1, -1);
const submission = name => assignment(name) + "/submission";
const upload = (name, mimeType, buffer) => ({name, mimeType, buffer});
const pdf = Buffer.from("%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n");
const jpeg = Buffer.from([255,216,255,224,0,4,0,0,255,217]);
const png = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jzS8AAAAASUVORK5CYII=", "base64");
const webp = Buffer.from("UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA", "base64");
async function token(context, url) {
    const response = await context.get(url);
    assert.equal(response.status(), 200, url);
    const match = (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
    assert.ok(match, "Antiforgery field at " + url);
    return match[1];
}

async function main() {
    assert.equal(sql("SELECT DB_NAME();"), verificationDatabase);
    const socket = createServer();
    socket.listen(0, "127.0.0.1");
    await once(socket, "listening");
    const baseURL = "https://localhost:" + socket.address().port;
    await new Promise(resolve => socket.close(resolve));
    const pickup = accounts ? fs.mkdtempSync(path.join(os.tmpdir(), "orbit-mail-")) : null;
    const host = spawn("dotnet", ["bin/Release/net10.0/Orbit.Web.dll"], {
        cwd: path.resolve(__dirname, "../Orbit.Web"),
        env: {...process.env, ASPNETCORE_ENVIRONMENT:"AreaMigrationTest", DOTNET_ENVIRONMENT:"AreaMigrationTest",
            Orbit__DevelopmentDatabase:undefined, Orbit__AreaMigrationTest__Database:verificationDatabase,
            Orbit__AreaMigrationTest__SqlInstance:verificationInstance, ASPNETCORE_URLS:baseURL, Logging__LogLevel__Default:"Warning",
            Orbit__SecurityMail__EnableSmtp:"false", Orbit__SecurityMail__PickupDirectory:pickup || "",
            Orbit__SecurityMail__Origin:baseURL, Orbit__SecurityMail__TokenLifetimeSeconds:accounts ? "8" : "1800"},
        stdio: ["ignore", "ignore", "pipe"], windowsHide: true
    });
    let hostErrors = "";
    host.stderr.on("data", chunk => { hostErrors += chunk; });
    const contexts = [];
    let seeded = false;
    async function context() {
        const result = await request.newContext({baseURL, ignoreHTTPSErrors:true, maxRedirects:0});
        contexts.push(result);
        return result;
    }
    try {
        const anonymous = await context();
        for (let attempt = 0;; attempt++) {
            if (host.exitCode !== null || attempt === 60) throw new Error("HTTPS host unavailable. " + hostErrors);
            try { if ((await anonymous.get("/login", {timeout:500})).ok()) break; } catch {}
            await new Promise(resolve => setTimeout(resolve, 250));
        }
        seed();
        seeded = true;
        const sessions = {};
        for (const [name, p] of Object.entries(people)) {
            const actor = await context();
            const login = await actor.post("/login", {form:{Email:p.email, Password:password,
                __RequestVerificationToken:await token(actor, "/login")}});
            assert.equal(login.status(), 302, "Fixture login");
            sessions[name] = actor;
        }
        if (finalAudit) {
            await require("./phase18-audit.cjs")({sessions,anonymous,baseURL,school,foreignSchool,token});
            console.log("PASS: Phase 18 settings, meetings, role gates, school scope and Edge.");
            return;
        }
        if (offline) {
            await require("./accounts-phase17.cjs").offline({sql,token,people,anonymous});
            console.log("PASS: generic recovery with delivery disabled and no request recorded.");
            return;
        }
        const accountSuite = accounts ? require("./accounts-phase17.cjs") : null;
        if (accountSuite) await accountSuite.registration({sql,token,session:context,registrationEmail,fixturePassword:password});
        if (accountSuite) await accountSuite.prepare({sql,token,people,sessions,fixtureSubject});
        const {owner, peer, teacher, stranger, otherSection, foreign} = sessions;
        const early = submission("early");
        const csrf = await token(owner, early);
        const channelPath = root.slice(0, -"/assignments".length);
        for (const actor of [teacher, owner, otherSection]) {
            const page = await actor.get(channelPath);
            assert.equal(page.status(), 200);
            assert.ok((await page.text()).includes(root));
        }
        for (const actor of [stranger, foreign]) assert.equal((await actor.get(channelPath)).status(), 404);
        assert.ok(!(await (await owner.get(root)).text()).includes(assignment("draft")));
        const submit = (actor, url, stamp, fields={}) => actor.post(url, {
            multipart:{Text:"Synthetic student work", __RequestVerificationToken:stamp, ...fields}
        });
        assert.equal((await anonymous.get(early)).status(), 302);
        assert.equal((await owner.post(early, {form:{Text:"No token"}})).status(), 400);
        for (const actor of [foreign, otherSection]) assert.equal((await actor.get(early)).status(), 404);
        assert.equal((await owner.get(submission("draft"))).status(), 404);
        assert.equal((await submit(owner, submission("draft"), csrf)).status(), 404);
        const draft = assignment("draft");
        const draftToken = await token(teacher, draft);
        const draftVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2)
            FROM dbo.EducationalAssignments WHERE Id=${assignments.draft};`);
        const published = await teacher.post(draft, {form:{Operation:"publish", Version:draftVersion, __RequestVerificationToken:draftToken}});
        assert.equal(published.status(), 302);
        assert.equal(published.headers().location, draft);
        assert.equal((await owner.get(draft)).status(), 200);
        assert.equal((await otherSection.get(draft)).status(), 404);
        assert.equal((await submit(owner, submission("closed"), csrf)).status(), 409);
        assert.equal((await submit(owner, submission("otherSection"), csrf)).status(), 404);
        assert.equal((await submit(owner, root + "/" + randomUUID() + "/submission", csrf)).status(), 404);
        for (const bad of [
            upload("test.exe", "application/pdf", pdf),
            upload("test.pdf", "image/png", pdf),
            upload("test.pdf", "application/pdf", png),
            upload("large.pdf", "application/pdf", Buffer.alloc(5 * 1024 * 1024 + 1))
        ]) assert.equal((await submit(owner, early, csrf, {Files:bad})).status(), 400);
        assert.equal((await owner.post(early, {data:Buffer.alloc(17 * 1024 * 1024 + 1)})).status(), 413);

        for (const [count, bytes] of [[5, pdf], [4, Buffer.concat([pdf, Buffer.alloc(4 * 1024 * 1024)])]]) {
            const excess = new FormData();
            excess.set("Text", "Synthetic work over upload limits");
            excess.set("__RequestVerificationToken", csrf);
            for (let index = 0; index < count; index++)
                excess.append("Files", new File([bytes], "fixture.pdf", {type:"application/pdf"}));
            assert.equal((await owner.post(early, {multipart:excess})).status(), 400);
        }
        assert.equal(sql(`SELECT COUNT(*) FROM dbo.AssignmentSubmissions WHERE SchoolId=${school};`), "0");

        const files = new FormData();
        files.set("Text", "Synthetic student work");
        files.set("__RequestVerificationToken", csrf);
        files.set("StudentId", people.peer.profile.slice(1, -1));
        files.set("AssignmentId", assignments.late.slice(1, -1));
        files.set("Late", "true");
        files.append("Files", new File([pdf], "../unsafe?.pdf", {type:"application/pdf"}));
        files.append("Files", new File([jpeg], "photo.jpg", {type:"image/jpeg"}));
        files.append("Files", new File([png], "photo.png", {type:"image/png"}));
        files.append("Files", new File([webp], "photo.webp", {type:"image/webp"}));
        const created = await owner.post(early, {multipart:files, maxRedirects:0});
        assert.equal(created.status(), 302);
        assert.equal(created.headers().location, early);
        const [sid, version, late] = sql(`SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2),':',Late)
            FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.early} AND StudentId=${people.owner.profile};`).split(":");
        assert.equal(late, "0");
        assert.equal((await submit(owner, early, csrf)).status(), 409);
        const review = assignment("early") + "/submissions/" + sid.toLowerCase();
        const roster = await teacher.get(assignment("early") + "/submissions");
        assert.equal(roster.status(), 200);
        assert.match(await roster.text(), /owner/);
        assert.equal((await stranger.get(review)).status(), 404);
        assert.equal((await peer.get(review)).status(), 302);
        const receipt = await teacher.get(review);
        assert.equal(receipt.status(), 200);
        const receiptHtml = await receipt.text();
        assert.match(receiptHtml, /unsafe\.pdf/);
        assert.doesNotMatch(receiptHtml, /unsafe\?/);
        const downloads = [...receiptHtml.matchAll(/href="([^"]+\/attachments\/[^"]+)"/g)].map(match => match[1]);
        assert.equal(downloads.length, 4);
        for (const download of downloads) {
            for (const actor of [teacher, owner]) {
                const response = await actor.get(download);
                assert.equal(response.status(), 200);
                assert.match(response.headers()["content-disposition"], /^attachment/);
                assert.equal(response.headers()["x-content-type-options"], "nosniff");
                assert.ok([pdf, jpeg, png, webp].some(bytes => bytes.length === Number(response.headers()["content-length"])));
                assert.ok([pdf, jpeg, png, webp].map(bytes => bytes.toString("hex")).includes((await response.body()).toString("hex")));
            }
            for (const actor of [peer, otherSection, foreign, stranger]) assert.equal((await actor.get(download)).status(), 404);
        }
        const submittedAt = sql(`SELECT SubmittedAt FROM dbo.AssignmentSubmissions WHERE Id='${sid}';`);
        const removed = downloads[0].split("/").at(-1);
        const competingEdits = await Promise.all(["Updated work", "Concurrent update"].map(Text =>
            submit(owner, early, csrf, {Version:version, Text, Remove:removed})));
        assert.deepEqual(competingEdits.map(response => response.status()).sort(), [302,409]);
        assert.equal((await teacher.get(downloads[0])).status(), 404);
        assert.equal(sql(`SELECT SubmittedAt FROM dbo.AssignmentSubmissions WHERE Id='${sid}';`), submittedAt);
        assert.equal((await submit(owner, early, csrf, {Version:version})).status(), 409);

        const duplicate = await Promise.all([submit(owner, submission("concurrent"), csrf),
            submit(owner, submission("concurrent"), csrf)]);
        assert.deepEqual(duplicate.map(response => response.status()).sort(), [302,409]);
        assert.equal((await submit(owner, submission("late"), csrf)).status(), 302);
        assert.equal(sql(`SELECT Late FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.late};`), "1");
        const lateDetails = (await (await owner.get(assignment("late"))).text())
            .replace(/&#x([0-9a-f]+);/gi, (_, hex) => String.fromCodePoint(parseInt(hex, 16)));
        assert.match(lateDetails, /متأخر/);
        const lateVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.late};`);
        assert.equal((await submit(owner, submission("late"), csrf, {Version:lateVersion})).status(), 409);

        const currentVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.early};`);
        sql(`UPDATE dbo.EducationalAssignments SET DueAt=SYSUTCDATETIME() WHERE Id=${assignments.early} AND SchoolId=${school};`);
        assert.equal((await submit(owner, early, csrf, {Version:currentVersion})).status(), 409);
        const closePath = assignment("freshClosed");
        assert.equal((await submit(owner, submission("freshClosed"), csrf)).status(), 302);
        const closeVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.EducationalAssignments WHERE Id=${assignments.freshClosed};`);
        const closedSubmissionVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AssignmentSubmissions WHERE AssignmentId=${assignments.freshClosed};`);
        assert.equal((await teacher.post(closePath, {form:{Operation:"close", Version:closeVersion,
            __RequestVerificationToken:await token(teacher, closePath)}})).status(), 302);
        assert.equal((await submit(owner, submission("freshClosed"), csrf, {Version:closedSubmissionVersion})).status(), 409);
        assert.equal((await owner.get(closePath)).status(), 404);
        assert.equal((await owner.get(submission("freshClosed"))).status(), 200);
        assert.equal((await peer.get(submission("freshClosed"))).status(), 404);

        const evaluation = evaluations ? await require("./assignment-evaluations-phase13.cjs")({
            sql, token, people, sessions, sid, review, early, school, foreignSchool, year, section, assignments, root
        }) : null;
        const monitor = monitoring ? await require("./academic-monitoring-phase14.cjs")({
            sql, token, people, sessions, school, foreignSchool, year, section, channel, assignments
        }) : null;
        const promotion = promotions ? await require("./student-promotions-phase15.cjs")({
            sql, token, people, sessions, school, foreignSchool, year, section, promotionStudents
        }) : null;
        const hiring = recruitment ? await require("./recruitment-phase16.cjs")({
            sql, token, people, sessions, school, foreignSchool, anonymous, fixtureSubject
        }) : null;
        const accountResult = accountSuite ? await accountSuite.verify({
            sql,token,people,sessions,school,assignments,anonymous,session:context,pickup,fixturePassword:password
        }) : null;
        const browser = await chromium.launch({channel:"msedge"});
        try {
            for (const [actor, url] of [[owner, evaluation ? early : submission("concurrent")], [teacher, review], ...(evaluation ? [[sessions.manager, evaluation.managerPath]] : []), ...(monitor ? [[sessions.manager, monitor.root], [teacher, monitor.record]] : []), ...(promotion ? [[sessions.manager, promotion.index], [sessions.manager, promotion.batch]] : []), ...(hiring?.pages ?? []), ...(accountResult?.pages ?? [])]) {
                for (const width of [1440,390]) for (const theme of ["light","dark"]) {
                    const profile = await browser.newContext({ignoreHTTPSErrors:true, storageState:await actor.storageState(),
                        viewport:{width,height:900}});
                    try {
                        await profile.addInitScript(value => localStorage.setItem("orbit.settings.appearance", JSON.stringify(value)), theme);
                        const page = await profile.newPage();
                        const errors = [];
                        page.on("pageerror", error => errors.push(error.message));
                        page.on("response", response => { if (response.url().startsWith(baseURL) && response.status() >= 400) errors.push(response.url()); });
                        assert.equal((await page.goto(baseURL + url)).status(), 200);
                        assert.equal(await page.locator("html").getAttribute("dir"), "rtl");
                        assert.equal(await page.locator("body").getAttribute("data-theme"), theme);
                        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
                        assert.deepEqual(errors, []);
                    } finally { await profile.close(); }
                }
            }
        } finally { await browser.close(); }

        sql(`UPDATE dbo.EnrollmentPlacements SET EffectiveTo=SYSUTCDATETIME()
              WHERE EnrollmentId=${people.owner.enrollment} AND SchoolId=${school};`);
        assert.equal((await owner.get(early)).status(), 404);
        assert.equal((await owner.get(downloads[1])).status(), 404);
        assert.equal((await teacher.get(review)).status(), 200);
        if (evaluation) {
            sql(`UPDATE dbo.EnrollmentPlacements SET EffectiveTo=NULL WHERE EnrollmentId=${people.owner.enrollment} AND SchoolId=${school};`);
        }
        sql(`UPDATE dbo.AcademicYears SET Status='Archived', ArchivedAt=SYSUTCDATETIME()
              WHERE Id=${year} AND SchoolId=${school};`);
        assert.equal((await peer.get(early)).status(), 200);
        assert.equal((await peer.get(channelPath)).status(), 200);
        assert.equal((await teacher.get(channelPath)).status(), 200);
        assert.equal((await submit(peer, early, await token(peer, "/login"))).status(), 409);
        assert.equal((await teacher.get(review)).status(), 200);
        if (monitor) await monitor.archived();
        if (promotion) await promotion.archived();
        if (evaluation) await evaluation.archived();
        sql(`UPDATE dbo.SchoolTeachers SET Status='Inactive' WHERE Id=${people.teacher.member} AND SchoolId=${school};`);
        assert.equal((await teacher.get(review)).status(), 404);
        assert.equal((await teacher.get(downloads[1])).status(), 404);
        if (monitor) {
            await monitor.revoked();
            console.log("PASS: Phase 14 records, security, statistics, audit, archival, pagination and Edge.");
        }
        if (accountResult) console.log("PASS: Phase 17 accounts, security mail pickup, notifications, authorization and Edge.");
        if (hiring) {
            await hiring.revoked();
            console.log("PASS: Phase 16 recruitment, concurrent interviews and decisions, audit, Meetings, authorization and Edge.");
        }
        if (promotion) console.log("PASS: Phase 15 promotion, graduation, corrections, audit, authorization, archival and Edge.");
        if (evaluation) console.log("PASS: Phase 13 grades, release and correction privacy, audit history, school scope, revocation and Edge.");
        console.log("PASS: targeted Phase 10 channel and Phase 11 assignment regressions.");
        console.log("PASS: Phase 12 HTTPS workflows, deadline and closure, concurrency, authorization, upload validation, downloads, and Edge RTL Light/Dark desktop/mobile.");
    } catch (error) {
        if (hostErrors) console.error(hostErrors);
        throw error;
    } finally {
        try {
            if (seeded) {
                cleanup();
                console.log("PASS: synthetic school and account cleanup.");
            }
        } finally {
            await Promise.all(contexts.map(actor => actor.dispose()));
            if (host.exitCode === null) host.kill();
            if (pickup) {
                for (const name of fs.readdirSync(pickup)) fs.unlinkSync(path.join(pickup,name));
                fs.rmdirSync(pickup);
            }
        }
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});

