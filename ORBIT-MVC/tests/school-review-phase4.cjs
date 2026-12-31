const assert = require("node:assert/strict");
const { registerSchool, verifySchool } = require('./school-application-fixture.cjs');
const catalog = require('./isolated-catalog.cjs');
const { randomUUID } = require("node:crypto");
const { execFileSync } = require("node:child_process");
const { request, chromium } = require(catalog.playwrightPath);

assert.ok(process.argv.slice(2).every(arg => ["--academic-years", "--classes-sections", "--student-enrollment", "--teaching", "--teacher-links", "--timetables", "--published-timetables", "--school-channels", "--educational-assignments", "--phase11-timetables"].includes(arg)), "Unknown test mode.");
const educationalAssignments = process.argv.includes("--educational-assignments");
const schoolChannels = educationalAssignments || process.argv.includes("--school-channels");
const publishedTimetables = process.argv.includes("--published-timetables");
const phase11Timetables = process.argv.includes("--phase11-timetables");
const timetables = phase11Timetables || schoolChannels || publishedTimetables || process.argv.includes("--timetables");
const teacherLinks = process.argv.includes("--teacher-links");
const teaching = process.argv.includes("--teaching");
const studentEnrollment = process.argv.includes("--student-enrollment");
const classesSections = process.argv.includes("--classes-sections");
const academicYears = process.argv.includes("--academic-years");
const baseURL = educationalAssignments || phase11Timetables ? "https://localhost:5236" : schoolChannels ? "https://localhost:5235" : publishedTimetables ? "https://localhost:5234" : timetables ? "https://localhost:5233" : teacherLinks ? "https://localhost:5232" : teaching ? "https://localhost:5231" : studentEnrollment ? "https://localhost:5230" : classesSections ? "https://localhost:5229" : academicYears ? "https://localhost:5228" : "https://localhost:5227";
const verificationDatabase = "ORBIT_FinalVerification_20261202";
const verificationInstance = catalog.instance;
const adminEmail = process.env.ORBIT_FINAL_ADMIN_EMAIL;
const tag = randomUUID().slice(0, 8);
const fixturePassword = "Aa1!" + randomUUID();
const email = name => "phase4-review-" + tag + "-" + name + "@example.test";
const sql = query => execFileSync("sqlcmd",
  ["-S",verificationInstance,"-E","-C","-I","-d",verificationDatabase,"-b","-W","-h","-1","-Q",
    `SET NOCOUNT ON; IF DB_NAME()<>N'${verificationDatabase}' THROW 51000,'Wrong database',1; ` + query],
  { encoding:"utf8" }).trim();

async function token(context, path) {
  const page = await context.get(path);
  assert.equal(page.status(), 200, path);
  const value = (await page.text()).match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)?.[1];
  assert.ok(value, path);
  return value;
}

async function post(context, path, fields, source = path) {
  return context.post(path, {
    form: { ...fields, __RequestVerificationToken: await token(context, source) },
    maxRedirects: 0
  });
}

async function denied(context, path) {
  const response = await context.get(path, {maxRedirects:0});
  assert.equal(response.status(), 302, path);
  assert.match(response.headers().location, /\/access-denied/i);
}

async function main() {
  assert.ok(!process.stdin.isTTY, "Pipe the password from the documented secure prompt.");
  const chunks = [];
  for await (const chunk of process.stdin) chunks.push(chunk);
  const adminPassword = Buffer.concat(chunks).toString("utf8").replace(/\r?\n$/, "");
  assert.ok(adminPassword, "Admin password missing.");
  assert.ok(adminEmail?.endsWith("@example.test"), "Isolated Admin email required.");
  const count = sql(`
    SELECT COUNT(*) FROM dbo.AspNetUserRoles ur
    JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId AND r.NormalizedName='ADMIN'
    JOIN dbo.AspNetUsers u ON u.Id=ur.UserId
    WHERE u.NormalizedUserName=UPPER('${adminEmail}') AND u.NormalizedEmail=UPPER('${adminEmail}');
  `);
  assert.equal(count, "1");
  const contexts = [];
  async function session() {
    const context = await request.newContext({baseURL, ignoreHTTPSErrors:true});
    contexts.push(context);
    return context;
  }
  try {
    const admin = await session();
    const adminLogin = await post(admin, "/login", {Email:adminEmail, Password:adminPassword});
    assert.equal(adminLogin.status(),302,"Admin login");
    assert.match(adminLogin.headers()["set-cookie"],/__Host-ORBIT=.*secure.*httponly/i);
    const reviewList = "/admin/school-reviews";
    assert.equal((await admin.get(reviewList)).status(),200);
    const schools = [];
    for (const name of (classesSections || studentEnrollment || teaching || teacherLinks || timetables ? ["a","b"] : ["a","b","rejected"])) {
      const context = await session();
      const signup = await registerSchool(context,"Phase4 "+tag+" "+name,email(name),fixturePassword);
      assert.equal(signup.status(),302,name+" signup");
      const login = await post(context,"/school-login/school-login.html",{Email:email(name),Password:fixturePassword});
      assert.equal(login.status(),302,name+" login");
      const row = sql(`
        SELECT CONCAT(m.SchoolId,':',r.Id)
        FROM dbo.SchoolMemberships m JOIN dbo.AspNetUsers u ON u.Id=m.UserId
        JOIN dbo.SchoolRegistrationReviews r ON r.SchoolId=m.SchoolId AND r.RequestedById=u.Id
        WHERE u.Email=N'${email(name)}' AND m.Status='Pending' AND r.Status='Pending';
      `);
      const [id,review] = row.split(":");
      assert.match(id,/^[0-9a-f-]{36}$/i);
      assert.match(review,/^[0-9a-f-]{36}$/i);
      await denied(context,"/schools/"+id+"/access");
      schools.push({context,id,review});
    }

    const path = (school,action) => reviewList+"/"+school.review+"/"+action;
    const decide = (school,action,reason) => post(admin,path(school,action),{reason},reviewList);
    if (classesSections || studentEnrollment || teaching || teacherLinks || timetables) {
      console.log("Isolated fixture tag "+tag);
      for (const school of schools) {
        assert.equal((await verifySchool(admin,school.review)).status(),302);
        assert.equal((await decide(school,"approve")).status(),302);
      }
      await prepareClassYears(...schools);
      if (timetables) await verifyTimetables(...schools, session);
      else if (teacherLinks) await verifyTeacherLinks(...schools, session);
      else if (teaching) await verifyTeaching(...schools, session);
      else if (studentEnrollment) await verifyStudentEnrollment(...schools, session);
      else await verifyClassesSections(...schools);
      return;
    }
    assert.equal((await admin.post(path(schools[0],"approve"),{form:{reason:"Synthetic test"},maxRedirects:0})).status(),400);
    assert.equal((await decide(schools[0],"approve")).status(),409,"approval needs verification");
    assert.equal((await decide(schools[2],"reject","   ")).status(),400);
    for (const school of schools.slice(0,2)) assert.equal((await verifySchool(admin,school.review)).status(),302);
    assert.equal((await decide(schools[0],"approve","Synthetic approval A")).status(),302);
    assert.equal((await decide(schools[0],"approve","Duplicate approval")).status(),409);
    assert.equal((await decide(schools[0],"reject","Conflicting rejection")).status(),409);
    assert.equal((await decide(schools[1],"approve","Synthetic approval B")).status(),302);
    assert.equal((await decide(schools[2],"reject","Synthetic rejection")).status(),302);
    assert.equal((await decide(schools[2],"approve","Conflicting approval")).status(),409);

    for (const [index, school] of schools.entries()) {
      const status = index === 2 ? "Rejected" : "Approved";
      const membership = index === 2 ? "Removed" : "Active";
      const reason = index === 2 ? "r.Reason=N'Synthetic rejection'" : "r.Reason IS NULL"; // only a rejection needs a reason
      assert.equal(sql(`
        SELECT COUNT(*) FROM dbo.SchoolRegistrationReviews r
        JOIN dbo.Schools s ON s.Id=r.SchoolId
        JOIN dbo.SchoolMemberships m ON m.SchoolId=s.Id AND m.UserId=r.RequestedById AND m.MembershipRole='Manager'
        JOIN dbo.AspNetUsers u ON u.Id=r.DecidedById
        WHERE r.Id='${school.review}' AND r.Status='${status}' AND s.Status='${status}'
          AND m.Status='${membership}' AND ${reason} AND r.DecidedAt IS NOT NULL
          AND u.NormalizedUserName=UPPER('${adminEmail}')
          AND ${index === 2 ? "m.JoinedAt IS NULL" : "m.JoinedAt=r.DecidedAt"};
      `),"1");
    }

    const [a,b,rejected] = schools;
    const management = id => "/school-management/school-management.html?schoolId="+id;
    for (const [owner,other] of [[a,b],[b,a]]) {
      assert.equal((await owner.context.get("/schools/"+owner.id+"/access")).status(),204);
      assert.equal((await owner.context.get(management(owner.id))).status(),200);
      await denied(owner.context,"/schools/"+other.id+"/access");
      await denied(owner.context,management(other.id));
      await denied(owner.context,management(randomUUID()));
      const write = await post(owner.context,"/schools/"+other.id+"/academic-years/save",
        {Name:"Forbidden cross-school write",StartDate:"2026-09-01",EndDate:"2027-06-01"},"/account");
      assert.equal(write.status(),302);
      assert.match(write.headers().location,/\/access-denied/i);
    }
    await denied(rejected.context,management(rejected.id));
    await denied(rejected.context,"/schools/"+rejected.id+"/access");
    if (academicYears) await verifyAcademicYears(a, b);
    console.log("PASS: Admin login, antiforgery, reason validation, two approvals, rejection, stale/conflicting decisions, decision persistence, own access, cross-school reads/writes and forged IDs denied. Fixture tag "+tag);
  } finally {
    for (const context of contexts) await context.dispose();
  }
}

async function verifyAcademicYears(a, b) {
  const root = school => "/schools/" + school.id + "/academic-years";
  const save = (school, fields) => post(school.context, root(school)+"/save", fields, root(school));
  const activate = (school, row, confirmed) =>
    post(school.context, root(school)+"/"+row.id+"/activate", {version:row.version, confirmed}, root(school));
  function read(school, name) {
    const result = sql(`
      SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2),':',Status,':',CONVERT(char(10),StartDate,23),':',CONVERT(char(10),EndDate,23))
      FROM dbo.AcademicYears WHERE SchoolId='${school.id}' AND Name=N'${name}';
    `);
    const [id, version, status, start, end] = result.split(":");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    return {id, version, status, start, end};
  }
  const first = {Name:"First",StartDate:"2026-09-01",EndDate:"2027-06-01"};
  const second = {Name:"Second",StartDate:"2027-09-01",EndDate:"2028-06-01"};
  assert.equal((await save(a,{...first,EndDate:first.StartDate})).status(),400);
  assert.equal((await save(a,{...first,StartDate:"not-a-date"})).status(),400);
  assert.equal((await save(a,{...first,Status:"Active"})).status(),302);
  assert.equal((await save(b,first)).status(),302);
  const original = read(a,"First");
  assert.equal(original.status,"Upcoming");
  assert.equal(read(b,"First").status,"Upcoming");
  assert.equal((await save(a,{...second,Name:" first "})).status(),409);
  assert.equal((await save(a,{...first,Name:"Overlap"})).status(),409);
  const update = {...first,Name:"Edited",Id:original.id,Version:original.version,EndDate:"2027-06-05"};
  assert.equal((await save(a,update)).status(),302);
  assert.equal((await save(a,update)).status(),409);
  let edited = read(a,"Edited");
  assert.equal(edited.end,"2027-06-05");
  assert.equal((await activate(a,edited,false)).status(),409);
  assert.equal((await activate(a,edited,true)).status(),302);
  edited = read(a,"Edited");
  assert.equal(edited.status,"Active");
  const activeEdit = {...update,Version:edited.version,EndDate:"2027-06-10"};
  assert.equal((await save(a,activeEdit)).status(),409);
  assert.equal((await save(a,{...activeEdit,Name:"Renamed active",Confirmed:true})).status(),409);
  assert.equal((await save(a,{...activeEdit,Confirmed:true})).status(),302);
  assert.equal(read(a,"Edited").end,"2027-06-10");
  assert.equal((await save(a,second)).status(),302);
  const candidate = read(a,"Second");
  const attempts = await Promise.all([activate(a,candidate,true),activate(a,candidate,true)]);
  assert.deepEqual(attempts.map(response=>response.status()).sort(),[302,409]);
  const archived = read(a,"Edited");
  assert.equal(archived.status,"Archived");
  assert.equal(read(a,"Second").status,"Active");
  assert.equal((await save(a,{...activeEdit,Version:archived.version,Confirmed:true})).status(),409);
  assert.equal((await activate(a,archived,true)).status(),409);
  assert.equal((await save(b,{...first,Id:archived.id,Version:archived.version})).status(),404);
  assert.equal(read(b,"First").status,"Upcoming");
  assert.equal(sql("SELECT COUNT(*) FROM dbo.AcademicYears WHERE SchoolId='"+a.id+"' AND Status='Active';"),"1");
  assert.equal(sql("SELECT COUNT(*) FROM dbo.AcademicYears WHERE SchoolId='"+a.id+"' AND Status='Archived' AND ActivatedAt IS NOT NULL AND ArchivedAt IS NOT NULL;"),"1");
  await denied(a.context,root(b));
  await denied(b.context,root(a));
  const page = await a.context.get(root(a));
  assert.equal(page.status(),200);
  const html = await page.text();
  assert.match(html,/dir="rtl"/);
  assert.match(html,/Edited/);
  assert.match(html,/Second/);
  assert.equal((await a.context.post(root(a)+"/save",{form:first,maxRedirects:0})).status(),400);
  console.log("PASS: Academic Years create/read/update, date and overlap validation, confirmation, concurrent activation, archive immutability, tenant isolation and antiforgery.");
}

async function prepareClassYears(a, b) {
  const root = school => "/schools/"+school.id+"/academic-years";
  const create = (school, name, start, end) =>
    post(school.context,root(school)+"/save",{Name:name,StartDate:start,EndDate:end},root(school));
  assert.equal((await create(a,"Edited","2026-09-01","2027-06-01")).status(),302);
  assert.equal((await create(a,"Second","2027-09-01","2028-06-01")).status(),302);
  assert.equal((await create(b,"First","2026-09-01","2027-06-01")).status(),302);
  for (const name of ["Edited","Second"]) {
    const row = sql("SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2)) FROM dbo.AcademicYears WHERE SchoolId='"+a.id+"' AND Name=N'"+name+"';");
    const [id,version] = row.split(":");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    assert.match(version,/^[0-9a-f]{16}$/i);
    assert.equal((await post(a.context,root(a)+"/"+id+"/activate",{version,confirmed:true},root(a))).status(),302);
  }
}

async function verifyClassesSections(a, b) {
  const year = (school, name) => {
    const id = sql("SELECT Id FROM dbo.AcademicYears WHERE SchoolId='"+school.id+"' AND Name=N'"+name+"';");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    return id;
  };
  const root = (school, yearId) => "/schools/"+school.id+"/academic-years/"+yearId+"/sections";
  const active = year(a,"Second");
  const archived = year(a,"Edited");
  const foreignYear = year(b,"First");
  const aRoot = root(a,active);
  const bRoot = root(b,foreignYear);
  const send = (school, page, action, fields) => post(school.context,page+action,fields,page);
  const row = (table, school, name, yearId = null) => {
    const where = "SchoolId='"+school.id+"' AND Name=N'"+name+"'" +
      (yearId ? " AND AcademicYearId='"+yearId+"'" : "");
    const result = sql("SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2),':',Status) FROM dbo."+table+" WHERE "+where+";");
    const [id,version,status] = result.split(":");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    assert.match(version,/^[0-9a-f]{16}$/i);
    return {id,version,status};
  };
  assert.equal((await send(a,aRoot,"/grades/save",{name:"Registry Alpha"})).status(),302);
  assert.equal((await send(a,aRoot,"/grades/save",{name:" registry alpha "})).status(),409);
  const grade = row("Grades",a,"Registry Alpha");
  assert.equal((await send(a,aRoot,"/grades/save",{...grade,name:"Registry Updated"})).status(),302);
  assert.equal((await send(a,aRoot,"/grades/save",{...grade,name:"Stale grade"})).status(),409);
  const updatedGrade = row("Grades",a,"Registry Updated");

  const batch = {gradeId:updatedGrade.id,codes:"A,B,C",confirmed:true};
  assert.equal((await send(a,aRoot,"/create",{...batch,confirmed:false})).status(),400);
  assert.equal((await send(a,aRoot,"/create",batch)).status(),302);
  assert.equal((await send(a,aRoot,"/create",batch)).status(),409);
  assert.equal((await send(b,bRoot,"/create",batch)).status(),404);
  assert.equal((await send(b,bRoot,"/create",{gradeLevel:9,codes:"A",confirmed:true})).status(),302);

  const section = row("Sections",a,"A",active);
  const edit = name => send(a,aRoot,"/"+section.id+"/maintain",{version:section.version,name});
  assert.equal((await edit("ب")).status(),409);
  const concurrent = await Promise.all([edit("Renamed Alpha"),edit("Renamed Beta")]);
  assert.deepEqual(concurrent.map(response=>response.status()).sort(),[302,409]);
  const renamed = concurrent[0].status() === 302 ? "Renamed Alpha" : "Renamed Beta";
  const currentSection = row("Sections",a,renamed,active);
  assert.equal(currentSection.id,section.id);
  assert.equal((await edit("Stale section")).status(),409);

  // The page lists every section and filters them in the browser with the shared filter (data-o-filter); the server no longer reads ?search=.
  const found = await a.context.get(aRoot);
  assert.equal(found.status(),200);
  const foundHtml = await found.text();
  assert.match(foundHtml,new RegExp(renamed));
  assert.match(foundHtml,/data-o-filter="#grade-list"/);
  {
    const filterBrowser = await chromium.launch({channel:"msedge"});
    try {
      const filterContext = await filterBrowser.newContext({ignoreHTTPSErrors:true,storageState:await a.context.storageState()});
      const filterPage = await filterContext.newPage();
      await filterPage.goto(baseURL+aRoot);
      const chip = filterPage.locator('[data-o-filter-child]',{hasText:renamed}).first();
      await chip.waitFor({state:"visible"});
      await filterPage.fill("#grade-search","NoMatchingSection");
      assert.ok(await chip.isHidden(),"the filter hides sections that do not match");
      assert.ok(await filterPage.locator("[data-o-filter-empty]").isVisible(),"the no-match message appears");
      await filterPage.fill("#grade-search",renamed);
      assert.ok(await chip.isVisible(),"the filter shows the section that matches");
      assert.ok(await filterPage.locator("[data-o-filter-empty]").isHidden(),"the no-match message disappears");
      await filterContext.close();
    } finally { await filterBrowser.close(); }
  }
  const order = await (await a.context.get(aRoot)).text();
  const ids = ["A","B","C"].map(name=>row("Sections",a,name==="A"?renamed:name,active).id);
  // The redesigned page lists the sections of each grade by name (not newest first), so the expectation is the name order inside each grade.
  const all = sql("SELECT Id FROM dbo.Sections WHERE AcademicYearId='"+active+"';").split(/\r?\n/);
  assert.deepEqual([...all].sort(),[...ids].sort());
  const perGrade = sql("SELECT CONVERT(varchar(36),GradeId)+'|'+CONVERT(varchar(36),Id) FROM dbo.Sections WHERE AcademicYearId='"+active+"' ORDER BY GradeId, NormalizedName COLLATE Latin1_General_100_BIN2;")
    .split(/\r?\n/).map(line=>line.split("|"));
  const lower = order.toLowerCase();
  for (const grade of new Set(perGrade.map(([gradeId])=>gradeId)))
    perGrade.filter(([gradeId])=>gradeId===grade).map(([,sectionId])=>lower.indexOf(sectionId.toLowerCase()))
      .reduce((previous,position)=>{ assert.ok(previous<position,"sections are listed by name inside their grade"); return position; },-1);

  const deleteGrade = "/grades/"+updatedGrade.id+"/delete";
  assert.equal((await send(a,aRoot,deleteGrade,{version:updatedGrade.version,confirmed:true})).status(),409);
  assert.equal((await send(a,aRoot,"/"+section.id+"/delete",{version:section.version,confirmed:true})).status(),409);
  const removable = row("Sections",a,"B",active);
  assert.equal((await send(a,aRoot,"/"+removable.id+"/delete",{version:removable.version,confirmed:true})).status(),302);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Sections WHERE Id='"+removable.id+"';"),"0");
  const archive = row("Sections",a,"C",active);
  assert.equal((await send(a,aRoot,"/"+archive.id+"/maintain",{version:archive.version,archive:true,confirmed:true})).status(),302);
  assert.equal(row("Sections",a,"C",active).status,"Archived");
  assert.equal((await send(a,aRoot,"/grades/save",{name:"Disposable grade"})).status(),302);
  const disposable = row("Grades",a,"Disposable grade");
  assert.equal((await send(a,aRoot,"/grades/"+disposable.id+"/delete",{version:disposable.version,confirmed:true})).status(),302);

  const years = "/schools/"+a.id+"/academic-years";
  assert.equal((await post(a.context,years+"/save",{Name:"Future",StartDate:"2028-09-01",EndDate:"2029-06-01"},years)).status(),302);
  const future = root(a,year(a,"Future"));
  assert.equal((await send(a,future,"/create",{...batch,codes:"A"})).status(),302);
  assert.equal((await send(a,aRoot,"/grades/save",{...updatedGrade,name:"Blocked shared rename"})).status(),409);
  assert.equal((await send(a,future,"/"+section.id+"/maintain",{version:currentSection.version,name:"Wrong year"})).status(),404);

  const archivedRoot = root(a,archived);
  const archivedPage = await a.context.get(archivedRoot);
  assert.equal(archivedPage.status(),200);
  assert.doesNotMatch(await archivedPage.text(),/method="post"[^>]*action="[^"]*sections|action="[^"]*sections[^"]*"[^>]*method="post"/);
  assert.equal((await post(a.context,archivedRoot+"/grades/save",{name:"Archived change"},aRoot)).status(),409);
  assert.equal((await post(a.context,archivedRoot+"/create",batch,aRoot)).status(),409);
  await denied(b.context,aRoot);
  const forbidden = await post(b.context,aRoot+"/grades/save",{name:"Cross school"},"/account");
  assert.equal(forbidden.status(),302);
  assert.match(forbidden.headers().location,/\/access-denied/i);
  assert.equal((await a.context.post(aRoot+"/grades/save",{form:{name:"No token"},maxRedirects:0})).status(),400);

  console.log("PASS: Authenticated Classes & Sections HTTP and persistence assertions. Starting Edge layout checks.");
  const browser = await chromium.launch({channel:"msedge"});
  try {
    for (const width of [1440,768,390]) for (const theme of ["light","dark"]) {
      const context = await browser.newContext({ignoreHTTPSErrors:true,storageState:await a.context.storageState(),viewport:{width,height:900}});
      try {
        await context.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
        const page = await context.newPage();
        const errors = [];
        page.on("pageerror",error=>errors.push(error.message));
        page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
        assert.equal((await page.goto(baseURL+aRoot)).status(),200);
        assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
        assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
        assert.equal(await page.locator("h1").count(),1);
        assert.deepEqual(errors,[]);
      } finally { await context.close(); }
    }
  } finally { await browser.close(); }
  console.log("PASS: Classes & Sections creation, grouped filtering, name order inside each grade, rename, concurrent/stale writes, deletion guards, archive, year/tenant isolation, antiforgery, RTL and six theme/viewport loads.");
}

async function verifyStudentEnrollment(a, b, session) {
  const years = school => "/schools/"+school.id+"/academic-years";
  const findYear = (school,name) => sql("SELECT Id FROM dbo.AcademicYears WHERE SchoolId='"+school.id+"' AND Name=N'"+name+"';");
  const active=findYear(a,"Second"), archived=findYear(a,"Edited"), foreign=findYear(b,"First");
  const classes=(school,year)=>years(school)+"/"+year+"/sections";
  const roster=(school,year)=>years(school)+"/"+year+"/roster";
  const root=roster(a,active);
  async function createSections(school,year,codes) {
    const path=classes(school,year);
    assert.equal((await post(school.context,path+"/create",{gradeLevel:7,codes,confirmed:true},path)).status(),302);
  }
  const placement=(school,year,name)=>{
    const [GradeId,SectionId]=sql("SELECT CONCAT(GradeId,':',Id) FROM dbo.Sections WHERE SchoolId='"+school.id+"' AND AcademicYearId='"+year+"' AND Name=N'"+name+"';").split(":");
    assert.match(GradeId,/^[0-9a-f-]{36}$/i);
    assert.match(SectionId,/^[0-9a-f-]{36}$/i);
    return {GradeId,SectionId};
  };
  await createSections(a,active,"A,B");
  await createSections(b,foreign,"A");
  const first=placement(a,active,"A"), second=placement(a,active,"B");
  const fields={...first,Name:"Phase7 "+tag,Email:email("enrolled"),Confirmed:true};
  const issue=(input)=>post(a.context,root+"/issue",input,root);
  assert.equal((await issue({...fields,GradeId:placement(b,foreign,"A").GradeId})).status(),400);
  assert.equal((await issue({...fields,SectionId:placement(b,foreign,"A").SectionId})).status(),400);
  assert.equal((await a.context.post(root+"/issue",{form:fields,maxRedirects:0})).status(),400);
  const concurrent=await Promise.all([issue(fields),issue(fields)]);
  assert.deepEqual(concurrent.map(r=>r.status()).sort(),[200,409]);
  const issued=concurrent.find(r=>r.status()===200);
  assert.match(issued.headers()["cache-control"],/no-store/i);
  const temporary=(await issued.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
  assert.ok(Boolean(temporary && temporary.length>=16),"Secure temporary password was not displayed");
  assert.equal((await issue(fields)).status(),409);
  assert.equal((await a.context.get(root+"/issue",{maxRedirects:0})).status(),405);
  assert.ok(!(await (await a.context.get(root)).text()).includes(temporary),"Roster exposed the password");
  const [enrollment,member,version]=sql(`
    SELECT CONCAT(e.Id,':',e.SchoolStudentId,':',CONVERT(varchar(16),CONVERT(binary(8),e.Version),2))
    FROM dbo.StudentEnrollments e JOIN dbo.Students s ON s.Id=e.StudentId
    JOIN dbo.AspNetUsers u ON u.Id=s.UserId JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
    JOIN dbo.AspNetRoles role ON role.Id=ur.RoleId JOIN dbo.UserProfiles p ON p.UserId=u.Id
    WHERE u.Email=N'${fields.Email}' AND u.MustChangePassword=1 AND role.Name='Student'
      AND e.SchoolId='${a.id}' AND e.AcademicYearId='${active}';
  `).split(":");
  assert.match(enrollment,/^[0-9a-f-]{36}$/i);
  const student=await session();
  const login=await post(student,"/login",{Email:fields.Email,Password:temporary});
  assert.equal(login.status(),302);
  assert.match(login.headers().location,/change-password/);
  const locked=await student.get("/account",{maxRedirects:0});
  assert.match(locked.headers().location,/change-password/);
  const replacement="Aa1!"+randomUUID();
  assert.equal((await post(student,"/account/change-password",{CurrentPassword:temporary,NewPassword:replacement,ConfirmPassword:replacement})).status(),302);
  assert.equal((await student.get("/account",{maxRedirects:0})).status(),200);
  assert.equal(sql("SELECT CONVERT(int,MustChangePassword) FROM dbo.AspNetUsers WHERE Email=N'"+fields.Email+"';"),"0");
  const secondLogin=await session();
  assert.equal((await post(secondLogin,"/login",{Email:fields.Email,Password:temporary})).status(),200);
  assert.equal((await post(secondLogin,"/login",{Email:fields.Email,Password:replacement})).status(),302);

  const sectionPage=classes(a,active);
  const initialCounts=await (await a.context.get(sectionPage)).text();
  assert.match(initialCounts,/الطلبة: 1/);
  assert.match(initialCounts,/الطلبة: 0/);
  const sectionVersion=sql("SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.Sections WHERE Id='"+first.SectionId+"';");
  assert.equal((await post(a.context,sectionPage+"/"+first.SectionId+"/delete",{version:sectionVersion,confirmed:true},sectionPage)).status(),409);
  assert.equal((await post(a.context,sectionPage+"/"+first.SectionId+"/maintain",{version:sectionVersion,archive:true,confirmed:true},sectionPage)).status(),409);
  const save=(input)=>post(a.context,root+"/save",input,root);
  assert.equal((await save({...first,SchoolStudentId:member,Confirmed:true})).status(),409);
  const move={...second,EnrollmentId:enrollment,Version:version,Reason:"Synthetic placement move",Confirmed:true};
  const attempts=await Promise.all([save(move),save(move)]);
  assert.deepEqual(attempts.map(r=>r.status()).sort(),[302,409]);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.EnrollmentPlacements WHERE EnrollmentId='"+enrollment+"';"),"2");
  assert.equal(sql("SELECT COUNT(*) FROM dbo.EnrollmentPlacements p JOIN dbo.EnrollmentPlacements old ON p.PreviousPlacementId=old.Id WHERE p.EnrollmentId='"+enrollment+"' AND p.SectionId='"+second.SectionId+"' AND old.EffectiveTo=p.EffectiveFrom AND p.EffectiveTo IS NULL;"),"1");
  const filtered=await a.context.get(root+"?status=Enrolled&sectionId="+second.SectionId+"&search="+encodeURIComponent(fields.Name));
  assert.match(await filtered.text(),new RegExp(fields.Name));
  assert.doesNotMatch(await (await a.context.get(root+"?page=2")).text(),new RegExp(fields.Name));
  await denied(b.context,root);
  const cross=await post(b.context,root+"/issue",fields,roster(b,foreign));
  assert.equal(cross.status(),302);
  assert.match(cross.headers().location,/access-denied/);
  const archivedRoot=roster(a,archived);
  assert.equal((await post(a.context,archivedRoot+"/issue",fields,root)).status(),409);
  assert.equal((await post(a.context,archivedRoot+"/save",move,root)).status(),409);
  assert.ok(!(await (await a.context.get(archivedRoot)).text()).includes("/roster/issue"));

  assert.equal((await post(a.context,years(a)+"/save",{Name:"Future",StartDate:"2028-09-01",EndDate:"2029-06-01"},years(a))).status(),302);
  const future=findYear(a,"Future");
  await createSections(a,future,"A");
  const futureRoot=roster(a,future);
  assert.equal((await post(a.context,futureRoot+"/save",{...placement(a,future,"A"),SchoolStudentId:member,Confirmed:true},futureRoot)).status(),302);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.StudentEnrollments WHERE SchoolStudentId='"+member+"';"),"2");
  const details=await a.context.get(root+"/"+enrollment);
  assert.equal(details.status(),200);
  assert.match(await details.text(),/Future/);
  assert.match(await details.text(),/Second/);
  assert.equal((await a.context.get(futureRoot+"/"+enrollment,{maxRedirects:0})).status(),404);
  console.log("PASS: Enrollment, one-time password, first-login change, history, counts, stale/concurrent writes, deletion and school/year isolation.");

  const browser=await chromium.launch({channel:"msedge"});
  try {
    for(const width of [1440,768,390]) for(const theme of ["light","dark"]){
      const context=await browser.newContext({ignoreHTTPSErrors:true,storageState:await a.context.storageState(),viewport:{width,height:900}});
      try{
        await context.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
        const page=await context.newPage();
        const errors=[];
        page.on("pageerror",error=>errors.push(error.message));
        page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
        assert.equal((await page.goto(baseURL+root)).status(),200);
        assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
        assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
        assert.deepEqual(errors,[]);
      }finally{await context.close();}
    }
  }finally{await browser.close();}
  console.log("PASS: Students roster RTL, Light/Dark, desktop/tablet/mobile and local asset checks.");
}

async function verifyTeaching(a,b,session) {
  const schoolPath=school=>"/schools/"+school.id;
  const year=(school,name)=>sql("SELECT Id FROM dbo.AcademicYears WHERE SchoolId='"+school.id+"' AND Name=N'"+name+"';");
  const annual=(school,id)=>schoolPath(school)+"/academic-years/"+id;
  const active=year(a,"Second"), archived=year(a,"Edited"), foreign=year(b,"First");
  const root=annual(a,active)+"/teachers";
  const oldRoot=annual(a,archived)+"/teachers";
  const catalogId=sql("SELECT Id FROM dbo.SubjectCatalog WHERE NormalizedCode='PHYSICS';");
  for(const [school,id] of [[a,active],[b,foreign]]){
    const sections=annual(school,id)+"/sections";
    assert.equal((await post(school.context,sections+"/create",{gradeLevel:8,codes:"A,B",confirmed:true},sections)).status(),302);
    const subjects=schoolPath(school)+"/subjects";
    assert.equal((await post(school.context,subjects+"/adopt",{catalogIds:catalogId},subjects)).status(),302);
  }
  const teacherData={Name:"Teaching "+tag+" primary",Email:email("teacher"),Confirmed:true};
  const issue=(fields)=>post(a.context,root+"/issue",fields,root);
  assert.equal((await a.context.post(root+"/issue",{form:teacherData,maxRedirects:0})).status(),400);
  const responses=await Promise.all([issue(teacherData),issue(teacherData)]);
  assert.deepEqual(responses.map(r=>r.status()).sort(),[200,409]);
  const result=responses.find(r=>r.status()===200);
  assert.match(result.headers()["cache-control"],/no-store/i);
  const temporary=(await result.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
  assert.ok(Boolean(temporary && temporary.length>=16),"Teacher password not issued");
  assert.equal((await a.context.get(root+"/issue",{maxRedirects:0})).status(),405);
  assert.ok((await (await a.context.get(root)).text()).includes("بانتظار أول دخول"), "Pending First Login status missing");
  assert.equal((await issue({...teacherData,Name:"Attempted existing-account link"})).status(),409);
  assert.equal((await post(a.context,oldRoot+"/issue",{...teacherData,Email:email("archived")},root)).status(),409);
  const otherData={Name:"Teaching "+tag+" other",Email:email("teacher-other"),Confirmed:true};
  assert.equal((await issue(otherData)).status(),200);
  function teacherRow(address) {
    const [id,version]=sql(`
      SELECT CONCAT(r.Id,':',CONVERT(varchar(16),CONVERT(binary(8),r.Version),2))
      FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id=r.TeacherId
      JOIN dbo.AspNetUsers u ON u.Id=t.UserId JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id
      JOIN dbo.AspNetRoles role ON role.Id=ur.RoleId AND role.Name='Teacher'
      JOIN dbo.UserProfiles p ON p.UserId=u.Id
      WHERE u.Email=N'${address}' AND r.SchoolId='${a.id}' AND u.ProvisionedSchoolId=r.SchoolId;
    `).split(":");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    assert.match(version,/^[0-9a-f]{16}$/i);
    return {id,version};
  }
  const mainTeacher=teacherRow(teacherData.Email), otherTeacher=teacherRow(otherData.Email);
  const detail=root+"/"+mainTeacher.id;
  const teacher=await session();
  const login=await post(teacher,"/login",{Email:teacherData.Email,Password:temporary});
  assert.match(login.headers().location,/change-password/);
  assert.match((await teacher.get("/account",{maxRedirects:0})).headers().location,/change-password/);
  const replacement="Aa1!"+randomUUID();
  assert.equal((await post(teacher,"/account/change-password",{CurrentPassword:temporary,NewPassword:replacement,ConfirmPassword:replacement})).status(),302);
  assert.ok(!(await (await a.context.get(detail)).text()).includes(temporary),"Teacher details exposed temporary password");
  assert.equal(sql("SELECT CONVERT(int,MustChangePassword) FROM dbo.AspNetUsers WHERE Email=N'"+teacherData.Email+"';"),"0");
  await denied(teacher,root);
  await denied(b.context,detail);

  const selection=(school,id,name)=>{
    const [GradeId,SectionId,SubjectId]=sql(`
      SELECT CONCAT(s.GradeId,':',s.Id,':',subject.Id)
      FROM dbo.Sections s JOIN dbo.SchoolSubjects subject ON subject.SchoolId=s.SchoolId
      WHERE s.SchoolId='${school.id}' AND s.AcademicYearId='${id}' AND s.Name='${name}' AND subject.CatalogSubjectId='${catalogId}';
    `).split(":");
    return {GradeId,SectionId,SubjectId,Confirmed:true};
  };
  const first=selection(a,active,"A"), second=selection(a,active,"B");
  const save=(path,fields)=>post(a.context,path+"/assignments",fields,path);
  assert.equal((await save(detail,selection(b,foreign,"A"))).status(),400);
  assert.equal((await save(detail,first)).status(),302);
  assert.equal((await save(root+"/"+otherTeacher.id,first)).status(),409);
  const remove=(row)=>post(a.context,root+"/"+row.id+"/remove",{version:row.version,confirmed:true},root);
  assert.equal((await remove(mainTeacher)).status(),409);
  const [id,version]=sql("SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2)) FROM dbo.TeachingAssignments WHERE SchoolTeacherId='"+mainTeacher.id+"';").split(":");
  assert.match(id,/^[0-9a-f-]{36}$/i);
  const replace={...second,AssignmentId:id,Version:version,Reason:"Synthetic replacement"};
  const race=await Promise.all([save(detail,replace),save(detail,replace)]);
  assert.deepEqual(race.map(r=>r.status()).sort(),[302,409]);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.TeachingAssignmentHistory WHERE ReplacesAssignmentId='"+id+"' AND Reason=N'Synthetic replacement';"),"1");
  assert.equal(sql("SELECT Status FROM dbo.TeachingAssignments WHERE Id='"+id+"';"),"Retired");
  assert.equal((await post(a.context,oldRoot+"/"+mainTeacher.id+"/assignments",first,detail)).status(),409);
  assert.equal((await remove(otherTeacher)).status(),302);
  assert.equal((await remove(otherTeacher)).status(),409);
  assert.equal(sql("SELECT Status FROM dbo.SchoolTeachers WHERE Id='"+otherTeacher.id+"';"),"Inactive");
  const filtered=await a.context.get(root+"?search="+encodeURIComponent(teacherData.Name));
  assert.equal(filtered.status(),200);
  assert.doesNotMatch(await filtered.text(),new RegExp(otherData.Name));
  console.log("PASS: Teacher issuance, first-login change, school roster search/removal, subject adoption, scoped assignments, concurrent replacement, history and access guards.");

  const browser=await chromium.launch({channel:"msedge"});
  try {
    for(const width of [1440,768,390]) for(const theme of ["light","dark"]){
      const context=await browser.newContext({ignoreHTTPSErrors:true,storageState:await a.context.storageState(),viewport:{width,height:900}});
      try{
        await context.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
        const page=await context.newPage();
        const errors=[];
        page.on("pageerror",error=>errors.push(error.message));
        page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
        for(const path of [root,detail]){
          assert.equal((await page.goto(baseURL+path)).status(),200);
          assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
          assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
        }
        assert.deepEqual(errors,[]);
      }finally{await context.close();}
    }
  }finally{await browser.close();}
  console.log("PASS: Teachers and assignments RTL, Light/Dark, desktop/tablet/mobile and local assets.");
}

async function verifyTeacherLinks(a,b,session) {
  const year=school=>sql("SELECT Id FROM dbo.AcademicYears WHERE SchoolId='"+school.id+"' AND Name=N'"+(school===a?"Second":"First")+"';");
  const root=school=>"/schools/"+school.id+"/academic-years/"+year(school)+"/teachers/invitations";
  const inbox="/account/teacher-invitations";
  const catalogId=sql("SELECT Id FROM dbo.SubjectCatalog WHERE NormalizedCode='PHYSICS';");
  const recipients=[];
  for(const name of ["recipient","stranger","archived"]){
    const context=await session();
    const address=email(name);
    assert.equal((await post(context,"/register",{Role:"Teacher",Name:"Link test "+name,Email:address,
      Password:fixturePassword,ConfirmPassword:fixturePassword,Phone:"079 123 4567",SubjectId:catalogId})).status(),302);
    assert.equal((await post(context,"/login",{Email:address,Password:fixturePassword})).status(),302);
    const [userId,teacherId]=sql("SELECT CONCAT(u.Id,':',t.Id) FROM dbo.AspNetUsers u JOIN dbo.Teachers t ON t.UserId=u.Id WHERE u.Email=N'"+address+"';").split(":");
    assert.match(userId,/^[0-9a-f-]{36}$/i);
    recipients.push({context,address,userId,teacherId});
  }
  const [recipient,stranger,archiveTeacher]=recipients;
  const passwordHash=sql("SELECT PasswordHash FROM dbo.AspNetUsers WHERE Id='"+recipient.userId+"';");
  const invite=(school,address,source=root(school))=>post(school.context,root(school),{Email:address,Confirmed:true},source);
  const pending=(school,target)=>{
    const [id,version]=sql("SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2)) FROM dbo.TeacherLinkInvitations WHERE SchoolId='"+school.id+"' AND TargetUserId='"+target.userId+"' AND Status='Pending';").split(":");
    assert.match(id,/^[0-9a-f-]{36}$/i);
    assert.match(version,/^[0-9a-f]{16}$/i);
    return {id,version};
  };
  const respond=(target,request,decision)=>post(target.context,inbox+"/"+request.id+"/decide",{version:request.version,decision},"/account");
  const cancel=(school,request)=>post(school.context,root(school)+"/"+request.id+"/cancel",{version:request.version},root(school));
  assert.equal((await a.context.post(root(a),{form:{Email:recipient.address,Confirmed:true},maxRedirects:0})).status(),400);
  const invited=await Promise.all([invite(a,recipient.address),invite(a,recipient.address)]);
  assert.deepEqual(invited.map(r=>r.status()).sort(),[302,409]);
  assert.equal((await invite(a,"Link test "+tag+" recipient")).status(),400);
  let request=pending(a,recipient);
  const original=request;
  assert.equal(sql("SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE SchoolId='"+a.id+"' AND TeacherId='"+recipient.teacherId+"';"),"0");
  assert.equal((await respond(stranger,request,"approve")).status(),404);
  const forgedCancel=await post(b.context,root(a)+"/"+request.id+"/cancel",{version:request.version},root(b));
  assert.equal(forgedCancel.status(),302);
  assert.match(forgedCancel.headers().location,/access-denied/);
  assert.equal((await respond(recipient,request,"decline")).status(),302);
  assert.equal((await respond(recipient,request,"approve")).status(),409);
  assert.equal((await invite(a,recipient.address)).status(),302);
  request=pending(a,recipient);
  assert.equal((await cancel(a,request)).status(),302);
  assert.equal((await cancel(a,request)).status(),409);
  assert.equal((await invite(a,recipient.address)).status(),302);
  request=pending(a,recipient);
  assert.notEqual(request.id,original.id);
  assert.equal((await recipient.context.post(inbox+"/"+request.id+"/decide",{form:{version:request.version,decision:"approve"},maxRedirects:0})).status(),400);
  const race=await Promise.all([respond(recipient,request,"approve"),respond(recipient,request,"approve")]);
  assert.deepEqual(race.map(r=>r.status()).sort(),[302,409]);
  assert.equal((await cancel(a,request)).status(),409);
  assert.equal((await invite(a,recipient.address)).status(),409);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE SchoolId='"+a.id+"' AND TeacherId='"+recipient.teacherId+"' AND Status='Active';"),"1");
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Teachers WHERE UserId='"+recipient.userId+"';"),"1");
  assert.ok(sql("SELECT PasswordHash FROM dbo.AspNetUsers WHERE Id='"+recipient.userId+"';")===passwordHash,"Linking changed the teacher password");
  assert.equal(sql("SELECT COUNT(*) FROM dbo.TeacherLinkInvitations WHERE Id='"+request.id+"' AND Status='Approved' AND DecidedById=TargetUserId AND DecidedAt IS NOT NULL;"),"1");
  assert.equal((await invite(b,recipient.address)).status(),302);
  const bRequest=pending(b,recipient);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE SchoolId='"+b.id+"' AND TeacherId='"+recipient.teacherId+"';"),"0");
  assert.equal((await cancel(b,bRequest)).status(),302);
  await denied(recipient.context,root(a));
  await denied(b.context,root(a));
  const archivedYear=sql("SELECT Id FROM dbo.AcademicYears WHERE SchoolId='"+a.id+"' AND Name=N'Edited';");
  const archivedRoot="/schools/"+a.id+"/academic-years/"+archivedYear+"/teachers/invitations";
  assert.equal((await post(a.context,archivedRoot,{Email:archiveTeacher.address,Confirmed:true},root(a))).status(),409);
  assert.equal((await invite(a,archiveTeacher.address)).status(),302);
  const archivedRequest=pending(a,archiveTeacher);
  const years="/schools/"+a.id+"/academic-years";
  assert.equal((await post(a.context,years+"/save",{Name:"Future",StartDate:"2028-09-01",EndDate:"2029-06-01"},years)).status(),302);
  const [newYear,version]=sql("SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2)) FROM dbo.AcademicYears WHERE SchoolId='"+a.id+"' AND Name=N'Future';").split(":");
  assert.equal((await post(a.context,years+"/"+newYear+"/activate",{version,confirmed:true},years)).status(),302);
  assert.equal((await respond(archiveTeacher,archivedRequest,"approve")).status(),409);
  assert.equal((await cancel(a,archivedRequest)).status(),302);
  console.log("PASS: Invitation target identity, recipient consent, decline/cancel/retry, duplicate/concurrent/stale decisions, school isolation, archival and antiforgery.");
  const browser=await chromium.launch({channel:"msedge"});
  try{
    for(const width of [1440,768,390])for(const theme of ["light","dark"]){
      for(const [owner,path] of [[a,root(a)],[recipient,inbox]]){
        const context=await browser.newContext({ignoreHTTPSErrors:true,storageState:await owner.context.storageState(),viewport:{width,height:900}});
        try{
          await context.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
          const page=await context.newPage();const errors=[];
          page.on("pageerror",error=>errors.push(error.message));
          page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
          assert.equal((await page.goto(baseURL+path)).status(),200);
          assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
          assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
          assert.deepEqual(errors,[]);
        }finally{await context.close();}
      }
    }
  }finally{await browser.close();}
  console.log("PASS: Manager and teacher invitation pages RTL, Light/Dark, desktop/tablet/mobile and local assets.");
}

main().catch(error => {
  console.log("FAIL: "+error.message);
  const location = error.stack?.split("\n").find(line => line.includes("school-review-phase4.cjs"));
  if (location) console.log(location.trim());
  process.exitCode = 1;
});

async function verifyTimetables(a, b, session) {
  const year = (school, name) => sql(`SELECT Id FROM dbo.AcademicYears WHERE SchoolId='${school.id}' AND Name=N'${name}';`);
  const active = year(a, "Second"), archived = year(a, "Edited"), upcoming = year(b, "First");
  const annual = (school, id) => `/schools/${school.id}/academic-years/${id}`;
  const section = (school, id, name) => sql(`SELECT Id FROM dbo.Sections WHERE SchoolId='${school.id}' AND AcademicYearId='${id}' AND Name='${name}';`);
  const catalogId = sql("SELECT Id FROM dbo.SubjectCatalog WHERE NormalizedCode='PHYSICS';");
  for (const [school, id] of [[a, active], [b, upcoming]]) {
    const classes = annual(school, id) + "/sections";
    assert.equal((await post(school.context, classes + "/create", {gradeLevel:8,codes:"A,B",confirmed:true}, classes)).status(),302);
    const subjects = `/schools/${school.id}/subjects`;
    assert.equal((await post(school.context, subjects + "/adopt", {catalogIds:catalogId}, subjects)).status(),302);
  }
  const first = section(a, active, "A"), second = section(a, active, "B"), future = section(b, upcoming, "A");
  const teacherPath = annual(a, active) + "/teachers";
  const teacherEmail = email("timetable-teacher");
  const issued = await post(a.context, teacherPath + "/issue", {Name:"Timetable teacher " + tag, Email:teacherEmail, Confirmed:true}, teacherPath);
  assert.equal(issued.status(),200);
  const temporary = (await issued.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
  assert.ok(temporary);
  const teacher = await session();
  const teacherLogin = await post(teacher, "/login", {Email:teacherEmail,Password:temporary});
  assert.match(teacherLogin.headers().location,/change-password/);
  const password = "Aa1!" + randomUUID();
  assert.equal((await post(teacher,"/account/change-password",{CurrentPassword:temporary,NewPassword:password,ConfirmPassword:password})).status(),302);

  const teacherId = sql(`SELECT r.Id FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id=r.TeacherId
    JOIN dbo.AspNetUsers u ON u.Id=t.UserId WHERE r.SchoolId='${a.id}' AND u.Email=N'${teacherEmail}';`);
  const detail = teacherPath + "/" + teacherId;
  const subjectId = sql(`SELECT Id FROM dbo.SchoolSubjects WHERE SchoolId='${a.id}' AND CatalogSubjectId='${catalogId}';`);
  for (const sectionId of [first,second]) {
    const gradeId = sql(`SELECT GradeId FROM dbo.Sections WHERE Id='${sectionId}';`);
    assert.equal((await post(a.context, detail+"/assignments", {GradeId:gradeId,SectionId:sectionId,SubjectId:subjectId,Confirmed:true}, detail)).status(),302);
  }
  const assignment = sectionId => sql(`SELECT Id FROM dbo.TeachingAssignments WHERE SectionId='${sectionId}' AND Status='Active';`);
  const assignmentA = assignment(first), assignmentB = assignment(second);
  if (schoolChannels) {
    await verifySchoolChannels(a,b,session,teacher,{active,upcoming,first,second,teacherPath,detail,subjectId,assignmentA,assignmentB});
    return;
  }
  const path = (school, id) => annual(school,id) + "/timetables";
  const activePath = path(a,active), upcomingPath = path(b,upcoming), archivedPath = path(a,archived);
  const pagePath = (root,sectionId) => root + "?sectionId=" + sectionId;
  const slots = (index, id) => Object.fromEntries(Array.from({length:35},(_,slot)=>[`Slots[${slot}]`,slot===index?id:""]));
  const write = (school,root,sectionId,fields) => post(school.context, root+"/"+sectionId, fields, pagePath(root,sectionId));
  const revision = (sectionId, published = 0) => sql(`SELECT Id FROM dbo.TimetableRevisions WHERE SectionId='${sectionId}' AND Published=${published} AND [Current]=1;`);
  const firstWrite = {Operation:"save",...slots(0,assignmentA)};
  const members = publishedTimetables
    ? await preparePublishedMembers(a,b,session,teacher,await session(),active,archived,upcoming,first,future)
    : null;
  assert.equal((await a.context.post(activePath+"/"+first,{form:firstWrite,maxRedirects:0})).status(),400);
  const anonymous = await session();
  assert.match((await anonymous.get(activePath,{maxRedirects:0})).headers().location,/\/login/i);
  await denied(teacher,activePath);
  await denied(b.context,activePath);
  const crossPost = await post(b.context,activePath+"/"+first,firstWrite,pagePath(upcomingPath,future));
  assert.match(crossPost.headers().location,/access-denied/i);
  assert.equal((await a.context.get(pagePath(activePath,future))).status(),404);
  assert.equal((await post(a.context, activePath+"/"+future, firstWrite, pagePath(activePath,first))).status(),404);
  assert.equal((await write(a,activePath,first,{Operation:"save",...slots(0,assignmentB)})).status(),400);
  assert.equal((await write(a,activePath,first,firstWrite)).status(),302);
  await members?.pages(null);
  const draft = revision(first);
  assert.ok(draft);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.TimetableCells WHERE RevisionId='${draft}';`),"1");
  assert.equal((await write(a,activePath,first,firstWrite)).status(),409);
  assert.equal((await write(a,activePath,second,{Operation:"save",...slots(0,assignmentB)})).status(),409);
  assert.equal((await write(a,activePath,second,{Operation:"copy",Confirmed:true,SourceId:draft})).status(),409);
  assert.equal((await write(a,activePath,first,{Operation:"publish",DraftId:draft})).status(),400);
  const publish = () => write(a,activePath,first,{Operation:"publish",DraftId:draft,Confirmed:true});
  assert.deepEqual((await Promise.all([publish(),publish()])).map(x=>x.status()).sort(),[302,409]);
  const published = revision(first,1);
  assert.ok(published);
  assert.equal((await write(a,activePath,first,{Operation:"save",DraftId:draft,...slots(1,assignmentA)})).status(),302);
  assert.equal(revision(first,1),published);
  await members?.pages(1);
  assert.equal(sql(`SELECT PeriodNumber FROM dbo.PublishedTimetableOccupancy WHERE SectionId='${first}';`),"1");
  assert.equal((await write(a,activePath,second,{Operation:"save",...slots(0,assignmentB)})).status(),409);
  const newDraft = revision(first);
  assert.equal((await write(a,activePath,first,{Operation:"publish",DraftId:newDraft,PublicationId:published,Confirmed:true})).status(),302);
  assert.equal(sql(`SELECT PeriodNumber FROM dbo.PublishedTimetableOccupancy WHERE SectionId='${first}';`),"2");
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.TimetableRevisions WHERE SectionId='${first}' AND Published=1;`),"2");
  assert.equal((await write(a,activePath,first,{Operation:"save",DraftId:newDraft,...slots(-1)})).status(),302);
  assert.equal((await write(a,activePath,second,{Operation:"copy",Confirmed:true,SourceId:revision(first)})).status(),302);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.TimetableCells WHERE RevisionId='${revision(second)}';`),"0");
  assert.equal((await write(b,upcomingPath,future,{Operation:"save",...slots(-1)})).status(),302);
  assert.equal((await write(b,upcomingPath,future,{Operation:"publish",DraftId:revision(future),Confirmed:true})).status(),400);

  if (members) {
    const differentAddress = email("other-timetable-teacher");
    assert.equal((await post(a.context,teacherPath+"/issue",{Name:"Unrelated fixture teacher",Email:differentAddress,Confirmed:true},teacherPath)).status(),200);
    const other = sql(`SELECT r.Id FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id=r.TeacherId
      JOIN dbo.AspNetUsers u ON u.Id=t.UserId WHERE r.SchoolId='${a.id}' AND u.Email=N'${differentAddress}';`);
    const otherCatalog = sql("SELECT TOP (1) Id FROM dbo.SubjectCatalog WHERE IsActive=1 AND NormalizedCode<>'PHYSICS' ORDER BY Id;");
    const subjects = "/schools/"+a.id+"/subjects";
    assert.equal((await post(a.context,subjects+"/adopt",{catalogIds:otherCatalog},subjects)).status(),302);
    const otherSubject = sql(`SELECT Id FROM dbo.SchoolSubjects WHERE SchoolId='${a.id}' AND CatalogSubjectId='${otherCatalog}';`);
    const grade = sql(`SELECT GradeId FROM dbo.Sections WHERE Id='${second}';`);
    const otherDetail = teacherPath+"/"+other;
    assert.equal((await post(a.context,otherDetail+"/assignments",{GradeId:grade,SectionId:second,SubjectId:otherSubject,Confirmed:true},otherDetail)).status(),302);
    const otherAssignment = sql(`SELECT Id FROM dbo.TeachingAssignments WHERE SectionId='${second}' AND SchoolTeacherId='${other}';`);
    assert.equal((await write(a,activePath,second,{Operation:"save",DraftId:revision(second),...slots(3,otherAssignment)})).status(),302);
    assert.equal((await write(a,activePath,second,{Operation:"publish",DraftId:revision(second),Confirmed:true})).status(),302);
    await members.pages(2);
  }
  await members?.edge();
  const yearRoot = "/schools/" + a.id + "/academic-years";

  // Archive a different year via the existing fixture, then attempt to use its URL with an Active-year section.
  assert.equal((await a.context.get(archivedPath)).status(),200);
  assert.equal((await post(a.context,archivedPath+"/"+first,firstWrite,pagePath(activePath,first))).status(),404);
  console.log("PASS: draft save/edit, empty slots, stale drafts, copy, assignment and tenant validation, conflict checks, publication confirmation, concurrent publication, history, Upcoming, authorization and antiforgery.");

  if (!members) {
    const browser = await chromium.launch({channel:"msedge"});
    try {
      for (const width of [1440,768,390]) for (const theme of ["light","dark"]) {
        const context = await browser.newContext({ignoreHTTPSErrors:true,storageState:await a.context.storageState(),viewport:{width,height:900}});
        try {
          await context.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
          const page = await context.newPage();
          const errors = [];
          page.on("pageerror",error=>errors.push(error.message));
          page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
          assert.equal((await page.goto(baseURL+pagePath(activePath,first))).status(),200);
          assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
          assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
          assert.equal(await page.locator("#draft-grid tbody tr").count(),7);
          assert.equal(await page.locator("#draft-grid thead th:visible").count(),width===390?2:6);
          assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
          if (width===390) {
            await page.locator("#draft-grid [data-mobile-day]").selectOption("1");
            assert.equal(await page.locator("#draft-grid [data-slot='7']").isVisible(),true);
            await page.locator("#draft-grid [data-mobile-day]").selectOption("0");
          }
          await page.locator("#draft-grid [data-slot='0']").press("Enter");
          await page.locator("#period-assignment").selectOption({index:1});
          await page.locator("#period-dialog button[value='apply']").click();
          await page.locator("#period-dialog").waitFor({state:"hidden"});
          await page.locator("#draft-grid [data-slot='0']").press("Enter");
          await page.locator("#swap-period").selectOption("2");
          await page.locator("#period-dialog button[value='apply']").click();
          await page.locator("#period-dialog").waitFor({state:"hidden"});
          assert.equal(await page.locator("#draft-form input[name='Slots[2]']").inputValue(),assignmentA.toLowerCase());
          if (width===1440) {
            await page.locator("#draft-grid [data-slot='2']").dragTo(page.locator("#draft-grid [data-slot='3']"));
            assert.equal(await page.locator("#swap-period").inputValue(),"3");
            await page.locator("#period-dialog button[value='apply']").click();
            await page.locator("#period-dialog").waitFor({state:"hidden"});
          }
          await page.locator("#preview-draft").click();
          const previewSlot = width===1440?3:2;
          assert.match(await page.locator(`#preview-grid [data-slot='${previewSlot}'] small`).textContent(),/Timetable teacher/);
          assert.deepEqual(errors,[]);
        } finally { await context.close(); }
      }
    } finally { await browser.close(); }
  }
  assert.equal((await post(a.context,yearRoot+"/save",{Name:"Next",StartDate:"2028-09-01",EndDate:"2029-06-01"},yearRoot)).status(),302);
  const next = year(a,"Next");
  const nextVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.AcademicYears WHERE Id='${next}';`);
  assert.equal((await post(a.context,yearRoot+"/"+next+"/activate",{version:nextVersion,confirmed:true},yearRoot)).status(),302);
  assert.equal((await a.context.get(pagePath(activePath,first))).status(),200);
  assert.equal((await post(a.context,activePath+"/"+first,firstWrite,yearRoot)).status(),409);
  await members?.archivedAccess();
  if (members) console.log("PASS: Teacher and Student published timetables, draft invisibility, publication updates, empty periods, role and context isolation, forged section rejection, archived rules, and Edge dashboard navigation/RTL/Light/Dark at 1440, 768 and 390 px.");
  if (!members) console.log("PASS: Archived timetable read-only. Edge RTL in Light and Dark at 1440, 768 and 390 px, day picker, keyboard editing and swap, drag-and-drop, preview, overflow and local request checks.");
}


async function preparePublishedMembers(a,b,session,teacher,anonymous,active,archived,upcoming,first,foreignSection) {
  const teacherPath = "/teacher-dashboard/timetable";
  const studentPath = "/student-dashboard/timetable";
  const roster = `/schools/${a.id}/academic-years/${active}/roster`;
  const grade = sql(`SELECT GradeId FROM dbo.Sections WHERE Id='${first}';`);
  const address = email("timetable-student");
  const issued = await post(a.context,roster+"/issue",{Name:"Timetable student "+tag,Email:address,GradeId:grade,SectionId:first,Confirmed:true},roster);
  assert.equal(issued.status(),200);
  const temporary = (await issued.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
  assert.ok(temporary);
  const student = await session();
  const login = await post(student,"/login",{Email:address,Password:temporary});
  assert.match(login.headers().location,/change-password/);
  const newPassword = "Aa1!" + randomUUID();
  assert.equal((await post(student,"/account/change-password",{CurrentPassword:temporary,NewPassword:newPassword,ConfirmPassword:newPassword})).status(),302);
  await denied(student,teacherPath);
  await denied(teacher,studentPath);
  for (const [context,path] of [[teacher,teacherPath],[student,studentPath]]) {
    await denied(a.context,path);
    assert.match((await anonymous.get(path,{maxRedirects:0})).headers().location,/\/login/i);
    assert.equal((await context.get(path+"?schoolId="+b.id+"&yearId="+upcoming)).status(),404);
    assert.equal((await context.get(path+"?schoolId="+b.id+"&yearId="+active)).status(),404);
    assert.equal((await context.get(path+"?schoolId="+a.id+"&yearId="+archived)).status(),404);
    assert.equal((await context.get(path+"?sectionId="+foreignSection)).status(),400);
    assert.equal((await context.post(path,{maxRedirects:0})).status(),405);
  }
  const contexts = [[teacher,teacherPath],[student,studentPath]];
  const pages = async expectedPeriod => {
    for (const [context,path] of contexts) {
      const response = await context.get(path+"?schoolId="+a.id+"&yearId="+active);
      assert.equal(response.status(),200);
      assert.match(response.headers()["cache-control"],/no-store/i);
      const html = await response.text();
      assert.doesNotMatch(html,/Unrelated fixture teacher/);
      if (expectedPeriod === null) {
        assert.doesNotMatch((html.match(/<main[\s\S]*<\/main>/)||[html])[0],/Timetable teacher|data-period="/);
      } else {
        const cell = html.match(/data-grid-day="0" data-period="(\d+)">\s*<div class="sp-cell">\s*<strong>[^<]+<\/strong><small>Timetable teacher /);
        assert.equal(cell?.[1],String(expectedPeriod));
        assert.equal((html.match(/class="sp-cell sp-empty"/g) || []).length,34);
        assert.doesNotMatch(html,/publish-form|draft-form|period-dialog/);
      }
    }
  };
  const edge = async () => {
    const browser = await chromium.launch({channel:"msedge"});
    try {
      for (const [context,path] of contexts) for (const width of [1440,768,390]) for (const theme of ["light","dark"]) {
        const profile = await browser.newContext({ignoreHTTPSErrors:true,storageState:await context.storageState(),viewport:{width,height:900}});
        try {
          await profile.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
          const page = await profile.newPage();
          const errors = [];
          page.on("pageerror",error=>errors.push(error.message));
          page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
          const dashboard = path.replace("/timetable",path.startsWith("/teacher")?"/teacher-dashboard.html":"/student-dashboard.html");
          assert.equal((await page.goto(baseURL+dashboard)).status(),200);
          // At 780px and narrower the shared shell keeps the sidebar in a drawer that the menu button opens.
          const drawer = width <= 780;
          if (drawer) await page.locator("#orbit-mobile-toggle").click();
          await page.locator(drawer ? `#orbit-rail a[href="${path}"]` : `a[href="${path}"]`).last().click();
          await page.waitForURL(baseURL+path);
          assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
          assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
          assert.equal(await page.locator(".sp-grid tbody tr").count(),7);
          assert.equal(await page.locator(".sp-grid thead th:visible").count(),width===390?2:6);
          assert.equal(await page.locator('[data-grid-day="0"][data-period="2"] small').first().textContent(),"Timetable teacher "+tag);
          assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
          if (width===390) {
            await page.locator("[data-mobile-day]").selectOption("1");
            assert.equal(await page.locator('[data-grid-day="1"][data-period="2"]').isVisible(),true);
          }
          assert.deepEqual(errors,[]);
        } finally { await profile.close(); }
      }
    } finally { await browser.close(); }
  };
  const archivedAccess = async () => {
    const scope = "?schoolId="+a.id+"&yearId="+active;
    const response = await teacher.get(teacherPath+scope);
    assert.equal(response.status(),200);
    assert.match(await response.text(),/Timetable teacher/);
    assert.equal((await student.get(studentPath+scope)).status(),404);
  };
  return {pages,edge,archivedAccess};
}


async function verifySchoolChannels(a,b,session,teacher,scope) {
  const {active,upcoming,first,second,teacherPath,detail,subjectId,assignmentA,assignmentB} = scope;
  const root = "/school-channels";
  const manager = root+"?schoolId="+a.id;
  const yearRoot = "/schools/"+a.id+"/academic-years";
  const roster = yearRoot+"/"+active+"/roster";
  const grade = sql(`SELECT GradeId FROM dbo.Sections WHERE Id='${first}';`);
  const studentEmail = email("channel-student");
  async function signInIssued(issued,address) {
    assert.equal(issued.status(),200);
    const temporary = (await issued.text()).match(/id="issued-password"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(temporary);
    const context = await session();
    assert.match((await post(context,"/login",{Email:address,Password:temporary})).headers().location,/change-password/);
    const password = "Aa1!"+randomUUID();
    assert.equal((await post(context,"/account/change-password",{CurrentPassword:temporary,NewPassword:password,ConfirmPassword:password})).status(),302);
    return context;
  }
  const student = await signInIssued(await post(a.context,roster+"/issue",{
    Name:"Channel student "+tag,Email:studentEmail,GradeId:grade,SectionId:first,Confirmed:true
  },roster),studentEmail);
  const foreignStudent = educationalAssignments ? await (async () => {
    const foreignRoster = "/schools/"+b.id+"/academic-years/"+upcoming+"/roster";
    const [foreignGrade,foreignSection] = sql(`SELECT CONCAT(GradeId,':',Id) FROM dbo.Sections
      WHERE SchoolId='${b.id}' AND AcademicYearId='${upcoming}' AND Name='A';`).split(":");
    const address = email("foreign-assignment-student");
    const response = await post(b.context,foreignRoster+"/issue",{Name:"Other school student "+tag,Email:address,
      GradeId:foreignGrade,SectionId:foreignSection,Confirmed:true},foreignRoster);
    return signInIssued(response,address);
  })() : null;
  const anonymous = await session();
  assert.match((await anonymous.get(root,{maxRedirects:0})).headers().location,/\/login/i);
  await denied(b.context,manager);
  assert.equal((await teacher.get(root)).status(),200);
  assert.equal((await student.get(root)).status(),200);
  const create = async (name,assignmentIds) => {
    const body = new URLSearchParams({Name:name,Description:"Verified synthetic school channel",
      __RequestVerificationToken:await token(teacher,root)});
    for (const id of assignmentIds) body.append("assignmentIds",id);
    return teacher.post(root+"/create",{data:body.toString(),headers:{"content-type":"application/x-www-form-urlencoded"},maxRedirects:0});
  };
  assert.equal((await teacher.post(root+"/create",{form:{Name:"Missing token",assignmentIds:assignmentA},maxRedirects:0})).status(),400);
  assert.equal((await create("Forged target",[randomUUID()])).status(),404);
  assert.equal((await create("Repeated target",[assignmentA,assignmentA])).status(),400);
  const race = await Promise.all([create("Shared channel "+tag,[assignmentA,assignmentB]),create("Shared channel "+tag,[assignmentB,assignmentA])]);
  assert.deepEqual(race.map(response=>response.status()).sort(),[302,409]);
  const shared = race.find(response=>response.status()===302).headers().location;
  const solo = (await create("Section A channel "+tag,[assignmentA])).headers().location;
  const other = (await create("Section B channel "+tag,[assignmentB])).headers().location;
  assert.match(shared,/^\/school-channels\/[a-f0-9-]+$/);
  assert.match(solo,/^\/school-channels\/[a-f0-9-]+$/);
  assert.match(other,/^\/school-channels\/[a-f0-9-]+$/);
  const id = shared.split("/").at(-1);
  const assignments = educationalAssignments ? await prepareEducationalAssignments(b,teacher,student,foreignStudent,anonymous,shared,solo,first,second) : null;
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelSections WHERE ChannelId='${id}';`),"2");
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelMemberships WHERE ChannelId='${id}';`),"0");
  for (const context of [teacher,student,a.context]) assert.equal((await context.get(shared)).status(),200);
  const listed = await (await student.get(root)).text();
  assert.ok(listed.includes(shared));
  assert.ok(listed.includes(solo));
  assert.ok(!listed.includes(other));
  assert.equal((await student.get(other)).status(),404);
  assert.equal((await b.context.get(shared)).status(),404);
  assert.doesNotMatch(await (await student.get(root+"?schoolId="+b.id+"&yearId="+upcoming)).text(),/Shared channel/);
  assert.doesNotMatch(await (await student.get(root+"?search=missing-channel")).text(),/Shared channel/);
  const version = () => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.Channels WHERE Id='${id}';`);
  const edit = {Operation:"edit",Version:version(),Name:"Updated channel "+tag,Description:"Updated fixture"};
  assert.equal((await teacher.post(shared+"/manage",{form:edit,maxRedirects:0})).status(),400);
  assert.match((await post(student,shared+"/manage",edit,"/student-dashboard/student-dashboard.html")).headers().location,/access-denied/);
  const edits = await Promise.all([post(teacher,shared+"/manage",edit,shared),post(teacher,shared+"/manage",edit,shared)]);
  assert.deepEqual(edits.map(response=>response.status()).sort(),[302,409]);
  assert.match(await (await student.get(shared)).text(),/Updated channel/);
  const [enrollment,enrollmentVersion] = sql(`SELECT CONCAT(e.Id,':',CONVERT(varchar(16),CONVERT(binary(8),e.Version),2))
    FROM dbo.StudentEnrollments e JOIN dbo.Students s ON s.Id=e.StudentId JOIN dbo.AspNetUsers u ON u.Id=s.UserId
    WHERE e.SchoolId='${a.id}' AND u.Email=N'${studentEmail}';`).split(":");
  assert.equal((await post(a.context,roster+"/save",{EnrollmentId:enrollment,Version:enrollmentVersion,
    GradeId:grade,SectionId:second,Reason:"Synthetic channel access move",Confirmed:true},roster)).status(),302);
  assert.equal((await student.get(solo)).status(),404);
  assert.equal((await student.get(other)).status(),200);
  assert.equal((await student.get(shared)).status(),200);

  await assignments?.afterPlacement();
  const newEmail = email("channel-replacement");
  const replacement = await signInIssued(await post(a.context,teacherPath+"/issue",{
    Name:"Replacement teacher "+tag,Email:newEmail,Confirmed:true
  },teacherPath),newEmail);
  const [newTeacher,newUser] = sql(`SELECT CONCAT(r.Id,':',u.Id) FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id=r.TeacherId
    JOIN dbo.AspNetUsers u ON u.Id=t.UserId WHERE r.SchoolId='${a.id}' AND u.Email=N'${newEmail}';`).split(":");
  const requestTransfer = () => post(a.context,shared+"/manage",
    {Operation:"transfer",Version:version(),NewOwnerId:newUser,Reason:"Synthetic teacher transfer",Confirmed:true},yearRoot);
  assert.equal((await replacement.get(shared)).status(),404);
  assert.equal((await requestTransfer()).status(),400);
  for (const [assignmentId,sectionId] of [[assignmentA,first],[assignmentB,second]]) {
    const assignmentVersion = sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.TeachingAssignments WHERE Id='${assignmentId}';`);
    assert.equal((await post(a.context,detail+"/assignments",{AssignmentId:assignmentId,Version:assignmentVersion,
      Retire:true,Reason:"Synthetic change of teacher",Confirmed:true},detail)).status(),302);
    const newDetail = teacherPath+"/"+newTeacher;
    assert.equal((await post(a.context,newDetail+"/assignments",{GradeId:grade,SectionId:sectionId,SubjectId:subjectId,Confirmed:true},newDetail)).status(),302);
    if (sectionId===first) assert.equal((await requestTransfer()).status(),400);
  }
  assert.equal((await teacher.get(shared)).status(),404);
  await assignments?.afterRevocation();
  assert.equal((await replacement.get(shared)).status(),404);
  assert.equal((await requestTransfer()).status(),302);
  assert.equal((await replacement.get(shared)).status(),200);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.ChannelOwnershipHistory WHERE ChannelId='${id}' AND ToUserId='${newUser}';`),"1");
  assert.match(await (await student.get(shared)).text(),/Replacement teacher/);
  await assignments?.edge(replacement);

  const browser = await chromium.launch({channel:"msedge"});
  try {
    for (const [context,path] of [[replacement,root],[student,root],[a.context,manager]]) {
      for (const width of [1440,768,390]) for (const theme of ["light","dark"]) {
        const profile = await browser.newContext({ignoreHTTPSErrors:true,storageState:await context.storageState(),viewport:{width,height:900}});
        try {
          await profile.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
          const page = await profile.newPage();
          const errors = [];
          page.on("pageerror", error=>errors.push(error.message));
          page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
          assert.equal((await page.goto(baseURL+path)).status(),200);
          await page.locator(`a[href="${shared}"]`).click();
          await page.waitForURL(baseURL+shared);
          assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
          assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
          assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
          assert.deepEqual(errors,[]);
        } finally { await profile.close(); }
      }
    }
  } finally { await browser.close(); }
  assert.equal((await post(a.context,yearRoot+"/save",{Name:"Next",StartDate:"2028-09-01",EndDate:"2029-06-01"},yearRoot)).status(),302);
  const [next,nextVersion] = sql(`SELECT CONCAT(Id,':',CONVERT(varchar(16),CONVERT(binary(8),Version),2))
    FROM dbo.AcademicYears WHERE SchoolId='${a.id}' AND Name=N'Next';`).split(":");
  assert.equal((await post(a.context,yearRoot+"/"+next+"/activate",{version:nextVersion,confirmed:true},yearRoot)).status(),302);
  for (const context of [student,replacement,a.context]) {
    const page = await context.get(shared);
    assert.equal(page.status(),200);
    assert.doesNotMatch(await page.text(),/name="Operation"/);
  }
  assert.equal((await post(replacement,shared+"/manage",{...edit,Version:version()},"/account/change-password")).status(),409);
  assert.equal((await requestTransfer()).status(),409);
  await assignments?.archived(replacement);
  console.log("PASS: School channel creation, duplicate targets and concurrent creation, scoped listing, automatic shared/section access, placement changes, assignment revocation, audited owner transfer, stale edits, archived read-only, authorization and antiforgery.");
  console.log("PASS: Edge teacher/student/manager channel listing and detail in RTL, Light and Dark at 1440, 768 and 390 px, without overflow, page errors, or failed local requests.");
}


async function prepareEducationalAssignments(b,teacher,student,foreignStudent,anonymous,shared,solo,first,second) {
  const root = shared+"/assignments";
  const deadline = new Date(Date.now()+7*86400000).toISOString().slice(0,16);
  const write = async (path,fields,sections=[],source=path) => {
    const form = new URLSearchParams({...fields,__RequestVerificationToken:await token(teacher,source)});
    for (const sectionId of sections) form.append("SectionIds",sectionId);
    return teacher.post(path,{data:form.toString(),headers:{"content-type":"application/x-www-form-urlencoded"},maxRedirects:0});
  };
  const draft = title => ({Operation:"draft",Title:title,Instructions:"Read the instructions.\nShow your work.",Deadline:deadline});
  const version = path => sql(`SELECT CONVERT(varchar(16),CONVERT(binary(8),Version),2) FROM dbo.EducationalAssignments WHERE Id='${path.split("/").at(-1)}';`);
  const open = async (title,sections) => {
    const response = await write(root,draft(title),sections);
    assert.equal(response.status(),302);
    const path = response.headers().location;
    assert.match(path,/^\/school-channels\/[a-f0-9-]+\/assignments\/[a-f0-9-]+$/);
    return path;
  };
  const unpublished = await open("Unpublished exercise "+tag,[first]);
  const firstAssignment = await open("First section exercise "+tag,[first]);
  const secondAssignment = await open("Second section exercise "+tag,[second]);
  const closed = await open("Closed exercise "+tag,[first]);
  const tokenless = await teacher.post(firstAssignment,{form:{Operation:"publish",Version:version(firstAssignment)},maxRedirects:0});
  assert.equal(tokenless.status(),400);
  assert.match((await anonymous.get(firstAssignment,{maxRedirects:0})).headers().location,/\/login/i);
  await denied(b.context,firstAssignment);
  assert.equal((await foreignStudent.get(firstAssignment)).status(),404);
  assert.equal((await student.get(firstAssignment)).status(),404);
  assert.equal((await teacher.get(solo+"/assignments/"+firstAssignment.split("/").at(-1))).status(),404);
  assert.equal((await teacher.get(root+"/"+randomUUID())).status(),404);
  assert.equal((await write(root,draft("Repeated targets"),[first,first])).status(),400);
  assert.equal((await write(root,draft("Forged targets"),[randomUUID()])).status(),400);
  assert.equal((await write(solo+"/assignments",draft("Wrong channel target"),[second])).status(),400);
  assert.equal((await write(root,{...draft("Invalid deadline"),Deadline:"2026-02-30T12:00"},[first])).status(),400);
  const edit = {...draft("Edited first section exercise "+tag),Version:version(firstAssignment)};
  const edits = await Promise.all([write(firstAssignment,edit,[first]),write(firstAssignment,edit,[first])]);
  assert.deepEqual(edits.map(response=>response.status()).sort(),[302,409]);
  const publish = (path,stamp=version(path)) => write(path,{Operation:"publish",Version:stamp});
  assert.equal((await write(unpublished,{Operation:"close",Version:version(unpublished)})).status(),409);
  assert.equal((await publish(firstAssignment,edit.Version)).status(),409);
  assert.equal((await publish(firstAssignment)).status(),302);
  assert.equal((await foreignStudent.get(firstAssignment)).status(),404);
  assert.equal((await publish(secondAssignment)).status(),302);
  assert.equal((await publish(closed)).status(),302);
  assert.equal((await student.get(closed)).status(),200);
  assert.equal((await write(closed,{Operation:"close",Version:version(closed)})).status(),302);
  assert.equal((await student.get(closed)).status(),404);
  assert.equal((await write(closed,{Operation:"publish",Version:version(closed)},[],root)).status(),409);
  assert.equal((await write(firstAssignment,{...edit,Version:version(firstAssignment)},[first])).status(),409);
  assert.equal((await student.get(secondAssignment)).status(),404);
  assert.equal((await student.get(unpublished)).status(),404);
  const firstRead = await student.get(firstAssignment);
  assert.equal(firstRead.status(),200);
  assert.match(await firstRead.text(),/Read the instructions/);
  assert.match(await firstRead.text(),/<time datetime=/);
  const studentList = await (await student.get(root)).text();
  assert.ok(studentList.includes(firstAssignment));
  assert.ok(!studentList.includes(secondAssignment) && !studentList.includes(unpublished) && !studentList.includes(closed));
  const teacherList = await (await teacher.get(root)).text();
  assert.ok(teacherList.indexOf(closed)<teacherList.indexOf(secondAssignment));
  assert.match((await post(student,firstAssignment,{Operation:"close",Version:version(firstAssignment)},"/student-dashboard/student-dashboard.html")).headers().location,/access-denied/);
  assert.equal(sql(`SELECT COUNT(*) FROM dbo.EducationalAssignments a JOIN dbo.Channels c ON c.Id=a.ChannelId
    JOIN dbo.AssignmentSections s ON s.AssignmentId=a.Id AND s.ChannelId=c.Id
    WHERE a.Id='${firstAssignment.split("/").at(-1)}' AND a.SubjectId=c.SubjectId AND s.SectionId='${first}';`),"1");
  const afterPlacement = async () => {
    assert.equal((await student.get(firstAssignment)).status(),404);
    assert.equal((await student.get(secondAssignment)).status(),200);
  };
  const afterRevocation = async () => {
    assert.equal((await teacher.get(firstAssignment)).status(),404);
    assert.equal((await write(firstAssignment,{Operation:"close",Version:version(firstAssignment)}, [],"/account/change-password")).status(),404);
  };
  const edge = async replacement => {
    const browser = await chromium.launch({channel:"msedge"});
    try {
      for (const [context,detail] of [[replacement,unpublished],[student,secondAssignment]]) {
        for (const width of [1440,768,390]) for (const theme of ["light","dark"]) {
          const profile = await browser.newContext({ignoreHTTPSErrors:true,storageState:await context.storageState(),viewport:{width,height:900}});
          try {
            await profile.addInitScript(value=>localStorage.setItem("orbit.settings.appearance",JSON.stringify(value)),theme);
            const page = await profile.newPage();
            const errors = [];
            page.on("pageerror",error=>errors.push(error.message));
            page.on("response",response=>{if(response.url().startsWith(baseURL)&&response.status()>=400)errors.push(response.url());});
            assert.equal((await page.goto(baseURL+shared)).status(),200);
            await page.locator(`a[href="${root}"]`).press("Enter");
            await page.waitForURL(baseURL+root);
            assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
            await page.locator(`a[href="${detail}"]`).press("Enter");
            await page.waitForURL(baseURL+detail);
            assert.equal(await page.locator("html").getAttribute("dir"),"rtl");
            assert.equal(await page.locator("body").getAttribute("data-theme"),theme);
            assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
            assert.equal(await page.locator("textarea[name='Instructions']").count(),context===replacement?1:0);
            assert.deepEqual(errors,[]);
          } finally { await profile.close(); }
        }
      }
    } finally { await browser.close(); }
  };
  const archived = async replacement => {
    for (const context of [replacement,student]) {
      const response = await context.get(secondAssignment);
      assert.equal(response.status(),200);
      assert.doesNotMatch(await response.text(),/name="Operation"/);
    }
    assert.equal((await post(replacement,secondAssignment,{Operation:"close",Version:version(secondAssignment)},"/account/change-password")).status(),409);
    console.log("PASS: Phase 11 draft/edit/publish/close, deadline and targeting, student visibility and placement changes, teacher revocation, archived read-only, forged IDs, concurrency, authorization and antiforgery.");
    console.log("PASS: Phase 11 Edge teacher and student lists/details, keyboard navigation, Arabic RTL, Light/Dark at 1440, 768 and 390 px; no overflow, page errors or failed local requests.");
  };
  return {afterPlacement,afterRevocation,edge,archived};
}

