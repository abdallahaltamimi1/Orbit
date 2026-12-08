const assert = require('node:assert/strict');
const isolated = require('./isolated-catalog.cjs');
isolated.provision(); // creates the isolated instance and catalog when missing (idempotent)
const {execFileSync,spawn}=require('node:child_process');
const {randomUUID,randomBytes,pbkdf2Sync}=require('node:crypto');
const {createServer}=require('node:net');
const {once}=require('node:events');
const {request,chromium}=require(isolated.playwrightPath);
const root=require('node:path').join(isolated.repository,'Orbit.Web');
const verificationDatabase='ORBIT_FinalVerification_20261202';
const verificationInstance=isolated.instance;
const id=()=>randomUUID(), q=x=>`'${x}'`;
const school=id(), foreignSchool=id(), year=id(), foreignYear=id(), grade=id(), foreignGrade=id(), section=id(), foreignSection=id(), subject=id(), catalog=id(), schoolChannel=id();
const run=id();
const vacancies=Array.from({length:21},id),applicationId=id();
const people=Object.fromEntries(['teacher','student','foreign','manager','otherTeacher','inactive','admin','secondStudent'].map(name=>[name,{id:id(),profile:id(),member:id(),enrollment:id(),email:`channels-${run}-${name}@example.test`} ]));
const password='Aa1!'+id();const salt=randomBytes(16);const header=Buffer.alloc(13);header[0]=1;header.writeUInt32BE(2,1);header.writeUInt32BE(100000,5);header.writeUInt32BE(salt.length,9);const hash=Buffer.concat([header,salt,pbkdf2Sync(password,salt,100000,32,'sha512')]).toString('base64');
function sql(statement){const guard=`SET NOCOUNT ON;SET XACT_ABORT ON;IF DB_NAME()<>N'${verificationDatabase}' THROW 51000,'Wrong database',1;IF NOT EXISTS(SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20261123113846_ChannelsServerWorkspace') THROW 51001,'Migration missing',1;`;
try{return execFileSync('sqlcmd',['-S',verificationInstance,'-d',verificationDatabase,'-E','-C','-I','-b','-W','-h','-1'],{input:guard+statement+'\nGO\n',encoding:'utf8',stdio:['pipe','pipe','pipe']}).trim()}catch(e){throw Error('SQL fixture failed: '+(e.stdout||'')+' '+(e.stderr||''))}}
function seed(){sql(`BEGIN TRANSACTION;
INSERT dbo.SubjectCatalog(Id,Code,NormalizedCode,NameEn,IsActive) VALUES(${q(catalog)},'C-${run.slice(0,18)}','C-${run.slice(0,18)}','Channel test subject',1);
INSERT dbo.Schools(Id,Name,NormalizedName,Type,Location,Contact,Status) VALUES(${q(school)},'Channels ${run}','CHANNELS ${run}','Private','Amman','Test','Approved'),(${q(foreignSchool)},'Foreign ${run}','FOREIGN ${run}','Private','Amman','Test','Approved');
INSERT dbo.AcademicYears(Id,SchoolId,Name,NormalizedName,StartDate,EndDate,Status,ActivatedAt) VALUES(${q(year)},${q(school)},'Test','TEST','2020-01-01','2099-12-31','Active',SYSUTCDATETIME()),(${q(foreignYear)},${q(foreignSchool)},'Test','TEST','2020-01-01','2099-12-31','Active',SYSUTCDATETIME());
INSERT dbo.Grades(Id,SchoolId,Name,NormalizedName) VALUES(${q(grade)},${q(school)},'Test','TEST'),(${q(foreignGrade)},${q(foreignSchool)},'Test','TEST');
INSERT dbo.Sections(Id,SchoolId,AcademicYearId,GradeId,Name,NormalizedName) VALUES(${q(section)},${q(school)},${q(year)},${q(grade)},'A','A'),(${q(foreignSection)},${q(foreignSchool)},${q(foreignYear)},${q(foreignGrade)},'A','A');
INSERT dbo.SchoolSubjects(Id,SchoolId,Name,NormalizedName) VALUES(${q(subject)},${q(school)},'Test','TEST');
${Object.entries(people).map(([name,p])=>{const role=name==='admin'?'Admin':name==='manager'?'School':name==='teacher'||name==='otherTeacher'?'Teacher':'Student';const sid=name==='foreign'?foreignSchool:school;const yid=name==='foreign'?foreignYear:year;const sec=name==='foreign'?foreignSection:section;return `INSERT dbo.AspNetUsers(Id,DisplayName,UserName,NormalizedUserName,Email,NormalizedEmail,PasswordHash,SecurityStamp,EmailConfirmed,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnabled,AccessFailedCount,AccountStatus) VALUES(${q(p.id)},'${name}',${q(p.email)},UPPER(${q(p.email)}),${q(p.email)},UPPER(${q(p.email)}),${q(hash)},NEWID(),1,0,0,1,0,'${name==='inactive'?'Inactive':'Active'}');
INSERT dbo.AspNetUserRoles(UserId,RoleId) SELECT ${q(p.id)},Id FROM dbo.AspNetRoles WHERE Name='${role}';
${role==='Admin'?'':role==='School'?`INSERT dbo.SchoolMemberships(SchoolId,UserId,MembershipRole,Status,JoinedAt) VALUES(${q(school)},${q(p.id)},'Manager','Active',SYSUTCDATETIME());`:role==='Teacher'?`INSERT dbo.Teachers(Id,UserId,FullName) VALUES(${q(p.profile)},${q(p.id)},'${name}');`:`INSERT dbo.Students(Id,UserId,FullName) VALUES(${q(p.profile)},${q(p.id)},'${name}');INSERT dbo.SchoolStudents(Id,SchoolId,StudentId,StudentCode,NormalizedCode) VALUES(${q(p.member)},${q(sid)},${q(p.profile)},'${name}',UPPER('${name}'));INSERT dbo.StudentEnrollments(Id,SchoolId,AcademicYearId,SchoolStudentId,StudentId) VALUES(${q(p.enrollment)},${q(sid)},${q(yid)},${q(p.member)},${q(p.profile)});INSERT dbo.EnrollmentPlacements(SchoolId,AcademicYearId,EnrollmentId,SectionId,EffectiveFrom,GradeNameSnapshot,SectionNameSnapshot,ActorId) VALUES(${q(sid)},${q(yid)},${q(p.enrollment)},${q(sec)},DATEADD(day,-1,SYSUTCDATETIME()),'Test','A',${q(p.id)});`}`}).join('\n')}
INSERT dbo.SchoolTeachers(Id,SchoolId,TeacherId) VALUES(${q(people.teacher.member)},${q(school)},${q(people.teacher.profile)});
INSERT dbo.TeachingAssignments(SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId) VALUES(${q(school)},${q(year)},${q(section)},${q(subject)},${q(people.teacher.member)});
INSERT dbo.Channels(Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt) VALUES(${q(schoolChannel)},${q(school)},${q(year)},${q(subject)},${q(people.teacher.id)},'School','Test channel','${run}',1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME());
INSERT dbo.ChannelSections(ChannelId,SectionId,SchoolId,AcademicYearId,SubjectId) VALUES(${q(schoolChannel)},${q(section)},${q(school)},${q(year)},${q(subject)});
COMMIT;`)}
function cleanup(){const users=Object.values(people).map(p=>q(p.id)).join(',');sql(`BEGIN TRANSACTION;
DELETE dbo.Applications WHERE Id=${q(applicationId)};
DELETE dbo.Opportunities WHERE Id IN (${vacancies.map(q).join(',')});
DELETE dbo.Notifications WHERE RecipientId IN (${users});
DELETE dbo.AdminModerationAudits WHERE AdminId=${q(people.admin.id)};
DELETE dbo.ChannelPostReports WHERE ReporterId IN (${users});
DELETE dbo.ChannelPostLikes WHERE PostId IN (SELECT p.Id FROM dbo.ChannelPosts p WHERE p.ChannelId=${q(schoolChannel)} OR p.ChannelId IN (SELECT c.Id FROM dbo.Channels c WHERE c.OwnerUserId=${q(people.teacher.id)} AND c.NameEn LIKE 'Channels test%'));
DELETE dbo.ChannelComments WHERE PostId IN (SELECT p.Id FROM dbo.ChannelPosts p WHERE p.ChannelId=${q(schoolChannel)} OR p.ChannelId IN (SELECT c.Id FROM dbo.Channels c WHERE c.OwnerUserId=${q(people.teacher.id)} AND c.NameEn LIKE 'Channels test%'));
DELETE dbo.ChannelPostFiles WHERE PostId IN (SELECT p.Id FROM dbo.ChannelPosts p WHERE p.ChannelId=${q(schoolChannel)} OR p.ChannelId IN (SELECT c.Id FROM dbo.Channels c WHERE c.OwnerUserId=${q(people.teacher.id)} AND c.NameEn LIKE 'Channels test%'));
DELETE dbo.ChannelPosts WHERE ChannelId=${q(schoolChannel)} OR ChannelId IN (SELECT Id FROM dbo.Channels WHERE OwnerUserId=${q(people.teacher.id)} AND NameEn LIKE 'Channels test%');
DELETE dbo.ChannelMemberships WHERE UserId IN (${users});
DELETE dbo.Channels WHERE OwnerUserId=${q(people.teacher.id)} AND Kind='Independent' AND NameEn LIKE 'Channels test%';
DELETE dbo.ChannelSections WHERE ChannelId=${q(schoolChannel)};DELETE dbo.Channels WHERE Id=${q(schoolChannel)};
DELETE dbo.TeachingAssignments WHERE SchoolId=${q(school)};DELETE dbo.SchoolTeachers WHERE SchoolId=${q(school)};
DELETE dbo.EnrollmentPlacements WHERE SchoolId IN (${q(school)},${q(foreignSchool)});DELETE dbo.StudentEnrollments WHERE SchoolId IN (${q(school)},${q(foreignSchool)});DELETE dbo.SchoolStudents WHERE SchoolId IN (${q(school)},${q(foreignSchool)});
DELETE dbo.SchoolMemberships WHERE SchoolId=${q(school)} AND UserId=${q(people.manager.id)};
DELETE dbo.Teachers WHERE UserId IN (${q(people.teacher.id)},${q(people.otherTeacher.id)});DELETE dbo.Students WHERE UserId IN (${q(people.student.id)},${q(people.foreign.id)},${q(people.inactive.id)},${q(people.secondStudent.id)});
DELETE dbo.AspNetUserRoles WHERE UserId IN (${users});DELETE dbo.AspNetUsers WHERE Id IN (${users});
DELETE dbo.Sections WHERE SchoolId IN (${q(school)},${q(foreignSchool)});DELETE dbo.Grades WHERE SchoolId IN (${q(school)},${q(foreignSchool)});DELETE dbo.SchoolSubjects WHERE SchoolId=${q(school)};DELETE dbo.AcademicYears WHERE SchoolId IN (${q(school)},${q(foreignSchool)});DELETE dbo.Schools WHERE Id IN (${q(school)},${q(foreignSchool)});DELETE dbo.SubjectCatalog WHERE Id=${q(catalog)};COMMIT;`)}
async function main(){const socket=createServer();socket.listen(0,'127.0.0.1');await once(socket,'listening');const baseURL='https://localhost:'+socket.address().port;await new Promise(r=>socket.close(r));
const app=spawn('dotnet',['bin/Release/net10.0/Orbit.Web.dll'],{cwd:root,env:{...process.env,ASPNETCORE_ENVIRONMENT:'AreaMigrationTest',DOTNET_ENVIRONMENT:'AreaMigrationTest',Orbit__DevelopmentDatabase:undefined,Orbit__AreaMigrationTest__Database:verificationDatabase,Orbit__AreaMigrationTest__SqlInstance:verificationInstance,ASPNETCORE_URLS:baseURL,Logging__LogLevel__Default:'Warning',Orbit__SecurityMail__EnableSmtp:'false'},stdio:['ignore','pipe','pipe'],windowsHide:true});let logs='';for(const stream of [app.stdout,app.stderr])stream.on('data',b=>logs+=b);
const contexts=[];const context=async()=>{const c=await request.newContext({baseURL,ignoreHTTPSErrors:true,maxRedirects:0});contexts.push(c);return c};let seeded=false;
try{const anon=await context();for(let i=0;i<120;i++){try{if((await anon.get('/login',{timeout:500})).status()===200)break}catch{}if(i===119||app.exitCode!==null)throw Error('HTTPS host failed '+logs);await new Promise(r=>setTimeout(r,250))}seed();seeded=true;
async function token(c,path){const r=await c.get(path);assert.equal(r.status(),200,path);const m=(await r.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'token '+path);return m[1]}
const sessions={};for(const [name,p] of Object.entries(people)){const c=await context();const t=await token(c,'/login');const r=await c.post('/login',{form:{Email:p.email,Password:password,__RequestVerificationToken:t}});if(name==='inactive')assert.notEqual(r.status(),302,'inactive login');else assert.equal(r.status(),302,name+' login');sessions[name]=c}
const {teacher,student,foreign,manager,otherTeacher,inactive}=sessions;
assert.equal((await student.get('/channel-workspace/'+schoolChannel)).status(),200,'school enrolled');assert.equal((await foreign.get('/channel-workspace/'+schoolChannel)).status(),404,'cross school');assert.equal((await otherTeacher.get('/channel-workspace/'+schoolChannel)).status(),404,'other teacher');assert.notEqual((await inactive.get('/channel-workspace/'+schoolChannel)).status(),200,'inactive');
let t=await token(teacher,'/channel-workspace');let r=await teacher.post('/channel-workspace/independent',{form:{name:'Channels test '+run,subjectId:catalog,privateChannel:'true',__RequestVerificationToken:t}});assert.equal(r.status(),200,'create private');let body=await r.text();let code=body.match(/data-join-code>\s*(ORB[A-F0-9]{16})\s*</)?.[1];let channel=body.match(/data-join-channel-id>\s*([a-f0-9-]{36})\s*</)?.[1];assert.ok(code&&channel,'one-time code and id');assert.equal((await otherTeacher.get('/channel-workspace/'+channel)).status(),404,'private ownership');assert.equal((await student.get('/channel-workspace/'+channel)).status(),404,'private prejoin');
t=await token(student,'/channel-workspace/'+channel+'/join');r=await student.post('/channel-workspace/'+channel+'/join',{form:{code:'BADCODE',__RequestVerificationToken:t}});assert.equal(r.status(),400,'invalid code');r=await student.post('/channel-workspace/'+channel+'/join',{form:{code,__RequestVerificationToken:t}});assert.equal(r.status(),302,'valid code');assert.equal((await student.get('/channel-workspace/'+channel)).status(),200,'member read');r=await student.post('/channel-workspace/'+channel+'/join',{form:{code,__RequestVerificationToken:t}});assert.equal(r.status(),302,'duplicate join');assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelMemberships WHERE ChannelId=${q(channel)} AND UserId=${q(people.student.id)};`),'1');
t=await token(teacher,'/channel-workspace/'+channel);r=await teacher.post('/channel-workspace/'+channel+'/posts',{multipart:{kind:'Announcement',title:'Test announcement',body:'Test body',__RequestVerificationToken:t}});assert.equal(r.status(),302,'post');let post=sql(`SELECT Id FROM dbo.ChannelPosts WHERE ChannelId=${q(channel)} AND Title='Test announcement';`);assert.match(post,/^[a-f0-9-]{36}$/i);assert.equal((await student.get('/channel-workspace/'+channel)).status(),200,'student post');
let studentToken=await token(student,'/channel-workspace/'+channel);r=await student.post(`/channel-workspace/${channel}/posts/${post}/comments`,{form:{body:'Test comment',__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'comment');let comment=sql(`SELECT Id FROM dbo.ChannelComments WHERE PostId=${q(post)} AND Body='Test comment';`);assert.match(comment,/^[a-f0-9-]{36}$/i);r=await student.post(`/channel-workspace/${channel}/posts/${post}/comments`,{form:{body:'Test reply',parentId:comment,__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'reply');r=await student.post(`/channel-workspace/${channel}/posts/${post}/like`,{form:{__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'like');r=await student.post(`/channel-workspace/${channel}/posts/${post}/like`,{form:{__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'duplicate like');assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPostLikes WHERE PostId=${q(post)} AND UserId=${q(people.student.id)};`),'1');r=await student.post(`/channel-workspace/${channel}/posts/${post}/unlike`,{form:{__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'unlike');
assert.equal((await foreign.get(`/channel-workspace/${channel}/posts/${post}/files/${id()}`)).status(),404,'foreign file denial');
const png=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6q94AAAAASUVORK5CYII=','base64');r=await teacher.post(`/channel-workspace/${channel}/posts/${post}/files`,{multipart:{files:{name:'test.png',mimeType:'image/png',buffer:png},__RequestVerificationToken:t}});assert.equal(r.status(),302,'upload');let file=sql(`SELECT Id FROM dbo.ChannelPostFiles WHERE PostId=${q(post)};`);assert.match(file,/^[a-f0-9-]{36}$/i);assert.equal((await student.get(`/channel-workspace/${channel}/posts/${post}/files/${file}`)).status(),200,'member download');assert.equal((await foreign.get(`/channel-workspace/${channel}/posts/${post}/files/${file}`)).status(),404,'foreign download');
assert.equal((await teacher.post(`/channel-workspace/${channel}/posts/${post}/files`,{multipart:{files:{name:'bad.png',mimeType:'image/png',buffer:Buffer.from('not a png')},__RequestVerificationToken:t}})).status(),400,'bad signature');
assert.equal((await student.post(`/channel-workspace/${channel}/posts/${post}/delete`,{form:{version:'INVALID',confirmed:'true',__RequestVerificationToken:studentToken}})).status(),404,'student cannot delete teacher post');
assert.equal((await foreign.post(`/channel-workspace/${channel}/posts/${post}/like`,{form:{__RequestVerificationToken:await token(foreign,'/channel-workspace/'+channel+'/join')}})).status(),404,'foreign cannot like');
assert.equal((await student.post(`/channel-workspace/${channel}/posts/${post}/like`,{form:{}})).status(),400,'CSRF enforced');
assert.equal((await student.get(`/school-channels/${schoolChannel}/lesson-plans`)).status(),200,'lesson planner enrolled');
assert.equal((await foreign.get(`/school-channels/${schoolChannel}/lesson-plans`)).status(),404,'lesson planner foreign');
assert.equal((await student.get(`/lesson-planner/shared/${id()}/resources/${id()}`)).status(),404,'resource requires share');
let studentHtml=await (await student.get('/channel-workspace/'+channel)).text();let commentVersion=studentHtml.match(new RegExp(`data-o-set-comment="${comment}"[\\s\\S]{0,80}?data-o-set-version="([A-F0-9]{16})"`,'i'))?.[1];assert.ok(commentVersion,'comment version');
r=await student.post(`/channel-workspace/${channel}/posts/${post}/comments/${comment}/edit`,{form:{body:'Edited comment',version:commentVersion,__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'edit own comment');
let teacherHtml=await (await teacher.get('/channel-workspace/'+channel)).text();let postVersion=teacherHtml.match(new RegExp(`data-o-set-post="${post}" data-o-set-version="([A-F0-9]{16})"`,'i'))?.[1];assert.ok(postVersion,'post version');
r=await teacher.post(`/channel-workspace/${channel}/posts/${post}/edit`,{form:{kind:'Post',title:'Edited announcement',body:'Edited body',version:postVersion,__RequestVerificationToken:t}});assert.equal(r.status(),302,'edit own post');
assert.equal((await manager.get('/channel-workspace/'+schoolChannel)).status(),200,'school manager read');
let managerToken=await token(manager,'/channel-workspace/'+schoolChannel);r=await manager.post(`/channel-workspace/${schoolChannel}/posts`,{multipart:{kind:'Post',title:'Manager post',body:'School moderation',__RequestVerificationToken:managerToken}});assert.equal(r.status(),302,'school manager post');
assert.equal((await student.get('/channel-workspace/'+schoolChannel)).status(),200,'student sees manager post');
assert.equal((await foreign.get('/channel-workspace/'+schoolChannel)).status(),404,'foreign cannot see manager post');
r=await student.post('/channel-workspace/'+channel+'/leave',{form:{confirmed:'true',__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'leave');assert.equal((await student.get('/channel-workspace/'+channel)).status(),404,'left access');assert.equal((await student.get(`/channel-workspace/${channel}/posts/${post}/files/${file}`)).status(),404,'left file access');
sql(`UPDATE dbo.Channels SET JoinCodeExpiresAt=DATEADD(minute,-1,SYSUTCDATETIME()) WHERE Id=${q(channel)};`);r=await student.post('/channel-workspace/'+channel+'/join',{form:{code,__RequestVerificationToken:studentToken}});assert.equal(r.status(),400,'expired code');
t=await token(teacher,'/channel-workspace/'+channel);let version=(await (await teacher.get('/channel-workspace/'+channel)).text()).match(/name="version" value="([A-F0-9]{16})"/)?.[1];assert.ok(version,'rotation version');r=await teacher.post('/channel-workspace/'+channel+'/code',{form:{version,confirmed:'true',__RequestVerificationToken:t}});assert.equal(r.status(),200,'rotate');let newCode=(await r.text()).match(/ORB[A-F0-9]{16}/)?.[0];assert.ok(newCode&&newCode!==code,'new code');r=await student.post('/channel-workspace/'+channel+'/join',{form:{code,__RequestVerificationToken:studentToken}});assert.equal(r.status(),400,'old code rejected');r=await student.post('/channel-workspace/'+channel+'/join',{form:{code:newCode,__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'new code accepted');
sql(`UPDATE dbo.AcademicYears SET Status='Archived',ArchivedAt=SYSUTCDATETIME() WHERE Id=${q(year)};`);assert.equal((await student.get('/channel-workspace/'+schoolChannel)).status(),404,'archived student access');r=await teacher.post('/channel-workspace/'+schoolChannel+'/posts',{multipart:{kind:'Post',title:'Blocked',body:'No write',__RequestVerificationToken:t}});assert.equal(r.status(),404,'archived teacher write');sql(`UPDATE dbo.AcademicYears SET Status='Active',ArchivedAt=NULL WHERE Id=${q(year)};`);
assert.equal((await student.get(`/school-channels/${schoolChannel}/lesson-plans`)).status(),200,'lesson planner unaffected by independent leave');
studentHtml=await (await student.get('/channel-workspace/'+channel)).text();commentVersion=studentHtml.match(new RegExp(`data-o-open="#cf-comment-delete" data-o-set-post="${post}" data-o-set-comment="${comment}"[\\s\\S]{0,160}?data-o-set-version="([A-F0-9]{16})"`,'i'))?.[1];assert.ok(commentVersion,'comment delete version');
r=await student.post(`/channel-workspace/${channel}/posts/${post}/comments/${comment}/delete`,{form:{version:commentVersion,confirmed:'true',__RequestVerificationToken:studentToken}});assert.equal(r.status(),302,'delete own comment');
teacherHtml=await (await teacher.get('/channel-workspace/'+channel)).text();postVersion=teacherHtml.match(new RegExp(`data-o-open="#cf-delete" data-o-set-post="${post}" data-o-set-version="([A-F0-9]{16})"`,'i'))?.[1];assert.ok(postVersion,'post delete version');
r=await teacher.post(`/channel-workspace/${channel}/posts/${post}/delete`,{form:{version:postVersion,confirmed:'true',__RequestVerificationToken:t}});assert.equal(r.status(),302,'delete own post');
assert.equal((await student.get(`/channel-workspace/${channel}/posts/${post}/files/${file}`)).status(),404,'deleted post media hidden');
const admin=sessions.admin;let adminToken;
assert.notEqual((await student.get('/admin/moderation')).status(),200,'student cannot inspect reports');
assert.notEqual((await teacher.get('/admin/recruitment')).status(),200,'teacher cannot inspect recruitment');
const schoolPost=sql(`SELECT TOP 1 Id FROM dbo.ChannelPosts WHERE ChannelId=${q(schoolChannel)} AND Title='Manager post';`);
assert.match(schoolPost,/^[a-f0-9-]{36}$/i);
assert.equal((await admin.get(`/admin/moderation/${schoolPost}`)).status(),404,'unreported post hidden from admin');
let reportToken=await token(student,'/channel-workspace/'+schoolChannel);
let report=await student.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:'Fixture report from student',__RequestVerificationToken:reportToken}});
assert.equal(report.status(),302,'authorized student report');
assert.equal((await student.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:'Again',__RequestVerificationToken:reportToken}})).status(),409,'duplicate report');
assert.equal((await foreign.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:'Cross-school',__RequestVerificationToken:await token(foreign,'/login')}})).status(),404,'cross-school report denied');
assert.equal((await student.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:' ',__RequestVerificationToken:reportToken}})).status(),400,'report reason required');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPostReports WHERE PostId=${q(schoolPost)};`),'1');
assert.equal(sql(`SELECT IsHidden FROM dbo.ChannelPosts WHERE Id=${q(schoolPost)};`),'0','report does not hide');
let adminResponse=await admin.get('/admin/moderation?state=Pending');let adminHtml=await adminResponse.text();if(!adminHtml.toLowerCase().includes(schoolPost.toLowerCase()))console.log('ADMIN QUEUE DEBUG',adminResponse.status(),adminHtml.slice(adminHtml.indexOf('<main'),adminHtml.indexOf('</main>')+7),sql(`SELECT p.Id,r.ResolvedAt,p.IsHidden,p.DeletedAt FROM dbo.ChannelPosts p JOIN dbo.ChannelPostReports r ON p.Id=r.PostId WHERE p.Id=${q(schoolPost)};`),logs.slice(-1800));assert.ok(adminHtml.toLowerCase().includes(schoolPost.toLowerCase()),'pending queue');
adminToken=await token(admin,`/admin/moderation/${schoolPost}`);
let detail=await (await admin.get(`/admin/moderation/${schoolPost}`)).text();assert.ok(detail.includes('Fixture report from student')&&detail.includes('student'),'admin sees reporter');
version=detail.match(/name="version" value="([A-F0-9]{16})"/i)?.[1];assert.ok(version);
let decision=await admin.post(`/admin/moderation/${schoolPost}/dismiss`,{form:{reason:'Fixture dismissal',version,__RequestVerificationToken:adminToken}});assert.equal(decision.status(),302,'dismiss');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPostReports WHERE PostId=${q(schoolPost)} AND ResolvedAt IS NULL;`),'0');
assert.equal((await admin.get(`/admin/moderation/${schoolPost}`)).status(),200,'dismissed history');
reportToken=await token(teacher,'/channel-workspace/'+schoolChannel);
report=await teacher.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:'Fixture report from teacher',__RequestVerificationToken:reportToken}});assert.equal(report.status(),302,'teacher report after dismissal');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPostReports WHERE PostId=${q(schoolPost)} AND ResolvedAt IS NULL;`),'1','new pending report');
detail=await (await admin.get(`/admin/moderation/${schoolPost}`)).text();version=detail.match(/name="version" value="([A-F0-9]{16})"/i)?.[1];assert.ok(version);
decision=await admin.post(`/admin/moderation/${schoolPost}/hide`,{form:{reason:'Fixture hide reason',version,__RequestVerificationToken:adminToken}});assert.equal(decision.status(),302,'hide');
assert.equal((await admin.post(`/admin/moderation/${schoolPost}/hide`,{form:{reason:'Duplicate',version,__RequestVerificationToken:adminToken}})).status(),409,'duplicate decision blocked');
assert.equal(sql(`SELECT IsHidden FROM dbo.ChannelPosts WHERE Id=${q(schoolPost)};`),'1');
assert.ok(!(await (await student.get('/channel-workspace/'+schoolChannel)).text()).includes('Manager post'),'hidden from members');
for(const path of ['comments','like','unlike','edit','delete','files']){
  const url=`/channel-workspace/${schoolChannel}/posts/${schoolPost}/${path}`;
  const response=await student.post(url,{form:{body:'Test',kind:'Post',title:'Test',version:'INVALID',confirmed:'true',__RequestVerificationToken:reportToken}});
  assert.notEqual(response.status(),302,'hidden post '+path);
}
assert.equal(sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE RecipientId=${q(people.manager.id)} AND Message LIKE N'%Fixture hide reason%';`),'1','author notified with reason');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE RecipientId=${q(people.manager.id)} AND Message LIKE N'%student%';`),'0','reporter not revealed');
detail=await (await admin.get(`/admin/moderation/${schoolPost}`)).text();version=detail.match(/name="version" value="([A-F0-9]{16})"/i)?.[1];assert.ok(version);
decision=await admin.post(`/admin/moderation/${schoolPost}/restore`,{form:{reason:'Fixture restore reason',version,__RequestVerificationToken:adminToken}});assert.equal(decision.status(),302,'restore');
assert.equal(sql(`SELECT IsHidden FROM dbo.ChannelPosts WHERE Id=${q(schoolPost)};`),'0');
assert.ok((await (await student.get('/channel-workspace/'+schoolChannel)).text()).includes('Manager post'),'restored to members');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.Notifications WHERE RecipientId=${q(people.manager.id)} AND Message LIKE N'%Fixture restore reason%';`),'1','restore notification');
let thirdToken=await token(sessions.secondStudent,'/channel-workspace/'+schoolChannel);
assert.equal((await sessions.secondStudent.post(`/channel-workspace/${schoolChannel}/posts/${schoolPost}/report`,{form:{reason:'After restoration',__RequestVerificationToken:thirdToken}})).status(),302,'new report after restoration');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPostReports WHERE PostId=${q(schoolPost)} AND ResolvedAt IS NULL;`),'1');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.AdminModerationAudits WHERE PostId=${q(schoolPost)} AND AdminId=${q(people.admin.id)} AND Reason IN ('Fixture dismissal','Fixture hide reason','Fixture restore reason');`),'3','audit actions');
// Private-channel evidence is visible only after a valid report.
t=await token(teacher,'/channel-workspace/'+channel);
for(const title of ['Private unreported '+run,'Private reported '+run])assert.equal((await teacher.post(`/channel-workspace/${channel}/posts`,{multipart:{kind:'Post',title,body:'Private fixture content',__RequestVerificationToken:t}})).status(),302);
const privateUnreported=sql(`SELECT Id FROM dbo.ChannelPosts WHERE ChannelId=${q(channel)} AND Title='Private unreported ${run}';`);
const privateReported=sql(`SELECT Id FROM dbo.ChannelPosts WHERE ChannelId=${q(channel)} AND Title='Private reported ${run}';`);
assert.equal((await admin.get(`/admin/moderation/${privateUnreported}`)).status(),404,'unrelated private post denied');
const privateToken=await token(student,'/channel-workspace/'+channel);
assert.equal((await student.post(`/channel-workspace/${channel}/posts/${privateReported}/report`,{form:{reason:'Private fixture report',__RequestVerificationToken:privateToken}})).status(),302);
const privateDetail=await (await admin.get(`/admin/moderation/${privateReported}`)).text();assert.ok(privateDetail.includes('Private fixture content'),'reported private content visible to admin');
assert.equal((await foreign.get(`/admin/moderation/${privateReported}`)).status(),302,'nonadmin private detail denied');
const privateFile=id();sql(`INSERT dbo.ChannelPostFiles(Id,PostId,DisplayName,ContentType,Size,Content,UploadedAt) VALUES(${q(privateFile)},${q(privateReported)},'private.txt','text/plain',4,0x74657374,SYSUTCDATETIME());`);
assert.equal((await admin.get(`/admin/moderation/${privateReported}/files/${privateFile}`)).status(),200,'admin reported attachment');
assert.equal((await admin.get(`/admin/moderation/${privateUnreported}/files/${privateFile}`)).status(),404,'unreported file denied');
let privateVersion=privateDetail.match(/name="version" value="([A-F0-9]{16})"/i)?.[1];assert.ok(privateVersion);
assert.equal((await admin.post(`/admin/moderation/${privateReported}/hide`,{form:{reason:'Private hide',version:privateVersion,__RequestVerificationToken:adminToken}})).status(),302);
assert.equal((await student.get(`/channel-workspace/${channel}/posts/${privateReported}/files/${privateFile}`)).status(),404,'hidden private attachment blocked');
sql(`UPDATE dbo.ChannelPosts SET DeletedAt=SYSUTCDATETIME() WHERE Id=${q(privateReported)};`);
privateVersion=(await (await admin.get(`/admin/moderation/${privateReported}`)).text()).match(/name="version" value="([A-F0-9]{16})"/i)?.[1];
assert.equal(privateVersion,undefined,'deleted post has no restore form');
privateVersion=sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.ChannelPosts WHERE Id=${q(privateReported)};`);
assert.equal((await admin.post(`/admin/moderation/${privateReported}/restore`,{form:{reason:'Deleted stays deleted',version:privateVersion,__RequestVerificationToken:adminToken}})).status(),302,'direct restore preserves deletion');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelPosts WHERE Id=${q(privateReported)} AND DeletedAt IS NOT NULL AND IsHidden=0;`),'1');
assert.ok(!(await (await student.get('/channel-workspace/'+channel)).text()).includes('Private reported '+run),'deleted post remains invisible');

// Two Admin sessions submit the same version; exactly one decision may commit.
assert.equal((await manager.post(`/channel-workspace/${schoolChannel}/posts`,{multipart:{kind:'Post',title:'Concurrent '+run,body:'Fixture',__RequestVerificationToken:managerToken}})).status(),302);
const concurrentPost=sql(`SELECT Id FROM dbo.ChannelPosts WHERE ChannelId=${q(schoolChannel)} AND Title='Concurrent ${run}';`);
assert.equal((await student.post(`/channel-workspace/${schoolChannel}/posts/${concurrentPost}/report`,{form:{reason:'Concurrent report',__RequestVerificationToken:await token(student,'/channel-workspace/'+schoolChannel)}})).status(),302);
const admin2=await context(),loginToken=await token(admin2,'/login');assert.equal((await admin2.post('/login',{form:{Email:people.admin.email,Password:password,__RequestVerificationToken:loginToken}})).status(),302);
const concurrentVersion=(await (await admin.get(`/admin/moderation/${concurrentPost}`)).text()).match(/name="version" value="([A-F0-9]{16})"/i)?.[1];assert.ok(concurrentVersion);
const admin2Token=await token(admin2,`/admin/moderation/${concurrentPost}`);
const outcomes=await Promise.all([admin.post(`/admin/moderation/${concurrentPost}/hide`,{form:{reason:'Concurrent hide',version:concurrentVersion,__RequestVerificationToken:adminToken}}),admin2.post(`/admin/moderation/${concurrentPost}/dismiss`,{form:{reason:'Concurrent dismiss',version:concurrentVersion,__RequestVerificationToken:admin2Token}})]);
assert.deepEqual(outcomes.map(x=>x.status()).sort(),[302,409],'one concurrent decision');
assert.equal(sql(`SELECT COUNT(*) FROM dbo.AdminModerationAudits WHERE PostId=${q(concurrentPost)};`),'1','one concurrent audit');

// Recruitment overview uses aggregate counts and omits applicant fields.
sql(`BEGIN TRANSACTION; ${vacancies.map((job,i)=>`INSERT dbo.Opportunities(Id,SchoolId,SubjectId,Title,Location,Employment,Experience,Grades,Skills,Qualifications,Description,Status,CreatedAt,UpdatedAt) VALUES(${q(job)},${q(school)},${q(catalog)},'Phase3 vacancy ${run} ${i}','Amman','FullTime',2,'7','Fixture','Fixture','Fixture','${i===0?'Published':i===1?'Closed':'Draft'}',SYSUTCDATETIME(),SYSUTCDATETIME());`).join(' ')} INSERT dbo.Applications(Id,SchoolId,OpportunityId,TeacherId,TeacherName,Qualification,Message,Status,CreatedAt,UpdatedAt) VALUES(${q(applicationId)},${q(school)},${q(vacancies[0])},${q(people.teacher.profile)},'Private Applicant ${run}','Private CV ${run}','Private message ${run}','Pending',SYSUTCDATETIME(),SYSUTCDATETIME()); COMMIT;`);
let recruitment=await (await admin.get('/admin/recruitment?search=Phase3%20vacancy%20'+run)).text();
assert.ok(recruitment.includes('Phase3 vacancy '+run)&&recruitment.includes('Channels '+run),'vacancy and school visible');
assert.ok(!recruitment.includes('Private Applicant '+run)&&!recruitment.includes('Private CV '+run)&&!recruitment.includes('Private message '+run),'applicant privacy');
assert.equal((await admin.get('/admin/recruitment?search=Phase3%20vacancy%20'+run+'&page=2')).status(),200,'recruitment pagination');
recruitment=await (await admin.get('/admin/recruitment?status=Published&search=Phase3%20vacancy%20'+run)).text();assert.ok(recruitment.includes('Phase3 vacancy '+run+' 0')&&!recruitment.includes('Phase3 vacancy '+run+' 2'),'recruitment status filter');
const totals=['SELECT COUNT(*) FROM dbo.Opportunities;','SELECT COUNT(*) FROM dbo.Opportunities WHERE Status=\'Draft\';','SELECT COUNT(*) FROM dbo.Opportunities WHERE Status=\'Published\';','SELECT COUNT(*) FROM dbo.Opportunities WHERE Status=\'Closed\';','SELECT COUNT(*) FROM dbo.Applications;'].map(sql).map(Number);
const summaryHtml=await (await admin.get('/admin/recruitment')).text();const shown=[...summaryHtml.matchAll(/<div><b>(\d+)<\/b><span>/g)].slice(0,5).map(x=>Number(x[1]));assert.deepEqual(shown,totals,'all recruitment totals match database');
const browser=await chromium.launch({channel:'msedge',headless:true});
try{const visual=await browser.newContext({baseURL,ignoreHTTPSErrors:true,viewport:{width:390,height:844},storageState:await admin.storageState()});
try{const page=await visual.newPage();for(const path of ['/admin/moderation','/admin/recruitment']){
  for(const theme of ['light','dark']){
    await page.goto(path);await page.evaluate(value=>{localStorage.setItem('orbitTheme',value);window.dispatchEvent(new StorageEvent('storage',{key:'orbitTheme'}));},theme);
    assert.equal(await page.locator('html').getAttribute('dir'),'rtl','RTL '+path);
    assert.equal(await page.locator('body').getAttribute('data-theme'),theme,'theme '+path);
    assert.ok(await page.locator('#orbit-mobile-toggle').isVisible(),'mobile navigation '+path);
    assert.ok(await page.locator('.o-tablewrap').isVisible(),'responsive table '+path);
    assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth+1),'no page overflow '+path);
  }
}}finally{await visual.close()}}finally{await browser.close()}
console.log('PASS: Phase 3 reporting, duplicate/cross-school protection, reported-only Admin access, dismiss/hide/restore, hidden routes, author notices, audit, recruitment read-only and channel regression');
}finally{for(const c of contexts)await c.dispose();app.kill();if(seeded)cleanup();}}
main().catch(e=>{console.error(e.stack||e);process.exitCode=1});
