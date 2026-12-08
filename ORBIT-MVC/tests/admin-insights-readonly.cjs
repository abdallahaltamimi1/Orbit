const assert=require('node:assert/strict');
const catalog = require('./isolated-catalog.cjs');
const {spawn,execFileSync}=require('node:child_process');
const {createServer}=require('node:net');
const {once}=require('node:events');
const {request,chromium}=require(catalog.playwrightPath);
const root=require('node:path').join(catalog.repository,'Orbit.Web');
const verificationDatabase='ORBIT_FinalVerification_20261202';
const verificationInstance=catalog.instance;
function sql(query){return execFileSync('sqlcmd',['-S',verificationInstance,'-d',verificationDatabase,'-E','-C','-b','-W','-h','-1','-Q',`SET NOCOUNT ON; IF DB_NAME()<>N'${verificationDatabase}' THROW 51000,'Wrong database',1; ${query}`],{encoding:'utf8'}).trim()}
async function main(){
 const server=createServer();server.listen(0,'127.0.0.1');await once(server,'listening');const baseURL='https://localhost:'+server.address().port;await new Promise(r=>server.close(r));
 const app=spawn('dotnet',['bin/Release/net10.0/Orbit.Web.dll'],{cwd:root,env:{...process.env,ASPNETCORE_ENVIRONMENT:'AreaMigrationTest',DOTNET_ENVIRONMENT:'AreaMigrationTest',Orbit__DevelopmentDatabase:undefined,Orbit__AreaMigrationTest__Database:verificationDatabase,Orbit__AreaMigrationTest__SqlInstance:verificationInstance,ASPNETCORE_URLS:baseURL,Orbit__SecurityMail__EnableSmtp:'false',Logging__LogLevel__Default:'Warning'},stdio:['ignore','pipe','pipe'],windowsHide:true});let logs='';for(const stream of [app.stdout,app.stderr])stream.on('data',b=>logs+=b);
 const paginationFixture='Insights pagination fixture '+Date.now();const contexts=[];const session=async()=>{const c=await request.newContext({baseURL,ignoreHTTPSErrors:true,maxRedirects:0});contexts.push(c);return c};
 try{
  const anonymous=await session();for(let i=0;i<120;i++){try{if((await anonymous.get('/login',{timeout:500})).status()===200)break}catch{}if(i===119||app.exitCode!==null)throw Error('HTTPS host failed '+logs);await new Promise(r=>setTimeout(r,250))}
  const paths=['/admin/insights/reports','/admin/insights/reports.csv','/admin/insights/audit','/admin/insights/health'];
  for(const path of paths)assert.notEqual((await anonymous.get(path)).status(),200,'anonymous denied '+path);
  console.log('PASS: anonymous HTTPS access denied on all Phase 4 routes');
  const email=process.env.ORBIT_INSIGHTS_ADMIN_EMAIL,password=process.env.ORBIT_INSIGHTS_ADMIN_PASSWORD;
  if(!email||!password){console.log('NOT TESTED: authenticated Admin checks (no login supplied)');return}
  // The pagination checks need three pages of schools (41 or more). The catalog must not depend on leftovers of earlier runs, so this script
  // adds its own synthetic schools (removed again at the end) until there are 45.
  sql(`INSERT dbo.Schools(Id,Name,NormalizedName,Type,Location,Contact,Status) SELECT TOP (CASE WHEN (SELECT COUNT(*) FROM dbo.Schools)>=45 THEN 0 ELSE 45-(SELECT COUNT(*) FROM dbo.Schools) END) NEWID(), CONCAT(N'${paginationFixture} ',n), CONCAT(N'${paginationFixture.toUpperCase()} ',n), N'Private', N'Amman', N'Test', N'Approved' FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT 1)) n FROM sys.all_objects a CROSS JOIN (SELECT TOP 1 1 x FROM sys.all_objects) b) numbers;`);
  const admin=await session();const login=await admin.get('/login'),token=(await login.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];assert.ok(token);
  assert.equal((await admin.post('/login',{form:{Email:email,Password:password,__RequestVerificationToken:token}})).status(),302,'Admin login');
  for(const path of [...paths.slice(0,1),...paths.slice(2),'/admin','/admin/schools','/admin/audit-logs']){
    const r=await admin.get(path);assert.equal(r.status(),200,path+' '+(await r.text()).slice(0,200));
  }
  const reports=await (await admin.get('/admin/insights/reports')).text();
  const schoolCount=Number(sql('SELECT COUNT(*) FROM dbo.Schools;'));
  const approved=Number(sql("SELECT COUNT(*) FROM dbo.Schools WHERE Status='Approved';"));
  assert.ok(reports.includes(`<span class="o-kpi-v">${schoolCount}</span>`),'school total');
  assert.ok(reports.includes(`<span class="o-kpi-v">${approved}</span>`),'approved schools');
  const schoolRows=Number(sql('SELECT COUNT(*) FROM dbo.Schools;'));
  const schoolDataRows=html=>[...(html.match(/<tbody>([\s\S]*?)<\/tbody>/)?.[1]??'').matchAll(/<tr>\s*<td>[\s\S]*?<\/tr>/g)].map(match=>match[0]);
  const firstPage=await (await admin.get('/admin/insights/reports?category=schools&page=1')).text();
  const secondPage=await admin.get('/admin/insights/reports?category=schools&page=2');assert.equal(secondPage.status(),200,'school pagination');
  const secondHtml=await secondPage.text(),firstRows=schoolDataRows(firstPage),secondRows=schoolDataRows(secondHtml);
  assert.equal(firstRows.length,Math.min(20,schoolRows),'school first page size');
  assert.equal(secondRows.length,Math.min(20,Math.max(0,schoolRows-20)),'school second page size');
  assert.ok(secondRows.every(row=>!firstRows.includes(row)),'school pages do not repeat data rows');
  assert.ok(secondHtml.includes('page=1')&&secondHtml.includes('page=3'),'school pagination links');
  const thirdHtml=await (await admin.get('/admin/insights/reports?category=schools&page=3')).text();
  assert.equal(schoolDataRows(thirdHtml).length,Math.min(20,Math.max(0,schoolRows-40)),'school final page size');
  const firstSchool=sql('SELECT TOP 1 CONVERT(varchar(36),Id) FROM dbo.Schools ORDER BY Name,Id;');
  const comparison=await (await admin.get('/admin/insights/reports?category=schools&schoolId='+firstSchool)).text();
  const shown=[...comparison.match(/<tbody>\s*<tr>(.*?)<\/tr>/s)?.[1].matchAll(/<td[^>]*>(.*?)<\/td>/gs)??[]].map(x=>x[1].replace(/<[^>]+>/g,''));
  const expected=sql(`SELECT CONCAT((SELECT COUNT(*) FROM dbo.SchoolStudents WHERE SchoolId='${firstSchool}' AND Status='Enrolled'),'|',(SELECT COUNT(*) FROM dbo.SchoolTeachers WHERE SchoolId='${firstSchool}' AND Status='Active'),'|',(SELECT COUNT(*) FROM dbo.Opportunities WHERE SchoolId='${firstSchool}'),'|',(SELECT COUNT(*) FROM dbo.Applications WHERE SchoolId='${firstSchool}' AND CreatedAt>=DATEADD(day,-29,CONVERT(date,SYSUTCDATETIME())) AND CreatedAt<DATEADD(day,1,CONVERT(date,SYSUTCDATETIME()))));`).split('|');
  assert.deepEqual(shown.slice(2),expected,'school comparison aggregates');
  const filter=await admin.get('/admin/insights/reports?category=moderation&from=2026-11-01&to=2026-11-24');assert.equal(filter.status(),200);
  assert.ok(!(await filter.text()).includes('مقارنة المدارس'),'category filter');
  const ranged=await (await admin.get('/admin/insights/reports?category=users&from=2026-01-01&to=2026-11-24')).text();
  const trendShown=[...ranged.matchAll(/<tr><td class="o-num">\d{4}-\d{2}-\d{2}<\/td><td class="o-num">(\d+)<\/td><\/tr>/g)].reduce((sum,x)=>sum+Number(x[1]),0);
  const trendActual=Number(sql("SELECT COUNT(*) FROM dbo.AspNetUsers WHERE CreatedAt>='2026-01-01' AND CreatedAt<'2026-11-25';"));
  assert.equal(trendShown,trendActual,'registration trend dates');
  for(const path of ['/admin/insights/reports?from=2020-01-01&to=2026-11-24','/admin/insights/reports?schoolId=bad','/admin/insights/reports.csv?category=bad','/admin/insights/audit?page=-1'])assert.equal((await admin.get(path)).status(),400,'invalid filters');
  const csv=await admin.get('/admin/insights/reports.csv?category=schools');assert.equal(csv.status(),200);
  const bytes=await csv.body();assert.deepEqual([...bytes.subarray(0,3)],[0xEF,0xBB,0xBF],'UTF-8 BOM');
  const content=bytes.toString('utf8');assert.ok(content.includes('schools_total')&&content.includes(`,${schoolCount},`),'CSV same total');
  assert.ok(!content.includes('TeacherName')&&!content.includes('PasswordHash'),'CSV privacy');
  await admin.get('/culture?culture=en&returnUrl=/');const audit=await admin.get('/admin/insights/audit?from=2026-01-01&to=2026-11-24&category=School&lang=en');assert.equal(audit.status(),200);const auditHtml=await audit.text();
  const schoolDecisions=Number(sql('SELECT COUNT(*) FROM dbo.SchoolRegistrationReviews WHERE DecidedAt>=\'2026-01-01\' AND DecidedAt<\'2026-11-25\' AND DecidedById IS NOT NULL;'));
  assert.ok(auditHtml.includes(`Results: ${schoolDecisions}`),`school audit count: expected ${schoolDecisions}`);
  if(schoolDecisions>20)assert.equal((await admin.get('/admin/insights/audit?from=2026-01-01&to=2026-11-24&category=School&page=2')).status(),200,'audit page 2');
  assert.equal((await admin.get('/admin/insights/audit?category=Moderation&action=Hide')).status(),200,'audit filters');
  const approvedAudits=Number(sql("SELECT COUNT(*) FROM dbo.SchoolRegistrationReviews WHERE Status='Approved' AND DecidedAt>=DATEADD(day,-29,CONVERT(date,SYSUTCDATETIME())) AND DecidedAt<DATEADD(day,1,CONVERT(date,SYSUTCDATETIME()));"));
  const approvedPage=await (await admin.get('/admin/insights/audit?category=School&action=Approved&lang=en')).text();assert.ok(approvedPage.includes(`Results: ${approvedAudits}`),'audit action filter');
  const noMatch=await (await admin.get('/admin/insights/audit?search=Phase4NoMatch&lang=en')).text();assert.ok(noMatch.includes('Results: 0'),'audit search');
  const health=await (await admin.get('/admin/insights/health')).text();assert.ok(health.includes('Healthy')&&!health.includes('connection string'),'live health');
  assert.ok((health.match(/>Healthy<\/span>/g)||[]).length>=1,'app health indicator');
  assert.ok(health.includes('Unhealthy')&&health.includes('Unknown'),
    'health endpoint intentionally reports non-development database as unrecognized');
  const browser=await chromium.launch({channel:'msedge',headless:true});try{for(const path of ['/admin/insights/reports','/admin/insights/audit','/admin/insights/health'])for(const lang of ['ar','en'])for(const theme of ['light','dark']){
    const ctx=await browser.newContext({baseURL,ignoreHTTPSErrors:true,viewport:{width:390,height:844},storageState:await admin.storageState()});try{const page=await ctx.newPage();await page.goto('/culture?culture='+lang+'&returnUrl='+path);await page.evaluate(t=>{localStorage.setItem('orbitTheme',t);window.dispatchEvent(new StorageEvent('storage',{key:'orbitTheme'}))},theme);
      assert.equal(await page.locator('html').getAttribute('dir'),lang==='ar'?'rtl':'ltr');assert.equal(await page.locator('body').getAttribute('data-theme'),theme);
      assert.ok(await page.locator('#orbit-mobile-toggle').isVisible());assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth+1),'mobile overflow');
    }finally{await ctx.close()}
  }}finally{await browser.close()}
  console.log('PASS: Admin analytics, filters, CSV, audit, health, privacy, mobile RTL/LTR light/dark, existing Admin pages');
 }finally{try{sql(`DELETE dbo.Schools WHERE Name LIKE N'Insights pagination fixture %';`)}catch(e){console.error('cleanup failed',e.message)}for(const c of contexts)await c.dispose();app.kill()}
}
main().catch(e=>{console.error(e.stack||e);process.exitCode=1});
