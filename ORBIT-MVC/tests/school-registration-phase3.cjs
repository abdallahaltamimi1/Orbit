const assert = require("node:assert/strict");
const catalog = require('./isolated-catalog.cjs');
const { randomUUID } = require("node:crypto");
const { application, registerSchool } = require("./school-application-fixture.cjs");
const { execFileSync } = require("node:child_process");
const { request } = require(catalog.playwrightPath);
const root = process.env.ORBIT_REGISTRATION_TEST_URL || "https://localhost:5225";
const tag = randomUUID().slice(0, 8);
const nameTag = tag.replace(/[0-9]/g, digit => String.fromCharCode(97 + Number(digit)));
const email = role => "phase3-" + tag + "-" + role + "@example.test";
const password = "Aa1!" + randomUUID();
const verificationDatabase = "ORBIT_FinalVerification_20261202";
const verificationInstance = catalog.instance;
const sql = query => execFileSync("sqlcmd", ["-S",verificationInstance,"-E","-C","-I","-d",verificationDatabase,"-b","-W","-h","-1","-Q",
  `SET NOCOUNT ON; IF DB_NAME()<>N'${verificationDatabase}' THROW 51000,'Wrong database',1; `+query], { encoding:"utf8" }).trim();

async function form(context, path, fields) {
  const page = await context.get(path);
  assert.equal(page.status(), 200);
  const token = (await page.text()).match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)?.[1];
  assert.ok(token);
  return context.post(path, {form:{...fields,__RequestVerificationToken:token},maxRedirects:0});
}
async function main() {
  const subject = sql("SELECT Id FROM dbo.SubjectCatalog WHERE NormalizedCode=N'PHYSICS' AND IsActive=1;");
  assert.match(subject,/^[0-9a-f-]{36}$/i);
  const contexts = [];
  try {
    for (const role of ["Student","Teacher","School","School2"]) {
      const ctx = await request.newContext({baseURL:root,ignoreHTTPSErrors:true});
      contexts.push(ctx);
      const isSchool = role.startsWith("School");
      const fields = {Role:isSchool?"School":role,Name:"Phase "+nameTag+" "+role,Email:email(role),Password:password,ConfirmPassword:password};
      if (role==="Teacher") Object.assign(fields,{SubjectId:subject,Phone:"079 123 4567",Qualification:"Synthetic degree",ExperienceYears:"3",TeacherLocation:"Amman"});
      let response;
      if (role === "School2") {
        const page = await ctx.get("/register?role=school");
        assert.equal(page.status(), 200);
        const token = (await page.text()).match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)?.[1];
        assert.ok(token);
        response = await ctx.post("/register", { multipart: { ...application({ Name: fields.Name }), Role: "School", Email: email(role),
          Password: password, ConfirmPassword: password, __RequestVerificationToken: token }, maxRedirects: 0 });
      } else response = isSchool ? await registerSchool(ctx,fields.Name,email(role),password) : await form(ctx,"/register",fields);
      assert.equal(response.status(),302,role);
      const login = await form(ctx,isSchool?"/school-login/school-login.html":"/login",{Email:email(role),Password:password});
      assert.equal(login.status(),302,role+" login");
      assert.match(login.headers()["set-cookie"],/secure/i);
      assert.equal((await ctx.get("/account",{maxRedirects:0})).status(),200);
      console.log(role,"signup, sign-in, secure cookie, account route passed");
    }

    const [student,teacher,school,otherSchool] = contexts;
    const base = {Name:"Invalid test",Password:password,ConfirmPassword:password};
    const invalid = await form(student,"/register",{...base,Email:email("invalid"),Role:"Admin"});
    assert.equal(invalid.status(),200);
    assert.equal(sql("SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Email=N'"+email("invalid")+"';"),"0");
    const duplicate = await form(student,"/register",{...base,Email:email("Student"),Role:"Student"});
    assert.equal(duplicate.status(),200);
    assert.equal(sql("SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Email=N'"+email("Student")+"';"),"1");
    const invalidTeacher = await form(teacher,"/register",{...base,Email:email("invalid-teacher"),Role:"Teacher",SubjectId:randomUUID()});
    assert.equal(invalidTeacher.status(),200);
    assert.equal(sql("SELECT COUNT(*) FROM dbo.AspNetUsers WHERE Email=N'"+email("invalid-teacher")+"';"),"0");
    assert.equal((await student.post("/register",{form:base,maxRedirects:0})).status(),400);
    console.log("Duplicate email, invalid subject, forged Admin role and missing antiforgery rejected");

    const persisted = sql(`
      IF (SELECT COUNT(*) FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId=u.Id JOIN dbo.AspNetRoles r ON r.Id=ur.RoleId JOIN dbo.UserProfiles p ON p.UserId=u.Id WHERE u.Email LIKE N'phase3-${tag}-%' AND r.Name IN ('Student','Teacher','School'))<>4 THROW 51030,'Role/profile mismatch',1;
      IF NOT EXISTS(SELECT 1 FROM dbo.Students s JOIN dbo.AspNetUsers u ON u.Id=s.UserId WHERE u.Email=N'${email("Student")}') THROW 51031,'Student missing',1;
      IF NOT EXISTS(SELECT 1 FROM dbo.Teachers t JOIN dbo.AspNetUsers u ON u.Id=t.UserId JOIN dbo.UserProfiles p ON p.UserId=u.Id WHERE u.Email=N'${email("Teacher")}' AND t.PrimarySubjectId='${subject}' AND t.ExperienceYears=3 AND p.Contact='+962791234567') THROW 51032,'Teacher fields mismatch',1;
      IF (SELECT COUNT(*) FROM dbo.Schools s JOIN dbo.SchoolMemberships m ON m.SchoolId=s.Id JOIN dbo.AspNetUsers u ON u.Id=m.UserId JOIN dbo.SchoolRegistrationReviews r ON r.SchoolId=s.Id AND r.RequestedById=u.Id WHERE u.Email IN (N'${email("School")}',N'${email("School2")}') AND s.Id<>u.Id AND s.Status='Pending' AND m.Status='Pending' AND m.MembershipRole='Manager' AND r.Status='Pending' AND EXISTS (SELECT 1 FROM dbo.SchoolApplicationDocuments d WHERE d.SchoolId=s.Id AND d.Kind='Evidence'))<>2 THROW 51033,'School state or document mismatch',1;
      SELECT m.SchoolId FROM dbo.SchoolMemberships m JOIN dbo.AspNetUsers u ON u.Id=m.UserId WHERE u.Email IN (N'${email("School")}',N'${email("School2")}') ORDER BY u.Email;`);
    const ids = persisted.split(/\r?\n/).map(id=>id.trim());
    assert.equal(ids.length,2);
    assert.notEqual(ids[0],ids[1]);
    const denied = async (ctx,url) => {
      const result=await ctx.get(url,{maxRedirects:0});
      assert.equal(result.status(),302,url);
      assert.match(result.headers().location,/\/access-denied/i);
    };
    await denied(school,"/schools/"+ids[0]+"/access");
    await denied(school,"/schools/"+ids[1]+"/access");
    await denied(otherSchool,"/schools/"+ids[0]+"/access");
    await denied(student,"/schools/"+ids[0]+"/access");
    await denied(school,"/admin/school-reviews");
    await denied(school,"/school-management/school-management.html?schoolId="+randomUUID());
    const review = sql("SELECT r.Id FROM dbo.SchoolRegistrationReviews r WHERE r.SchoolId='"+ids[0]+"';");
    assert.match(review,/^[0-9a-f-]{36}$/i);
    const anonymous = await request.newContext({baseURL:root,ignoreHTTPSErrors:true});
    contexts.push(anonymous);
    for (const action of ["approve","reject"]) {
      const path = "/admin/school-reviews/"+review+"/"+action;
      const challenge = await anonymous.post(path,{form:{reason:"Synthetic test"},maxRedirects:0});
      assert.equal(challenge.status(),302);
      assert.match(challenge.headers().location,/\/login\?/i);
      const tokenPage = await school.get("/account");
      const token = (await tokenPage.text()).match(/name="__RequestVerificationToken"[^>]+value="([^"]+)"/)?.[1];
      assert.ok(token);
      const attempt = await school.post(path,{form:{reason:"Synthetic test",__RequestVerificationToken:token},maxRedirects:0});
      assert.equal(attempt.status(),302);
      assert.match(attempt.headers().location,/\/access-denied/i);
    }
    assert.equal(sql("SELECT Status FROM dbo.SchoolRegistrationReviews WHERE Id='"+review+"';"),"Pending");
    console.log("Anonymous and non-Admin approval and rejection, forged management ID, and unchanged review passed");
    console.log("Persisted roles, profiles, distinct school IDs, pending reviews, documents and access denials passed; fixture tag",tag);
  } finally {
    for(const ctx of contexts)await ctx.dispose();
  }
}
main().catch(error=>{console.error(error);process.exitCode=1;});
