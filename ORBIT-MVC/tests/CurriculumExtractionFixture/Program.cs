using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

// Isolated fixture for the curriculum extraction and custom lesson pages.
// It recreates ONLY the dedicated Phase 5.2.7 LocalDB catalog, applies the real migration chain (including the new one), creates fictional
// accounts and a fictional school, and copies the REAL Grade 9 Physics textbook (curriculum chain, source, version and text chunks) out of
// ORBIT_Development with SELECT statements only. ORBIT_Development is never written to.
const string database = OrbitAuthentication.Phase527TeacherAiDatabaseName;
const string instance = @"(localdb)\ORBIT_Phase527_TeacherAi_20261205";
if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != "AreaMigrationTest" ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__Database") != database ||
    Environment.GetEnvironmentVariable("Orbit__AreaMigrationTest__SqlInstance") != instance ||
    Environment.GetEnvironmentVariable("Orbit__DevelopmentDatabase") is not null)
    throw new InvalidOperationException("This fixture requires its exact isolated LocalDB catalog.");
var password = Environment.GetEnvironmentVariable("ORBIT_UI_PASSWORD") ?? throw new InvalidOperationException("Missing fixture password.");
var output = Environment.GetEnvironmentVariable("ORBIT_UI_FIXTURE_OUT") ?? throw new InvalidOperationException("Missing output path.");
var copyReal = Environment.GetEnvironmentVariable("ORBIT_COPY_REAL_BOOK") == "1";

await using (var connection = new SqlConnection($"Server={instance};Database=master;Integrated Security=true;TrustServerCertificate=true"))
{
    await connection.OpenAsync();
    await using var command = connection.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE database_id > 4 AND name <> @own";
    command.Parameters.AddWithValue("@own", database);
    if ((int)(await command.ExecuteScalarAsync())! != 0) throw new InvalidOperationException("The isolated SQL instance contains an unexpected database.");
}

var builder = WebApplication.CreateBuilder(args);
builder.AddOrbitAuthentication();
await using var app = builder.Build();
await using var scope = app.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
if (db.Database.GetDbConnection().Database != database) throw new InvalidOperationException("Wrong catalog.");
await db.Database.EnsureDeletedAsync();
await db.Database.MigrateAsync();

var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
foreach (var role in new[] { "Teacher", "Admin", "School" }) Require(await roles.CreateAsync(new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = role }));
var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
async Task<Guid> AddUser(string name, string role)
{
    var account = new OrbitUser { Id = Guid.NewGuid(), UserName = $"{name}@example.test", Email = $"{name}@example.test", EmailConfirmed = true, DisplayName = name };
    Require(await users.CreateAsync(account, password));
    Require(await users.AddToRoleAsync(account, role));
    return account.Id;
}
var admin = await AddUser("cx-admin", "Admin");
var schoolTeacher = await AddUser("cx-school-teacher", "Teacher");
var independentTeacher = await AddUser("cx-independent-teacher", "Teacher");
var otherTeacher = await AddUser("cx-other-teacher", "Teacher");

// Two fictional schools; the first teaches physics to grade 9 and grade 8 sections.
var schoolA = new School { Id = Guid.NewGuid(), Name = "Fictional School A", NormalizedName = "FICTIONAL SCHOOL A", Type = "Public", Location = "Amman", Contact = "fictional", Status = "Approved" };
var schoolB = new School { Id = Guid.NewGuid(), Name = "Fictional School B", NormalizedName = "FICTIONAL SCHOOL B", Type = "Public", Location = "Amman", Contact = "fictional", Status = "Approved" };
db.Set<School>().AddRange(schoolA, schoolB);
await db.SaveChangesAsync();
var rosterA = new Dictionary<Guid, SchoolTeacher>();
foreach (var (userId, school) in new[] { (schoolTeacher, (School?)schoolA), (otherTeacher, schoolB), (independentTeacher, null) })
{
    var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = userId, FullName = "Fictional Teacher" };
    db.Set<TeacherRecord>().Add(teacher);
    if (school is null) continue;
    var roster = new SchoolTeacher { SchoolId = school.Id, TeacherId = teacher.Id, Status = "Active", CreatedAt = DateTime.UtcNow };
    db.Set<SchoolTeacher>().Add(roster);
    rosterA[userId] = roster;
}
await db.SaveChangesAsync();

var now = DateTime.UtcNow;
var catalogPhysics = new SubjectCatalogEntry { Id = Guid.NewGuid(), Code = "physics", NormalizedCode = "PHYSICS", NameEn = "Physics", NameAr = "الفيزياء", IsActive = true };
db.Set<SubjectCatalogEntry>().Add(catalogPhysics);
var year = new AcademicYear { Id = Guid.NewGuid(), SchoolId = schoolA.Id, Name = "2026/2027", NormalizedName = "2026/2027", StartDate = new DateOnly(2026, 9, 1),
    EndDate = new DateOnly(2027, 6, 30), Status = "Active", ActivatedAt = now, CreatedAt = now, UpdatedAt = now };
var grade9 = new Grade { Id = Guid.NewGuid(), SchoolId = schoolA.Id, Name = "الصف التاسع", NormalizedName = "الصف التاسع", NumericLevel = 9, Status = "Active", CreatedAt = now, UpdatedAt = now };
var grade8 = new Grade { Id = Guid.NewGuid(), SchoolId = schoolA.Id, Name = "الصف الثامن", NormalizedName = "الصف الثامن", NumericLevel = 8, Status = "Active", CreatedAt = now, UpdatedAt = now };
db.Set<AcademicYear>().Add(year);
db.Set<Grade>().AddRange(grade9, grade8);
await db.SaveChangesAsync();
var section9 = new Section { Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = year.Id, GradeId = grade9.Id, Name = "أ", NormalizedName = "أ", Status = "Active", CreatedAt = now, UpdatedAt = now };
var section8 = new Section { Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = year.Id, GradeId = grade8.Id, Name = "ب", NormalizedName = "ب", Status = "Active", CreatedAt = now, UpdatedAt = now };
// The school's physics subject is linked to the catalog entry "physics" (the link, not the spelling, is what the lesson page matches on).
var physics = new SchoolSubject { Id = Guid.NewGuid(), SchoolId = schoolA.Id, CatalogSubjectId = catalogPhysics.Id, Name = "الفيزياء", NameAr = "الفيزياء", NameEn = "Physics",
    NormalizedName = "الفيزياء", Status = "Active", CreatedAt = now, UpdatedAt = now };
db.Set<Section>().AddRange(section9, section8);
db.Set<SchoolSubject>().Add(physics);
await db.SaveChangesAsync();
foreach (var section in new[] { section9, section8 })
    db.Set<TeachingAssignment>().Add(new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = schoolA.Id, AcademicYearId = year.Id, SectionId = section.Id,
        SubjectId = physics.Id, SchoolTeacherId = rosterA[schoolTeacher].Id, Status = "Active", CreatedAt = now, UpdatedAt = now });
await db.SaveChangesAsync();

var stamp = DateTimeOffset.UtcNow;
var subjectNode = Guid.Empty;
var sourceId = "";
if (copyReal)
{
    // Read-only copy of the real Grade 9 Physics textbook. Only SELECT statements run against ORBIT_Development.
    await using var dev = new SqlConnection("Server=localhost;Database=ORBIT_Development;Integrated Security=true;TrustServerCertificate=true;ApplicationIntent=ReadOnly");
    await dev.OpenAsync();
    async Task<DataTable> Read(string sql)
    {
        var table = new DataTable();
        await using var command = new SqlCommand(sql, dev);
        table.Load(await command.ExecuteReaderAsync());
        return table;
    }
    var nodes = await Read("SELECT Id, ParentId, Kind, Code, NameAr, NameEn, SortOrder, IsActive, CreatedAt, UpdatedAt FROM ai.CurriculumNodes");
    var sources = await Read("SELECT * FROM ai.KnowledgeSources WHERE Scope = 'Curriculum' AND Subject <> 'General'");
    if (sources.Rows.Count != 1) throw new InvalidOperationException("Expected exactly one national textbook, found " + sources.Rows.Count);
    sourceId = (string)sources.Rows[0]["Id"];
    var versions = await Read($"SELECT * FROM ai.SourceVersions WHERE SourceId = '{sourceId}'");
    var chunks = await Read($"SELECT * FROM ai.KnowledgeChunks WHERE SourceId = '{sourceId}'");
    // The real accounts do not exist in the isolated catalog: the review columns point at the fictional admin instead.
    foreach (DataRow row in versions.Rows)
    {
        row["UploadedByUserId"] = admin;
        row["ReviewedByUserId"] = admin;
    }
    var subjectRow = nodes.AsEnumerable().Single(row => (string)row["Kind"] == "Subject");
    subjectNode = (Guid)subjectRow["Id"];
    async Task Copy(string table, DataTable data)
    {
        using var bulk = new SqlBulkCopy($"Server={instance};Database={database};Integrated Security=true;TrustServerCertificate=true") { DestinationTableName = table, BulkCopyTimeout = 120 };
        foreach (DataColumn column in data.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        await bulk.WriteToServerAsync(data);
    }
    await Copy("ai.CurriculumNodes", OrderParentsFirst(nodes));
    await Copy("ai.KnowledgeSources", sources);
    await Copy("ai.SourceVersions", versions);
    await Copy("ai.KnowledgeChunks", chunks);
    await db.Database.ExecuteSqlRawAsync("UPDATE ai.StoreRevision SET Revision = Revision + 1");
}
else
{
    throw new InvalidOperationException("Set ORBIT_COPY_REAL_BOOK=1 to copy the real textbook (the only supported mode).");
}

foreach (var row in await db.Set<AiFeatureSwitch>().Where(x => x.Feature == "TeacherLessonStudio" || x.Feature == "Chatbot").ToListAsync())
{ row.IsEnabled = true; row.UpdatedByUserId = admin; row.UpdatedAt = stamp; }
await db.SaveChangesAsync();

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
{
    subjectNode, sourceId, admin = "cx-admin@example.test", schoolTeacher = "cx-school-teacher@example.test",
    independentTeacher = "cx-independent-teacher@example.test", otherTeacher = "cx-other-teacher@example.test"
}));
Console.WriteLine("Curriculum extraction isolated fixture created.");

static DataTable OrderParentsFirst(DataTable nodes)
{
    // Parents must be inserted before their children (the foreign key checks each row as it arrives).
    var sorted = nodes.Clone();
    var done = new HashSet<Guid>();
    var pending = nodes.AsEnumerable().ToList();
    while (pending.Count > 0)
    {
        var ready = pending.Where(row => row["ParentId"] == DBNull.Value || done.Contains((Guid)row["ParentId"])).ToList();
        if (ready.Count == 0) throw new InvalidOperationException("The curriculum chain is not connected.");
        foreach (var row in ready) { sorted.ImportRow(row); done.Add((Guid)row["Id"]); pending.Remove(row); }
    }
    return sorted;
}

static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException("Could not create a fictional fixture account.");
}
