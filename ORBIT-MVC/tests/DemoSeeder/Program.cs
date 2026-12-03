using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

// Explicit, isolated-only fixture runner. This project is not referenced by Orbit.Web.
const string Server = "DESKTOP-2SGK0CA";
const string Version = "orbit-demo/v1";
var mode = args.FirstOrDefault() ?? "dry-run";
var options = new Dictionary<string, string>(StringComparer.Ordinal);
string? fault = null;
for (var i = 1; i < args.Length; i++)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal) ||
            !options.TryAdd(args[i], args[++i]))
            throw new ArgumentException("Invalid or duplicate option.");
    }
    else if (fault is null) fault = args[i];
    else throw new ArgumentException("Unexpected argument.");
}
if (options.Keys.Except(new[] { "--target", "--baseline", "--confirm", "--backup", "--backup-sha256", "--recovery-catalog" }).Any())
    throw new ArgumentException("Unknown option.");
var target = options.GetValueOrDefault("--target") ?? "isolated";
var Catalog = target switch
{
    "isolated" => "ORBIT_Phase81_Seed33_20261203",
    "rehearsal" => "ORBIT_Phase82_DevRestore_20261203",
    "development" => "ORBIT_Development",
    _ => throw new ArgumentException("Unknown exact database target.")
};
if (target != "isolated" &&
    Environment.GetEnvironmentVariable("ORBIT_DEMO_ENVIRONMENT") != (target == "development" ? "DevelopmentSeed" : "Rehearsal"))
    throw new InvalidOperationException("Exact seeder environment guard failed.");
if ((mode is "apply" or "cleanup") && target != "isolated" &&
    options.GetValueOrDefault("--confirm") !=
    (mode == "apply" ? $"SEED {Catalog} ON {Server}" : $"CLEANUP {Catalog} ON {Server}"))
    throw new InvalidOperationException("Exact write confirmation required.");
if (target != "isolated" && mode is not ("baseline-sha256" or "model-check") && (options.GetValueOrDefault("--baseline") is not { Length: 64 } baselineSha ||
    !baselineSha.All(Uri.IsHexDigit))) throw new InvalidOperationException("Expected baseline SHA-256 is required.");
if (target != "isolated" && mode == "apply" &&
    (options.GetValueOrDefault("--backup") is null || options.GetValueOrDefault("--backup-sha256") is not { Length: 64 }))
    throw new InvalidOperationException("Verified backup path and SHA-256 are required before insertion.");
if (fault is not null && (Environment.GetEnvironmentVariable("ORBIT_DEMO_FAULTS") != "1" ||
    fault is not ("before-insertion" or "during-transaction" or "before-commit" or "after-commit" or "during-manifest" or "during-cleanup")))
    throw new ArgumentException("Fault injection requires ORBIT_DEMO_FAULTS=1 and an approved fault point.");
void Crash(string point) { if (fault == point) Environment.Exit(97); }
if (mode is not ("dry-run" or "apply" or "cleanup" or "compare-baseline" or "verify-accounts" or "baseline-sha256" or "model-check")) throw new ArgumentException("Unknown seeder mode.");
var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ORBIT", "DemoSeeder", Catalog);
var manifestPath = Path.Combine(root, "manifest.json");
var keyPath = Path.Combine(root, "manifest.key");
var secretsPath = Path.Combine(root, "accounts.json");
var guidePath = Path.Combine(root, "ACCOUNT-GUIDE.md");
var cs = new SqlConnectionStringBuilder { DataSource = "localhost", InitialCatalog = Catalog, IntegratedSecurity = true, TrustServerCertificate = true, ApplicationName = "ORBIT DemoSeeder v1" }.ConnectionString;
await using var db = new OrbitIdentityContext(new DbContextOptionsBuilder<OrbitIdentityContext>().UseSqlServer(cs).Options);
await db.Database.OpenConnectionAsync();
await using (var cmd = db.Database.GetDbConnection().CreateCommand())
{
    cmd.CommandText = "SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')), DB_NAME(), (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0), (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory), (SELECT TOP (1) MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId DESC)";
    await using var reader = await cmd.ExecuteReaderAsync();
    if (!await reader.ReadAsync() || reader.GetString(0) != Server || reader.GetString(1) != Catalog || reader.GetInt32(2) != 84 || reader.GetInt32(3) != 33 || reader.GetString(4) != "20261202105005_AdminAccountArchiveAudit")
        throw new InvalidOperationException("Exact isolated server/catalog/schema guard failed.");
}
var m = File.Exists(manifestPath) ? JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(manifestPath)) : null;
if (m is not null && (m.Version != Version || m.Server != Server || m.Catalog != Catalog)) throw new InvalidOperationException("Manifest identity mismatch.");
if (m is not null && !Guid.TryParseExact(m.RunMarker, "N", out _)) throw new InvalidOperationException("Manifest run marker missing.");
if (m is not null)
{
    if (!File.Exists(keyPath)) throw new InvalidOperationException("Manifest key missing.");
    var signatureKey = await File.ReadAllBytesAsync(keyPath);
    if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(m.Signature), Convert.FromHexString(Sign(m, signatureKey))))
        throw new InvalidOperationException("Manifest signature mismatch.");
}
using var fixturePlan = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixture-plan.json")));
if (fixturePlan.RootElement.GetProperty("Version").GetString() != Version) throw new InvalidOperationException("Fixture plan version mismatch.");
var ownership = JsonSerializer.Deserialize<OwnershipPlan>(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixture-ownership.json")))!;
if (ownership.Version != Version || ownership.Rows.Count != fixturePlan.RootElement.GetProperty("Rows").GetInt32()) throw new InvalidOperationException("Ownership plan mismatch.");
bool SameKeys(IReadOnlyList<OwnedRow> actual) => actual.Count == ownership.Rows.Count && actual.Zip(ownership.Rows).All(pair => pair.First.Table == pair.Second.Table && pair.First.Keys.SequenceEqual(pair.Second.Keys));
if (m is not null && !SameKeys(m.Rows)) throw new InvalidOperationException("Manifest ownership keys differ from versioned plan.");
if (mode == "model-check")
{
    if (db.Database.HasPendingModelChanges()) throw new InvalidOperationException("EF Core model differs from the last migration snapshot.");
    Console.WriteLine("EF Core model matches the last migration snapshot.");
    return;
}
if (mode == "baseline-sha256")
{
    Console.WriteLine(await DatabaseFingerprint(db));
    return;
}
if (target != "isolated" && (mode is "dry-run" or "apply") && (m is null || m.State == "prepared") &&
    await DatabaseFingerprint(db) != options["--baseline"])
    throw new InvalidOperationException("Database baseline differs from the approved backup; refusing insertion.");
if (target != "isolated" && mode == "apply")
{
    var backupPath = Path.GetFullPath(options["--backup"]);
    if (!File.Exists(backupPath) || options["--backup-sha256"].Length != 64 ||
        !CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(await FileHash(backupPath)),
            Convert.FromHexString(options["--backup-sha256"])))
        throw new InvalidOperationException("Backup SHA-256 verification failed.");
    await using var verify = db.Database.GetDbConnection().CreateCommand();
    verify.CommandText = "RESTORE VERIFYONLY FROM DISK=@backup WITH CHECKSUM";
    var parameter = verify.CreateParameter(); parameter.ParameterName = "@backup"; parameter.Value = backupPath;
    verify.Parameters.Add(parameter);
    await verify.ExecuteNonQueryAsync();
    await using var header = db.Database.GetDbConnection().CreateCommand();
    header.CommandText = "RESTORE HEADERONLY FROM DISK=@backup";
    var headerParameter = header.CreateParameter(); headerParameter.ParameterName = "@backup"; headerParameter.Value = backupPath;
    header.Parameters.Add(headerParameter);
    await using var metadata = await header.ExecuteReaderAsync();
    if (!await metadata.ReadAsync() || metadata["DatabaseName"] as string != "ORBIT_Development" ||
        Convert.ToInt32(metadata["BackupType"]) != 1 || !Convert.ToBoolean(metadata["IsCopyOnly"]) ||
        !Convert.ToBoolean(metadata["HasBackupChecksums"]))
        throw new InvalidOperationException("Backup is not the checked COPY_ONLY full backup of ORBIT_Development.");
    if (target == "development")
    {
        if (options.GetValueOrDefault("--recovery-catalog") != "ORBIT_Phase82_DevRestore_20261203")
            throw new InvalidOperationException("Exact recovery catalog evidence required.");
        var recoveryCs = new SqlConnectionStringBuilder(cs) { InitialCatalog = options["--recovery-catalog"] }.ConnectionString;
        await using var recovery = new OrbitIdentityContext(new DbContextOptionsBuilder<OrbitIdentityContext>().UseSqlServer(recoveryCs).Options);
        await recovery.Database.OpenConnectionAsync();
        if (await DatabaseFingerprint(recovery) != options["--baseline"])
            throw new InvalidOperationException("Recovery catalog differs from the approved baseline.");
    }
}
if (mode == "compare-baseline")
{
    var baseline = new SqlConnectionStringBuilder(cs) { InitialCatalog = "ORBIT_Phase81_Baseline33_20261203" }.ConnectionString;
    await using var other = new SqlConnection(baseline); await other.OpenAsync();
    var namesOfTables = await db.Database.SqlQueryRaw<string>("SELECT [name] AS [Value] FROM sys.tables WHERE is_ms_shipped=0 ORDER BY [name]").ToListAsync();
    var mismatches = new List<string>();
    foreach (var table in namesOfTables)
    {
        var quoted = "[" + table.Replace("]", "]]", StringComparison.Ordinal) + "]";
        var order = await db.Database.SqlQuery<string>($"SELECT c.[name] AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID({"dbo." + table}) AND i.is_primary_key=1 AND ic.key_ordinal>0 ORDER BY ic.key_ordinal").ToListAsync();
        if (order.Count == 0) throw new InvalidOperationException($"No primary key: {table}");
        var query = $"SELECT * FROM [dbo].{quoted} ORDER BY {string.Join(",", order.Select(x => "[" + x.Replace("]", "]]", StringComparison.Ordinal) + "]"))} FOR JSON PATH";
        async Task<string> Hash(System.Data.Common.DbConnection connection)
        {
            await using var command = connection.CreateCommand(); command.CommandText = query;
            await using var reader = await command.ExecuteReaderAsync();
            var value = new StringBuilder(); while (await reader.ReadAsync()) value.Append(reader.GetString(0));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
        }
        if (await Hash(db.Database.GetDbConnection()) != await Hash(other)) mismatches.Add(table);
    }
    Console.WriteLine($"Compared {namesOfTables.Count} tables; mismatches: {string.Join(", ", mismatches)}");
    if (mismatches.Count > 0) Environment.ExitCode = 2;
    return;
}
var names = new[] { "admin", "cedar.manager", "horizon.manager", "olive.manager", "stone.manager", "cedar.teacher1", "cedar.teacher2", "horizon.teacher1", "horizon.teacher2", "horizon.teacher3" }
    .Concat(Enumerable.Range(1, 7).Select(i => $"cedar.student{i}"))
    .Concat(Enumerable.Range(1, 6).Select(i => $"horizon.student{i}"))
    .ToArray();
if (names.Length != 23) throw new InvalidOperationException("Account design count drift.");
var displayNames = new[] { "Mira Nasser (Demo)", "Rania Saleh (Demo)", "Omar Faris (Demo)", "Lina Mansour (Demo)", "Sami Rashed (Demo)",
    "Huda Karim (Demo)", "Yousef Darwish (Demo)", "Dalia Farah (Demo)", "Nour Hamdan (Demo)", "Tariq Zaid (Demo)",
    "ليان السرو (تجريبي)", "آدم النسيم (تجريبي)", "Sara Wadi (Demo)", "Kareem Hilal (Demo)", "Maya Qamar (Demo)", "Faris Rumman (Demo)", "Yara Barq (Demo)",
    "سلمى الأفق (تجريبي)", "زيد الندى (تجريبي)", "Rami Shams (Demo)", "Amal Najm (Demo)", "Nadia Ward (Demo)", "Bilal Sahab (Demo)" };
if (mode == "verify-accounts")
{
    if (m?.State != "complete" || !await ManifestRowsExist(db, m)) throw new InvalidOperationException("Fixture not intact.");
    var guide = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(secretsPath))!;
    var passwordHasher = new PasswordHasher<OrbitUser>();
    var verified = 0;
    foreach (var key in names)
    {
        var user = await db.Users.SingleAsync(x => x.Email == key + "@accounts.example.test");
        if (passwordHasher.VerifyHashedPassword(user, user.PasswordHash!, guide[key]) == PasswordVerificationResult.Failed) throw new InvalidOperationException("Credential verification failed: " + key);
        var expected = key == "admin" ? "Admin" : key.EndsWith("manager") ? "School" : key.Contains("teacher") ? "Teacher" : "Student";
        var role = await (from link in db.UserRoles join r in db.Roles on link.RoleId equals r.Id where link.UserId == user.Id select r.Name).SingleAsync();
        if (role != expected) throw new InvalidOperationException("Role mismatch: " + key);
        verified++;
    }
    var access = new SchoolAccess(db);
    if (!await access.IsManagerAsync(Id("school/cedar"), Id("user/cedar.manager"), default) ||
        !await access.IsManagerAsync(Id("school/horizon"), Id("user/horizon.manager"), default) ||
        await access.IsManagerAsync(Id("school/horizon"), Id("user/cedar.manager"), default) ||
        await access.IsManagerAsync(Id("school/olive"), Id("user/olive.manager"), default) ||
        await access.IsManagerAsync(Id("school/stone"), Id("user/stone.manager"), default)) throw new InvalidOperationException("School manager authorization mismatch.");
    var horizonId = Id("school/horizon"); var proTeacherId = Id("user/horizon.teacher1"); var expiredTeacherId = Id("user/horizon.teacher2");
    var subscriptions = await db.Set<OrbitSubscription>().Where(x => x.SchoolId == horizonId || x.TeacherUserId == proTeacherId || x.TeacherUserId == expiredTeacherId).ToListAsync();
    string Effective(string key) => SubscriptionCatalog.Effective(subscriptions.Single(x => x.Id == Id("subscription/" + key)), key == "horizon" ? "School" : "Teacher", DateTimeOffset.UtcNow).Id;
    if (Effective("horizon") != "school-pro" || Effective("teacher-pro") != "teacher-pro" || Effective("teacher-expired") != "teacher-free") throw new InvalidOperationException("Subscription entitlement mismatch.");
    Console.WriteLine($"Verified {verified} password hashes and Identity roles; approved/pending/rejected manager access, cross-school denial, active/expired Pro states.");
    return;
}
Guid Id(string key) { var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Version + "/" + key)); return new Guid(bytes.AsSpan(0, 16)); }
var first = Id("user/admin");
var seeded = await db.Users.AsNoTracking().AnyAsync(x => x.Id == first);
var present = m is null ? 0 : await PresentCount(db, m.Rows);
if (m is not null && present is > 0 && present != m.Rows.Count) throw new InvalidOperationException("Partial owned-row state; refusing ambiguous recovery.");
if (mode == "dry-run")
{
    var collisions = await db.Users.AsNoTracking().CountAsync(x => x.Email != null && x.Email.EndsWith("@accounts.example.test"));
    Console.WriteLine(JsonSerializer.Serialize(new { mode, Server, Catalog, Version, planned = fixturePlan.RootElement, seeded, journalState = m?.State ?? "none", ownedKeysPresent = present, unownedEmailCollisions = m is null ? collisions : 0, wouldInsert = !seeded && (m is null || m.State == "prepared" && present == 0) && collisions == 0 }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (mode == "apply" && m?.State == "prepared" && present == m.Rows.Count)
{
    var anchor = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == first);
    if (anchor?.SecurityStamp != m.RunMarker || anchor.Email != "admin@accounts.example.test") throw new InvalidOperationException("Committed rows do not match the prewritten run marker.");
    var completedRows = new List<OwnedRow>();
    foreach (var row in m.Rows) completedRows.Add(row with { Hash = await OwnedHash(db, row) ?? throw new InvalidOperationException("Prepared row vanished.") });
    m = await WriteManifest(manifestPath, m with { State = "complete", Rows = completedRows }, await File.ReadAllBytesAsync(keyPath), fault);
    Console.WriteLine($"Recovered committed fixture and finalized {completedRows.Count} owned rows."); return;
}
if (mode == "apply" && m?.State == "complete")
{
    if (present != m.Rows.Count || !await ManifestRowsExist(db, m)) throw new InvalidOperationException("Existing fixture or manifest drift; refusing adoption.");
    Console.WriteLine("Idempotent no-op: all manifest-owned primary keys exist."); return;
}
if (mode == "cleanup")
{
    if (m?.State == "cleanup" && present == 0) { File.Delete(manifestPath); Console.WriteLine("Recovered completed cleanup."); return; }
    if (m?.State is not ("complete" or "cleanup") || present != m.Rows.Count || !await ManifestRowsExist(db, m)) throw new InvalidOperationException("Missing or drifted manifest; refusing cleanup.");
    if (m.State == "complete") m = await WriteManifest(manifestPath, m with { State = "cleanup" }, await File.ReadAllBytesAsync(keyPath), null);
    await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
    // Delete exact owned primary keys in reverse dependency order. FKs prevent deleting a seed parent with an unowned dependent.
    foreach (var row in m.Rows.AsEnumerable().Reverse())
    {
        var table = db.Model.GetEntityTypes().Single(x => x.GetTableName() == row.Table);
        var pk = table.FindPrimaryKey()!;
        var predicates = new List<string>();
        var parameters = new List<object>();
        for (var i = 0; i < pk.Properties.Count; i++) { predicates.Add($"[{pk.Properties[i].GetColumnName()}] = @p{i}"); parameters.Add(pk.Properties[i].ClrType == typeof(Guid) ? Guid.Parse(row.Keys[i]) : row.Keys[i]); }
        var sql = $"DELETE FROM [dbo].[{row.Table}] WHERE {string.Join(" AND ", predicates)}";
        if (await db.Database.ExecuteSqlRawAsync(sql, parameters) != 1) throw new InvalidOperationException($"Owned row vanished: {row.Table}");
        if (row == m.Rows.Last()) Crash("during-cleanup");
    }
    await tx.CommitAsync();
    File.Delete(manifestPath);
    Console.WriteLine($"Removed {m.Rows.Count} manifest-owned rows; baseline records preserved by exact-key deletion and FKs.");
    return;
}
if (m is not null && !(m.State == "prepared" && present == 0)) throw new InvalidOperationException("Journal state requires explicit recovery.");
if (m is null && (seeded || await PresentCount(db, ownership.Rows.Select(x => new OwnedRow(x.Table, x.Keys, "")).ToList()) != 0)) throw new InvalidOperationException("Unowned fixture key collision.");
if (await db.Users.AsNoTracking().AnyAsync(x => x.Email != null && x.Email.EndsWith("@accounts.example.test"))) throw new InvalidOperationException("Unowned demonstration email collision.");
Directory.CreateDirectory(root);
// Lock the directory before writing credentials or ownership keys.
if (OperatingSystem.IsWindows())
{
    var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls", $"\"{root}\" /inheritance:r /grant:r \"{Environment.UserDomainName}\\{Environment.UserName}:(OI)(CI)F\" \"SYSTEM:(OI)(CI)F\"") { UseShellExecute = false, CreateNoWindow = true });
    p?.WaitForExit(); if (p?.ExitCode != 0) throw new InvalidOperationException("Could not protect credential directory.");
}
var passwords = File.Exists(secretsPath)
    ? JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(secretsPath))!
    : names.ToDictionary(x => x, _ => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));
if (passwords.Count != names.Length || names.Any(x => !passwords.ContainsKey(x))) throw new InvalidOperationException("Credential guide mismatch.");
if (!File.Exists(secretsPath)) await File.WriteAllTextAsync(secretsPath, JsonSerializer.Serialize(passwords, new JsonSerializerOptions { WriteIndented = true }));
if (!File.Exists(guidePath))
{
    var guide = new StringBuilder("# ORBIT isolated demonstration accounts\n\nCatalog: `" + Catalog + "` on `" + Server + "`. Local verification only. Never copy this file into source control or send credentials by email.\n\n| Role | Name | Email | Password |\n|---|---|---|---|\n");
    for (var i = 0; i < names.Length; i++)
    {
        var role = i == 0 ? "Admin" : i <= 4 ? "School" : i <= 9 ? "Teacher" : "Student";
        guide.Append("| ").Append(role).Append(" | ").Append(displayNames[i]).Append(" | ").Append(names[i]).Append("@accounts.example.test | ").Append(passwords[names[i]]).Append(" |\n");
    }
    await File.WriteAllTextAsync(guidePath, guide.ToString());
}
if (!File.Exists(keyPath)) await File.WriteAllBytesAsync(keyPath, RandomNumberGenerator.GetBytes(32));
var rows = new List<OwnedRow>();
void Add<T>(T entity) where T : class
{
    db.Add(entity);
    var type = db.Model.FindEntityType(typeof(T))!;
    var keys = type.FindPrimaryKey()!.Properties.Select(p => (object?)p.PropertyInfo!.GetValue(entity)).Select(x => x?.ToString() ?? "").ToArray();
    rows.Add(new OwnedRow(type.GetTableName()!, keys, ""));
}
var now = new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);
var stamp = new DateTimeOffset(now, TimeSpan.Zero);
var roleIds = await db.Roles.AsNoTracking().ToDictionaryAsync(x => x.Name!, x => x.Id);
foreach (var role in new[] { "Admin", "School", "Teacher", "Student" }) if (!roleIds.ContainsKey(role)) throw new InvalidOperationException($"Missing role {role}");
var hasher = new PasswordHasher<OrbitUser>();
if (m is null)
{
    var plannedRows = ownership.Rows.Select(x => new OwnedRow(x.Table, x.Keys, "")).ToList();
    m = await WriteManifest(manifestPath, new Manifest(Version, Server, Catalog, "prepared", plannedRows, "", Guid.NewGuid().ToString("N")), await File.ReadAllBytesAsync(keyPath), null);
}
Crash("before-insertion");
await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
try
{
    for (var i = 0; i < names.Length; i++)
    {
        var key = names[i]; var email = key + "@accounts.example.test";
        var role = i == 0 ? "Admin" : i <= 4 ? "School" : i <= 9 ? "Teacher" : "Student";
        var user = new OrbitUser { Id = Id("user/" + key), UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(), EmailConfirmed = true, DisplayName = displayNames[i], SecurityStamp = i == 0 ? m!.RunMarker : Guid.NewGuid().ToString("N"), ConcurrencyStamp = Guid.NewGuid().ToString("N"), AccountStatus = "Active", CreatedAt = now, UpdatedAt = now };
        user.PasswordHash = hasher.HashPassword(user, passwords[key]); Add(user);
        // Identity junction table has composite GUID key and participates in owned cleanup.
        Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roleIds[role] });
        Add(new UserProfile { UserId = user.Id, CreatedAt = now, UpdatedAt = now, Location = "Amman" });
        if (role == "Teacher") Add(new TeacherRecord { Id = Id("teacher/" + key), UserId = user.Id, FullName = user.DisplayName, Qualification = "B.Ed.", ExperienceYears = 6, Available = true, CreatedAt = now, UpdatedAt = now });
        if (role == "Student") Add(new StudentRecord { Id = Id("student/" + key), UserId = user.Id, FullName = user.DisplayName, EducationLevel = "School", CreatedAt = now, UpdatedAt = now });
    }
    await db.SaveChangesAsync();
    Crash("during-transaction");
    var schoolKeys = new[] { "cedar", "horizon", "olive", "stone" };
    var schoolNames = new[] { "Cedar Bridge Primary", "Horizon Science Academy", "Olive Grove Learning Center", "Stonebridge School" };
    for (var i = 0; i < 4; i++)
    {
        var key = schoolKeys[i]; var status = i < 2 ? "Approved" : i == 2 ? "Pending" : "Rejected";
        var manager = Id("user/" + key + ".manager");
        Add(new School { Id = Id("school/" + key), Name = schoolNames[i], NormalizedName = schoolNames[i].ToUpperInvariant(), Type = "Private", Location = "Amman", Contact = key + "@schools.example.test", Status = status, CreatedAt = now, UpdatedAt = now });
        Add(new SchoolMembership { Id = Id("membership/" + key), SchoolId = Id("school/" + key), UserId = manager, MembershipRole = "Manager", Status = i < 2 ? "Active" : i == 2 ? "Pending" : "Removed", JoinedAt = i == 2 ? null : now, EndedAt = i == 3 ? now : null, CreatedAt = now, UpdatedAt = now });
        Add(new SchoolRegistrationReview { Id = Id("review/" + key), SchoolId = Id("school/" + key), RequestedById = manager, Status = status, Reason = i == 3 ? "Demonstration of a declined registration" : null, DecidedById = i == 2 ? null : first, DecidedAt = i == 2 ? null : now, CreatedAt = now });
        if (i < 2) Add(new SchoolLevel { SchoolId = Id("school/" + key), LevelCode = i == 0 ? "Primary" : "Secondary" });
    }
    await db.SaveChangesAsync();
    var math = await db.Set<SubjectCatalogEntry>().AsNoTracking().SingleAsync(x => x.NormalizedCode == "MATH");
    foreach (var key in names.Skip(5))
    {
        var schoolKey = key.StartsWith("cedar.", StringComparison.Ordinal) ? "cedar" : "horizon";
        Add(new SchoolMembership { Id = Id("membership/" + key), SchoolId = Id("school/" + schoolKey), UserId = Id("user/" + key), MembershipRole = key.Contains(".teacher", StringComparison.Ordinal) ? "Teacher" : "Student", Status = "Active", JoinedAt = now, CreatedAt = now, UpdatedAt = now });
    }
    await db.SaveChangesAsync();
    foreach (var key in new[] { "cedar", "horizon" })
    {
        var school = Id("school/" + key); var manager = Id("user/" + key + ".manager");
        var year = new AcademicYear { Id = Id("year/" + key), SchoolId = school, Name = "2026/2027", NormalizedName = "2026/2027", StartDate = new DateOnly(2026, 9, 1), EndDate = new DateOnly(2027, 6, 30), Status = "Active", ActivatedAt = now, CreatedAt = now, UpdatedAt = now }; Add(year);
        var gradeLevel = key == "cedar" ? (byte)5 : (byte)7;
        var grade = new Grade { Id = Id("grade/" + key), SchoolId = school, Name = "Grade " + gradeLevel, NormalizedName = "GRADE " + gradeLevel, NumericLevel = gradeLevel, CreatedAt = now, UpdatedAt = now }; Add(grade);
        foreach (var additionalLevel in key == "cedar" ? new byte[] { 6 } : new byte[] { 8, 9 })
            Add(new Grade { Id = Id("grade/" + key + "/" + additionalLevel), SchoolId = school, Name = "Grade " + additionalLevel, NormalizedName = "GRADE " + additionalLevel, NumericLevel = additionalLevel, CreatedAt = now, UpdatedAt = now });
        var section = new Section { Id = Id("section/" + key), SchoolId = school, AcademicYearId = year.Id, GradeId = grade.Id, Name = "A", NormalizedName = "A", CreatedAt = now, UpdatedAt = now }; Add(section);
        var subject = new SchoolSubject { Id = Id("subject/" + key), SchoolId = school, CatalogSubjectId = math.Id, Name = "Mathematics / الرياضيات", NormalizedName = "MATHEMATICS / الرياضيات", CreatedAt = now, UpdatedAt = now }; Add(subject);
        var teacherCount = key == "cedar" ? 2 : 3;
        for (var t = 1; t <= teacherCount; t++)
        {
            var teacherKey = key + ".teacher" + t;
            var link = new SchoolTeacher { Id = Id("link/" + teacherKey), SchoolId = school, TeacherId = Id("teacher/" + teacherKey), CreatedAt = now, UpdatedAt = now }; Add(link);
            var teachingSection = t == 1 ? section.Id : Id("section/" + key + "/" + t);
            if (t > 1) Add(new Section { Id = teachingSection, SchoolId = school, AcademicYearId = year.Id, GradeId = key == "cedar" ? Id("grade/cedar/6") : Id("grade/horizon/8"), Name = ((char)('A' + t - 1)).ToString(), NormalizedName = ((char)('A' + t - 1)).ToString(), CreatedAt = now, UpdatedAt = now });
            Add(new TeachingAssignment { Id = t == 1 ? Id("assignment/" + key) : Id("assignment/" + key + "/" + t), SchoolId = school, AcademicYearId = year.Id, SectionId = teachingSection, SubjectId = subject.Id, SchoolTeacherId = link.Id, CreatedAt = now, UpdatedAt = now });
        }
        for (var s = 1; s <= (key == "cedar" ? 7 : 6); s++)
        {
            var studentKey = key + ".student" + s; var student = Id("student/" + studentKey);
            var link = new SchoolStudent { Id = Id("link/" + studentKey), SchoolId = school, StudentId = student, StudentCode = $"DEMO-{key.ToUpperInvariant()}-{s:00}", NormalizedCode = $"DEMO-{key.ToUpperInvariant()}-{s:00}", CreatedAt = now, UpdatedAt = now }; Add(link);
            var enrollment = new StudentEnrollment { Id = Id("enrollment/" + studentKey), SchoolId = school, AcademicYearId = year.Id, SchoolStudentId = link.Id, StudentId = student, EnrolledAt = now, CreatedAt = now, UpdatedAt = now }; Add(enrollment);
            var index = (s - 1) % teacherCount; var studentSection = index == 0 ? section.Id : Id("section/" + key + "/" + (index + 1));
            Add(new EnrollmentPlacement { Id = Id("placement/" + studentKey), SchoolId = school, AcademicYearId = year.Id, EnrollmentId = enrollment.Id, SectionId = studentSection, EffectiveFrom = now, GradeNameSnapshot = index == 0 ? grade.Name : key == "cedar" ? "Grade 6" : "Grade 8", SectionNameSnapshot = ((char)('A' + index)).ToString(), ActorId = manager, CreatedAt = now });
        }
    }
    await db.SaveChangesAsync();
    var catalogSubjects = await db.Set<SubjectCatalogEntry>().AsNoTracking().ToDictionaryAsync(x => x.NormalizedCode);
    foreach (var (schoolKey, code, labelEn, labelAr) in new[] { ("cedar", "ARABIC", "Arabic language", "اللغة العربية"), ("cedar", "ENGLISH", "English language", "اللغة الإنجليزية"), ("horizon", "PHYSICS", "Physics", "الفيزياء"), ("horizon", "BIOLOGY", "Biology", "الأحياء"), ("horizon", "ARABIC", "Arabic language", "اللغة العربية") })
        Add(new SchoolSubject { Id = Id("subject/" + schoolKey + "/" + code.ToLowerInvariant()), SchoolId = Id("school/" + schoolKey), CatalogSubjectId = catalogSubjects[code].Id, Name = labelEn + " / " + labelAr, NormalizedName = labelEn.ToUpperInvariant() + " / " + labelAr, CreatedAt = now, UpdatedAt = now });
    Add(new Section { Id = Id("section/cedar/3"), SchoolId = Id("school/cedar"), AcademicYearId = Id("year/cedar"), GradeId = Id("grade/cedar/6"), Name = "C", NormalizedName = "C", CreatedAt = now, UpdatedAt = now });
    for (var i = 4; i <= 6; i++)
        Add(new Section { Id = Id("section/horizon/" + i), SchoolId = Id("school/horizon"), AcademicYearId = Id("year/horizon"), GradeId = Id("grade/horizon/" + (i == 6 ? 9 : 8)), Name = ((char)('A' + i - 1)).ToString(), NormalizedName = ((char)('A' + i - 1)).ToString(), CreatedAt = now, UpdatedAt = now });
    Add(new AcademicYear { Id = Id("year/horizon/upcoming"), SchoolId = Id("school/horizon"), Name = "2027/2028", NormalizedName = "2027/2028", StartDate = new DateOnly(2027, 9, 1), EndDate = new DateOnly(2028, 6, 30), Status = "Upcoming", CreatedAt = now, UpdatedAt = now });
    foreach (var (suffix, sectionId, subjectId) in new[] { ("4", Id("section/horizon/4"), Id("subject/horizon")), ("5", Id("section/horizon/5"), Id("subject/horizon")), ("6", Id("section/horizon/6"), Id("subject/horizon")), ("physics", Id("section/horizon"), Id("subject/horizon/physics")) })
        Add(new TeachingAssignment { Id = Id("assignment/horizon/extra/" + suffix), SchoolId = Id("school/horizon"), AcademicYearId = Id("year/horizon"), SectionId = sectionId, SubjectId = subjectId, SchoolTeacherId = Id("link/horizon.teacher1"), CreatedAt = now, UpdatedAt = now });
    await db.SaveChangesAsync();
    // One coherent historical repetition into Horizon's current year.
    var priorYear = new AcademicYear { Id = Id("year/horizon/prior"), SchoolId = Id("school/horizon"), Name = "2025/2026", NormalizedName = "2025/2026", StartDate = new DateOnly(2025, 9, 1), EndDate = new DateOnly(2026, 6, 30), Status = "Archived", ActivatedAt = now.AddYears(-1), ArchivedAt = now.AddMonths(-3), CreatedAt = now.AddYears(-1), UpdatedAt = now.AddMonths(-3) }; Add(priorYear);
    var priorSection = new Section { Id = Id("section/horizon/prior"), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, GradeId = Id("grade/horizon"), Name = "A", NormalizedName = "A", Status = "Archived", CreatedAt = now.AddYears(-1), UpdatedAt = now.AddMonths(-3) }; Add(priorSection);
    var priorEnrollment = new StudentEnrollment { Id = Id("enrollment/horizon/prior"), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SchoolStudentId = Id("link/horizon.student1"), StudentId = Id("student/horizon.student1"), Status = "Completed", EnrolledAt = now.AddYears(-1), EndedAt = now.AddMonths(-3), CreatedAt = now.AddYears(-1), UpdatedAt = now.AddMonths(-3) }; Add(priorEnrollment);
    var priorPlacement = new EnrollmentPlacement { Id = Id("placement/horizon/prior"), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, EnrollmentId = priorEnrollment.Id, SectionId = priorSection.Id, EffectiveFrom = now.AddYears(-1), EffectiveTo = now.AddMonths(-3), GradeNameSnapshot = "Grade 7", SectionNameSnapshot = "A", ActorId = Id("user/horizon.manager"), CreatedAt = now.AddYears(-1) }; Add(priorPlacement);
    Add(new TeachingAssignment { Id = Id("assignment/horizon/prior"), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SectionId = priorSection.Id, SubjectId = Id("subject/horizon"), SchoolTeacherId = Id("link/horizon.teacher1"), Status = "Retired", CreatedAt = now.AddYears(-1), UpdatedAt = now.AddMonths(-3) });
    var batch = new PromotionBatch { Id = Id("promotion/horizon"), SchoolId = Id("school/horizon"), SourceYearId = priorYear.Id, TargetYearId = Id("year/horizon"), ExecutedById = Id("user/horizon.manager"), ExecutedAt = stamp.AddMonths(-3) }; Add(batch);
    Add(new PromotionDecision { Id = Id("promotion/decision/horizon"), BatchId = batch.Id, SchoolId = batch.SchoolId, SourceYearId = priorYear.Id, TargetYearId = batch.TargetYearId, SourceEnrollmentId = priorEnrollment.Id, SourcePlacementId = priorPlacement.Id, TargetEnrollmentId = Id("enrollment/horizon.student1"), TargetPlacementId = Id("placement/horizon.student1"), Outcome = "Repeat" });
    for (var studentNumber = 2; studentNumber <= 3; studentNumber++)
    {
        var suffix = "horizon.student" + studentNumber;
        var previousEnrollment = new StudentEnrollment { Id = Id("enrollment/horizon/prior/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SchoolStudentId = Id("link/" + suffix), StudentId = Id("student/" + suffix), Status = "Completed", EnrolledAt = now.AddYears(-1), EndedAt = now.AddMonths(-3), CreatedAt = now.AddYears(-1), UpdatedAt = now.AddMonths(-3) }; Add(previousEnrollment);
        var previousPlacement = new EnrollmentPlacement { Id = Id("placement/horizon/prior/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, EnrollmentId = previousEnrollment.Id, SectionId = priorSection.Id, EffectiveFrom = now.AddYears(-1), EffectiveTo = now.AddMonths(-3), GradeNameSnapshot = "Grade 7", SectionNameSnapshot = "A", ActorId = Id("user/horizon.manager"), CreatedAt = now.AddYears(-1) }; Add(previousPlacement);
        Add(new PromotionDecision { Id = Id("promotion/decision/horizon/" + studentNumber), BatchId = batch.Id, SchoolId = batch.SchoolId, SourceYearId = priorYear.Id, TargetYearId = batch.TargetYearId, SourceEnrollmentId = previousEnrollment.Id, SourcePlacementId = previousPlacement.Id, TargetEnrollmentId = Id("enrollment/" + suffix), TargetPlacementId = Id("placement/" + suffix), Outcome = "Promote" });
    }
    await db.SaveChangesAsync();
    // Completed prior-year grading snapshots, published before the year was archived.
    for (byte semester = 1; semester <= 2; semester++)
    {
        var policy = new GradingPolicy { Id = Id("policy/horizon/prior/" + semester), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SemesterNumber = semester, VersionNumber = 1, State = "Active", CreatedById = Id("user/horizon.manager"), CreatedAt = stamp.AddMonths(semester == 1 ? -10 : -5), ActivatedAt = stamp.AddMonths(semester == 1 ? -10 : -5) }; Add(policy);
        Add(new GradingCategory { Id = Id("category/horizon/prior/exam/" + semester), PolicyId = policy.Id, Name = "Exam", NormalizedName = "EXAM", WeightPercent = 40 });
        Add(new GradingCategory { Id = Id("category/horizon/prior/project/" + semester), PolicyId = policy.Id, Name = "Project", NormalizedName = "PROJECT", WeightPercent = 60 });
    }
    await db.SaveChangesAsync();
    for (byte semester = 1; semester <= 2; semester++)
    {
        var assessment = new ExamAssessment { Id = Id("exam/horizon/prior/" + semester), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SemesterNumber = semester, SectionId = priorSection.Id, SubjectId = Id("subject/horizon"), AssignmentId = Id("assignment/horizon/prior"), SchoolTeacherId = Id("link/horizon.teacher1"), PolicyId = Id("policy/horizon/prior/" + semester), CategoryId = Id("category/horizon/prior/exam/" + semester), Title = semester == 1 ? "Patterns and fractions / الأنماط والكسور" : "Equations / المعادلات", MaximumScore = 100, ScheduledAt = now.AddMonths(semester == 1 ? -10 : -6), State = "Published", CreatedById = Id("user/horizon.teacher1"), CreatedAt = stamp.AddMonths(semester == 1 ? -10 : -6), UpdatedAt = stamp.AddMonths(semester == 1 ? -10 : -6), PublishedAt = stamp.AddMonths(semester == 1 ? -10 : -6) }; Add(assessment);
        for (var studentNumber = 1; studentNumber <= 3; studentNumber++)
        {
            var enrollmentId = studentNumber == 1 ? priorEnrollment.Id : Id("enrollment/horizon/prior/" + studentNumber);
            var placementId = studentNumber == 1 ? priorPlacement.Id : Id("placement/horizon/prior/" + studentNumber);
            var mark = new ExamMark { Id = Id("mark/horizon/prior/" + semester + "/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, AssessmentId = assessment.Id, SectionId = priorSection.Id, EnrollmentId = enrollmentId, PlacementId = placementId, State = "Recorded", Score = 72 + studentNumber * 5 + semester, UpdatedById = Id("user/horizon.teacher1"), UpdatedAt = stamp.AddMonths(semester == 1 ? -10 : -6) }; Add(mark);
            Add(new ExamMarkAudit { Id = Id("mark/audit/horizon/prior/" + semester + "/" + studentNumber), MarkId = mark.Id, Revision = 1, ActorId = Id("user/horizon.teacher1"), ChangedAt = mark.UpdatedAt, Action = "Recorded", NewState = "Recorded", NewScore = mark.Score });
            var card = new SemesterReportCard { Id = Id("report/horizon/prior/" + semester + "/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SemesterNumber = semester, EnrollmentId = enrollmentId, VersionNumber = 1, PublishedById = Id("user/horizon.manager"), PublishedAt = stamp.AddMonths(semester == 1 ? -9 : -5) }; Add(card);
            Add(new SemesterReportSubject { Id = Id("report/subject/horizon/prior/" + semester + "/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, SemesterNumber = semester, ReportCardId = card.Id, SubjectId = Id("subject/horizon"), PolicyId = assessment.PolicyId, SubjectName = "Mathematics / الرياضيات", Percentage = mark.Score!.Value });
        }
    }
    await db.SaveChangesAsync();
    for (var studentNumber = 1; studentNumber <= 3; studentNumber++)
    {
        var card = new AnnualReportCard { Id = Id("annual/horizon/prior/" + studentNumber), SchoolId = Id("school/horizon"), AcademicYearId = priorYear.Id, EnrollmentId = studentNumber == 1 ? priorEnrollment.Id : Id("enrollment/horizon/prior/" + studentNumber), VersionNumber = 1, Semester1CardId = Id("report/horizon/prior/1/" + studentNumber), Semester2CardId = Id("report/horizon/prior/2/" + studentNumber), PublishedById = Id("user/horizon.manager"), PublishedAt = stamp.AddMonths(-4) }; Add(card);
        Add(new AnnualReportSubject { Id = Id("annual/subject/horizon/prior/" + studentNumber), SchoolId = card.SchoolId, AcademicYearId = card.AcademicYearId, ReportCardId = card.Id, SubjectId = Id("subject/horizon"), SubjectName = "Mathematics / الرياضيات", Semester1Percentage = 72 + studentNumber * 5 + 1, Semester2Percentage = 72 + studentNumber * 5 + 2, AnnualPercentage = 72 + studentNumber * 5 + 1.5m });
    }
    await db.SaveChangesAsync();
    foreach (var key in new[] { "cedar", "horizon" })
    {
        var school = Id("school/" + key); var year = Id("year/" + key); var section = Id("section/" + key); var subject = Id("subject/" + key); var teacher = Id("user/" + key + ".teacher1");
        var channel = new EducationalChannel { Id = Id("channel/" + key), SchoolId = school, AcademicYearId = year, SubjectId = subject, OwnerUserId = teacher, Kind = "School", NameEn = "Mathematics studio", NameAr = "مختبر الرياضيات", DescriptionEn = "Explore patterns and solve problems together.", DescriptionAr = "نستكشف الأنماط ونحل المسائل معًا.", SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(section.ToString()))), IsPrivate = true, CreatedAt = now, UpdatedAt = now }; Add(channel);
        await db.SaveChangesAsync();
        Add(new ChannelSection { ChannelId = channel.Id, SchoolId = school, AcademicYearId = year, SectionId = section, SubjectId = subject });
        await db.SaveChangesAsync();
        Add(new ChannelMembership { ChannelId = channel.Id, UserId = teacher, JoinedAt = now });
        for (var s = 1; s <= (key == "cedar" ? 7 : 6); s++) if ((s - 1) % (key == "cedar" ? 2 : 3) == 0) Add(new ChannelMembership { ChannelId = channel.Id, UserId = Id("user/" + key + ".student" + s), JoinedAt = now });
        Add(new ChannelPost { Id = Id("post/" + key), ChannelId = channel.Id, AuthorId = teacher, Kind = "Lesson", Title = "Patterns / الأنماط", Body = "Find the next term in 2, 4, 6. أوجد الحد التالي في النمط ٢، ٤، ٦ وفسّر إجابتك.", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new ChannelPost { Id = Id("post/notice/" + key), ChannelId = channel.Id, AuthorId = teacher, Kind = "Announcement", Title = "Math studio schedule / موعد مختبر الرياضيات", Body = "Bring your workbook on Monday. أحضر دفتر التمارين يوم الاثنين.", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new ChannelPost { Id = Id("post/question/" + key), ChannelId = channel.Id, AuthorId = teacher, Kind = "Post", Title = "Think and explain / فكّر واشرح", Body = "Which pattern grows faster and why? أي النمطين ينمو أسرع ولماذا؟", CreatedAt = stamp, UpdatedAt = stamp });
        var pdf = SimplePdf("ORBIT demo: compare 1/2 and 2/3 using fraction strips.");
        Add(new ChannelPostFile { Id = Id("post/file/" + key), PostId = Id("post/" + key), DisplayName = "fraction-strips.pdf", ContentType = "application/pdf", Size = pdf.Length, Content = pdf, UploadedAt = stamp });
        Add(new LessonPlan { Id = Id("plan/" + key), TeacherId = teacher, TeachingAssignmentId = Id("assignment/" + key), Title = "Patterns / الأنماط", Subject = "Mathematics", Topic = "Number patterns", GradeLevel = key == "cedar" ? "5" : "7", DurationMinutes = 45, Objectives = "Explain a number pattern. وصف نمط عددي.", Strategies = "Pair discussion", Activities = "Compare sequences and justify the rule. قارن المتتاليات واشرح القاعدة.", Status = "Ready", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new LessonPlanResource { Id = Id("plan/resource/" + key), LessonPlanId = Id("plan/" + key), DisplayName = "fraction-strips.pdf", ContentType = "application/pdf", Size = pdf.Length, Content = pdf, UploadedAt = stamp });
        Add(new LessonPlanTemplate { Id = Id("template/" + key), TeacherId = teacher, Name = "Bilingual inquiry / استقصاء ثنائي اللغة", Title = "Patterns / الأنماط", Subject = "Mathematics", Topic = "Number patterns", GradeLevel = key == "cedar" ? "5" : "7", DurationMinutes = 45, Objectives = "Explain a pattern / وصف نمط", Strategies = "Pair discussion", Activities = "Explore, explain and compare / استكشف واشرح وقارن", UpdatedAt = stamp });
        Add(new LessonPlanShare { Id = Id("share/" + key), LessonPlanId = Id("plan/" + key), ChannelId = channel.Id, SharedById = teacher, SharedAt = stamp });
        var task = new EducationalAssignment { Id = Id("education/" + key), SchoolId = school, AcademicYearId = year, ChannelId = channel.Id, SubjectId = subject, CreatedById = teacher, Title = "Pattern investigation / استقصاء الأنماط", Instructions = "Write a rule for 2, 4, 6, 8 and predict the next two values. اكتب قاعدة النمط ٢، ٤، ٦، ٨ وتنبأ بالحدّين التاليين مع التبرير.", Status = "Published", MaximumScore = 20, DueAt = stamp.AddDays(14), CreatedAt = stamp, UpdatedAt = stamp, PublishedAt = stamp }; Add(task);
        Add(new AssignmentSection { AssignmentId = task.Id, ChannelId = channel.Id, SectionId = section });
        var draft = new EducationalAssignment { Id = Id("education/draft/" + key), SchoolId = school, AcademicYearId = year, ChannelId = channel.Id, SubjectId = subject, CreatedById = teacher, Title = "Pattern reflection / تأمل الأنماط", Instructions = "Describe two patterns and a question for classmates. صف نمطين واكتب سؤالًا لزملائك.", Status = "Draft", MaximumScore = 20, DueAt = stamp.AddDays(30), CreatedAt = stamp, UpdatedAt = stamp }; Add(draft);
        Add(new AssignmentSection { AssignmentId = draft.Id, ChannelId = channel.Id, SectionId = section });
        var closed = new EducationalAssignment { Id = Id("education/closed/" + key), SchoolId = school, AcademicYearId = year, ChannelId = channel.Id, SubjectId = subject, CreatedById = teacher, Title = "Completed number puzzle / لغز الأعداد المنجز", Instructions = "Explain how you found a missing number in a sequence. اشرح كيف وجدت العدد المفقود في متتالية.", Status = "Closed", MaximumScore = 20, DueAt = stamp.AddDays(-7), CreatedAt = stamp.AddDays(-21), UpdatedAt = stamp.AddDays(-1), PublishedAt = stamp.AddDays(-20), ClosedAt = stamp.AddDays(-1) }; Add(closed);
        Add(new AssignmentSection { AssignmentId = closed.Id, ChannelId = channel.Id, SectionId = section });
        var studentId = Id("student/" + key + ".student1");
        var submission = new AssignmentSubmission { Id = Id("submission/" + key), AssignmentId = task.Id, SchoolId = school, AcademicYearId = year, StudentId = studentId, Text = "The rule adds 2 each time; next values are 10 and 12. القاعدة إضافة ٢؛ العددان التاليان ١٠ و١٢.", SubmittedAt = stamp, UpdatedAt = stamp }; Add(submission);
        Add(new SubmissionAttachment { Id = Id("submission/file/" + key), SubmissionId = submission.Id, StudentId = studentId, DisplayName = "fraction-explanation.pdf", ContentType = "application/pdf", Size = pdf.Length, Content = pdf });
        Add(new AssignmentEvaluation { Id = Id("evaluation/" + key), SubmissionId = submission.Id, EvaluatorId = teacher, Score = 19, Feedback = "Clear reasoning / تفسير واضح", State = "Published", CreatedAt = stamp, UpdatedAt = stamp, ReleasedAt = stamp });
        var closedSubmission = new AssignmentSubmission { Id = Id("submission/closed/" + key), AssignmentId = closed.Id, SchoolId = school, AcademicYearId = year, StudentId = studentId, Text = "I added three each step. أضفت ثلاثة في كل خطوة.", SubmittedAt = stamp.AddDays(-10), UpdatedAt = stamp.AddDays(-10) }; Add(closedSubmission);
        Add(new AssignmentEvaluation { Id = Id("evaluation/closed/" + key), SubmissionId = closedSubmission.Id, EvaluatorId = teacher, Score = 17, Feedback = "A complete explanation / شرح مكتمل", State = "Published", CreatedAt = stamp.AddDays(-9), UpdatedAt = stamp.AddDays(-8), ReleasedAt = stamp.AddDays(-8) });
        Add(new OrbitNotification { Id = Id("notification/" + key), RecipientId = Id("user/" + key + ".student1"), SchoolId = school, Category = "Academic", EventKey = "demo-assignment-" + key, Message = "Your pattern assignment is ready / واجب الأنماط جاهز", CreatedAt = stamp });
    }
    await db.SaveChangesAsync();
    // Each additional teacher gets a real class, channel, plan and assignment.
    foreach (var key in new[] { "cedar", "horizon" })
    for (var t = 2; t <= (key == "cedar" ? 2 : 3); t++)
    {
        var suffix = key + "/" + t; var school = Id("school/" + key); var year = Id("year/" + key);
        var section = Id("section/" + suffix); var subject = Id("subject/" + key); var teacher = Id("user/" + key + ".teacher" + t);
        var channel = new EducationalChannel { Id = Id("channel/" + suffix), SchoolId = school, AcademicYearId = year, SubjectId = subject, OwnerUserId = teacher, Kind = "School", NameEn = "Math workshop " + t, NameAr = "ورشة الرياضيات " + t, DescriptionEn = "Practice with evidence and discussion.", DescriptionAr = "نتدرب بالحجة والمناقشة.", SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(section.ToString()))), IsPrivate = true, CreatedAt = now, UpdatedAt = now }; Add(channel);
        await db.SaveChangesAsync();
        Add(new ChannelSection { ChannelId = channel.Id, SchoolId = school, AcademicYearId = year, SectionId = section, SubjectId = subject });
        await db.SaveChangesAsync();
        Add(new ChannelMembership { ChannelId = channel.Id, UserId = teacher, JoinedAt = now });
        for (var s = t; s <= (key == "cedar" ? 7 : 6); s += key == "cedar" ? 2 : 3) Add(new ChannelMembership { ChannelId = channel.Id, UserId = Id("user/" + key + ".student" + s), JoinedAt = now });
        Add(new ChannelPost { Id = Id("post/" + suffix), ChannelId = channel.Id, AuthorId = teacher, Kind = "Lesson", Title = "Fractions / الكسور", Body = "Compare 1/2 and 2/3 with a diagram. قارن النصف والثلثين برسم توضيحي.", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new LessonPlan { Id = Id("plan/" + suffix), TeacherId = teacher, TeachingAssignmentId = Id("assignment/" + suffix), Title = "Fraction models / نماذج الكسور", Subject = "Mathematics", Topic = "Fractions", GradeLevel = key == "cedar" ? "5" : "7", DurationMinutes = 45, Objectives = "Compare fractions using models. مقارنة الكسور باستخدام النماذج.", Strategies = "Small group exploration", Activities = "Draw and compare fraction strips. ارسم شرائط الكسور وقارنها.", Status = "Ready", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new LessonPlanShare { Id = Id("share/" + suffix), LessonPlanId = Id("plan/" + suffix), ChannelId = channel.Id, SharedById = teacher, SharedAt = stamp });
        var task = new EducationalAssignment { Id = Id("education/" + suffix), SchoolId = school, AcademicYearId = year, ChannelId = channel.Id, SubjectId = subject, CreatedById = teacher, Title = "Fraction explanation / تفسير الكسور", Instructions = "Draw a model for one half and two thirds, then explain which is larger. ارسم نموذجًا للنصف والثلثين ثم اشرح أيهما أكبر ولماذا.", Status = "Published", MaximumScore = 20, DueAt = stamp.AddDays(14), CreatedAt = stamp, UpdatedAt = stamp, PublishedAt = stamp }; Add(task);
        Add(new AssignmentSection { AssignmentId = task.Id, ChannelId = channel.Id, SectionId = section });
        var submission = new AssignmentSubmission { Id = Id("submission/" + suffix), AssignmentId = task.Id, SchoolId = school, AcademicYearId = year, StudentId = Id("student/" + key + ".student" + t), Text = "Two thirds is larger because 4/6 exceeds 3/6. الثلثان أكبر لأن ٤/٦ أكبر من ٣/٦.", SubmittedAt = stamp, UpdatedAt = stamp }; Add(submission);
        Add(new AssignmentEvaluation { Id = Id("evaluation/" + suffix), SubmissionId = submission.Id, EvaluatorId = teacher, Score = 18, Feedback = "Good visual evidence / تمثيل بصري جيد", State = "Published", CreatedAt = stamp, UpdatedAt = stamp, ReleasedAt = stamp });
    }
    await db.SaveChangesAsync();
    var independent = new EducationalChannel { Id = Id("channel/independent"), OwnerUserId = Id("user/horizon.teacher1"), Kind = "Independent", NameEn = "Science questions across schools", NameAr = "أسئلة العلوم بين المدارس", DescriptionEn = "Public fictional inquiry examples for older learners.", DescriptionAr = "أمثلة استقصاء عامة وخيالية للمتعلمين الكبار.", StandaloneSubjectId = catalogSubjects["PHYSICS"].Id, IsPrivate = false, CreatedAt = now, UpdatedAt = now }; Add(independent);
    await db.SaveChangesAsync();
    foreach (var userId in new[] { Id("user/horizon.teacher1"), Id("user/horizon.student1"), Id("user/cedar.student1") }) Add(new ChannelMembership { ChannelId = independent.Id, UserId = userId, JoinedAt = now });
    foreach (var (suffix, kind, title, body) in new[] { ("welcome", "Announcement", "Welcome / أهلاً", "Ask a scientific question and explain your evidence. اطرح سؤالًا علميًا واشرح دليلك."), ("motion", "Lesson", "Motion / الحركة", "A force can change motion. القوة قد تغير الحركة."), ("question", "Post", "Investigate / استقصِ", "What changes when a ball rolls on two surfaces? ماذا يتغير عند دحرجة كرة على سطحين؟") })
        Add(new ChannelPost { Id = Id("post/independent/" + suffix), ChannelId = independent.Id, AuthorId = Id("user/horizon.teacher1"), Kind = kind, Title = title, Body = body, CreatedAt = stamp, UpdatedAt = stamp });
    await db.SaveChangesAsync();
    foreach (var (key, plan, ownerKind, ownerId, active, expired) in new[] { ("cedar", "school-starter", "School", Id("school/cedar"), false, false), ("horizon", "school-pro", "School", Id("school/horizon"), true, false), ("teacher-pro", "teacher-pro", "Teacher", Id("user/horizon.teacher1"), true, false), ("teacher-expired", "teacher-pro", "Teacher", Id("user/horizon.teacher2"), false, true) })
        Add(new OrbitSubscription { Id = Id("subscription/" + key), OwnerKind = ownerKind, SchoolId = ownerKind == "School" ? ownerId : null, TeacherUserId = ownerKind == "Teacher" ? ownerId : null, PlanId = plan, ProActivatedAt = active || expired ? stamp.AddDays(-30) : null, ProExpiresAt = active ? stamp.AddDays(180) : expired ? stamp.AddDays(-1) : null, CreatedAt = stamp, UpdatedAt = stamp });
    await db.SaveChangesAsync();
    foreach (var (key, action, previous, current, previousExpiry, currentExpiry) in new[] { ("horizon", "Activate", "school-starter", "school-pro", (DateTimeOffset?)null, (DateTimeOffset?)stamp.AddDays(180)), ("teacher-pro", "Extend", "teacher-pro", "teacher-pro", (DateTimeOffset?)stamp.AddDays(30), (DateTimeOffset?)stamp.AddDays(180)), ("teacher-expired", "Activate", "teacher-free", "teacher-pro", (DateTimeOffset?)null, (DateTimeOffset?)stamp.AddDays(-1)) })
        Add(new SubscriptionAdminAudit { Id = Id("subscription/audit/" + key), SubscriptionId = Id("subscription/" + key), AdminId = first, Action = action, Reason = "Fictional demonstration subscription history", PreviousPlanId = previous, NewPlanId = current, PreviousProExpiresAt = previousExpiry, NewProExpiresAt = currentExpiry, OccurredAt = stamp.AddDays(-30) });
    foreach (var key in new[] { "cedar", "horizon" })
        Add(new SubscriptionUsageEvent { Id = Id("subscription/usage/assignment/" + key), SubscriptionId = Id("subscription/" + key), ActorUserId = Id("user/" + key + ".teacher1"), ResourceKind = "Assignment", ResourceId = Id("education/" + key), PeriodStart = new DateOnly(2026, 12, 1), CountedAt = stamp });
    Add(new SubscriptionUsageEvent { Id = Id("subscription/usage/lesson/independent"), SubscriptionId = Id("subscription/teacher-pro"), ActorUserId = Id("user/horizon.teacher1"), ResourceKind = "Lesson", ResourceId = Id("post/independent/motion"), PeriodStart = new DateOnly(2026, 12, 1), CountedAt = stamp });
    await db.SaveChangesAsync();
    foreach (var key in new[] { "cedar", "horizon" })
    {
        var school = Id("school/" + key); var year = Id("year/" + key); var section = Id("section/" + key);
        var teacher = Id("user/" + key + ".teacher1"); var manager = Id("user/" + key + ".manager");
        var student = Id("user/" + key + ".student1"); var studentRecord = Id("student/" + key + ".student1");
        var assignment = Id("assignment/" + key); var schoolTeacher = Id("link/" + key + ".teacher1"); var subject = Id("subject/" + key);
        var enrollment = Id("enrollment/" + key + ".student1"); var placement = Id("placement/" + key + ".student1");
        var revision = new TimetableRevision { Id = Id("timetable/" + key), SchoolId = school, AcademicYearId = year, SectionId = section, SavedById = manager, SavedAt = now, Published = true, Current = true }; Add(revision);
        var cell = new TimetableCell { Id = Id("cell/" + key), SchoolId = school, AcademicYearId = year, SectionId = section, RevisionId = revision.Id, AssignmentId = assignment, SubjectId = subject, SchoolTeacherId = schoolTeacher, DayNumber = 0, PeriodNumber = 1, SubjectName = "Mathematics / الرياضيات", TeacherName = key + " teacher 1" }; Add(cell);
        Add(new PublishedTimetableOccupancy { SchoolId = school, AcademicYearId = year, SectionId = section, CellId = cell.Id, SchoolTeacherId = schoolTeacher, DayNumber = 0, PeriodNumber = 1 });
        var policy = new GradingPolicy { Id = Id("policy/" + key), SchoolId = school, AcademicYearId = year, SemesterNumber = 1, VersionNumber = 1, State = "Active", CreatedById = manager, CreatedAt = stamp, ActivatedAt = stamp }; Add(policy);
        var category = new GradingCategory { Id = Id("category/" + key), PolicyId = policy.Id, Name = "Exam", NormalizedName = "EXAM", WeightPercent = 40 }; Add(category);
        Add(new GradingCategory { Id = Id("category/project/" + key), PolicyId = policy.Id, Name = "Project", NormalizedName = "PROJECT", WeightPercent = 60 });
        await db.SaveChangesAsync();
        var assessment = new ExamAssessment { Id = Id("exam/" + key), SchoolId = school, AcademicYearId = year, SemesterNumber = 1, SectionId = section, SubjectId = subject, AssignmentId = assignment, SchoolTeacherId = schoolTeacher, PolicyId = policy.Id, CategoryId = category.Id, Title = "Patterns assessment / تقييم الأنماط", MaximumScore = 20, ScheduledAt = now.AddDays(7), State = "Published", CreatedById = teacher, CreatedAt = stamp, UpdatedAt = stamp, PublishedAt = stamp }; Add(assessment);
        var mark = new ExamMark { Id = Id("mark/" + key), SchoolId = school, AcademicYearId = year, AssessmentId = assessment.Id, SectionId = section, EnrollmentId = enrollment, PlacementId = placement, State = "Recorded", Score = 18, UpdatedById = teacher, UpdatedAt = stamp }; Add(mark);
        Add(new ExamMarkAudit { Id = Id("mark/audit/" + key), MarkId = mark.Id, Revision = 1, ActorId = teacher, ChangedAt = stamp, Action = "Recorded", NewState = "Recorded", NewScore = 18 });
        var card = new SemesterReportCard { Id = Id("report/" + key), SchoolId = school, AcademicYearId = year, SemesterNumber = 1, EnrollmentId = enrollment, VersionNumber = 1, PublishedById = manager, PublishedAt = stamp }; Add(card);
        Add(new SemesterReportSubject { Id = Id("report/subject/" + key), SchoolId = school, AcademicYearId = year, SemesterNumber = 1, ReportCardId = card.Id, SubjectId = subject, PolicyId = policy.Id, SubjectName = "Mathematics / الرياضيات", Percentage = 90 });
        Add(new StudentLearningProgress { UserId = student, TopicKey = key == "cedar" ? "forces-primary" : "forces-secondary", Understood = true, CorrectQuestions = "0", UpdatedAt = stamp });
        Add(new StudentQuizAttempt { Id = Id("quiz/" + key), UserId = student, Answers = "0,1,0", Correct = 3, Score = 100, SubmittedAt = stamp });
        Add(new StudentAchievement { UserId = student, Key = "first-quiz", Xp = 30, AwardedAt = stamp });
        Add(new MonitoringRecord { Id = Id("monitor/" + key), SchoolId = school, AcademicYearId = year, EnrollmentId = enrollment, PlacementId = placement, SectionId = section, SubjectId = subject, CreatedById = teacher, Kind = "Performance", Notes = "Explains the rule clearly / يشرح قاعدة النمط بوضوح", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new ChannelComment { Id = Id("comment/" + key), PostId = Id("post/" + key), AuthorId = student, Body = "I found a pattern! وجدت نمطًا!", CreatedAt = stamp, UpdatedAt = stamp });
        Add(new ChannelPostLike { PostId = Id("post/" + key), UserId = student, CreatedAt = stamp });
        var opportunity = new RecruitmentOpportunity { Id = Id("job/" + key), SchoolId = school, SubjectId = math.Id, Title = "Mathematics teacher / معلم رياضيات", Location = "Amman", Employment = "PartTime", Experience = 2, Grades = key == "cedar" ? "5–6" : "7–9", Skills = "Bilingual classroom teaching", Qualifications = "Teaching degree", Description = "Teach mathematics with inquiry-based activities. تدريس الرياضيات بأنشطة استقصائية.", Status = "Published", CreatedAt = stamp, UpdatedAt = stamp }; Add(opportunity);
        var listing = new ExchangeListing { Id = Id("listing/" + key), SchoolId = school, OwnerId = student, Type = "sale", Category = "book", Condition = "good", Title = "Mathematics practice book / كتاب تمارين الرياضيات", Description = "Fictional gently used workbook / كتاب تدريبات مستعمل بحالة جيدة", Location = "School exchange desk", Contact = "demo-only@exchange.example.test", Quantity = 1, Price = 3, CreatedAt = stamp, UpdatedAt = stamp }; Add(listing);
        await db.SaveChangesAsync();
        var applicant = Id("teacher/" + (key == "cedar" ? "horizon.teacher3" : "cedar.teacher2"));
        var application = new RecruitmentApplication { Id = Id("job/application/" + key), SchoolId = school, OpportunityId = opportunity.Id, TeacherId = applicant, TeacherName = "Demo candidate", Qualification = "B.Ed.", ExperienceYears = 6, SubjectName = "Mathematics", Message = "I would like to discuss bilingual mathematics teaching.", Status = "Shortlisted", CreatedAt = stamp, UpdatedAt = stamp }; Add(application);
        Add(new RecruitmentInterview { Id = Id("job/interview/" + key), SchoolId = school, OpportunityId = opportunity.Id, ApplicationId = application.Id, Status = "Scheduled", Mode = "InPerson", Location = "School office", StartAt = stamp.AddDays(10), EndAt = stamp.AddDays(10).AddMinutes(30), UpdatedAt = stamp });
        Add(new ExchangeRequest { Id = Id("request/" + key), ListingId = listing.Id, RequesterId = Id("user/" + key + ".student2"), Contact = "demo-only@exchange.example.test", Message = "Is this workbook still available? هل الكتاب متاح؟", Status = key == "cedar" ? "Accepted" : "Pending", CreatedAt = stamp, DecidedAt = key == "cedar" ? stamp.AddDays(1) : null });
    }
    await db.SaveChangesAsync();
    var thirdLearner = Id("user/horizon.student2");
    Add(new StudentLearningProgress { UserId = thirdLearner, TopicKey = "energy-secondary", Understood = true, CorrectQuestions = "0,1", UpdatedAt = stamp });
    Add(new StudentQuizAttempt { Id = Id("quiz/horizon/student2"), UserId = thirdLearner, Answers = "0,1,1", Correct = 2, Score = 67, SubmittedAt = stamp });
    Add(new StudentAchievement { UserId = thirdLearner, Key = "lab-explorer", Xp = 20, AwardedAt = stamp });
    await db.SaveChangesAsync();
    var actualTables = rows.GroupBy(x => x.Table).ToDictionary(x => x.Key, x => x.Count());
    var expectedTables = fixturePlan.RootElement.GetProperty("Tables").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetInt32());
    if (rows.Count != fixturePlan.RootElement.GetProperty("Rows").GetInt32() || actualTables.Count != expectedTables.Count || expectedTables.Any(x => !actualTables.TryGetValue(x.Key, out var count) || count != x.Value))
        throw new InvalidOperationException("Fixture plan count drift: " + JsonSerializer.Serialize(new { Rows = rows.Count, Tables = actualTables }));
    if (!SameKeys(rows)) throw new InvalidOperationException("Added row keys differ from the prewritten ownership plan.");
    Crash("before-commit");
    await transaction.CommitAsync();
    Crash("after-commit");
    for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Hash = await OwnedHash(db, rows[i]) ?? throw new InvalidOperationException("Inserted row missing") };
    var manifest = await WriteManifest(manifestPath, m with { State = "complete", Rows = rows }, await File.ReadAllBytesAsync(keyPath), fault);
    Console.WriteLine($"Inserted {rows.Count} owned rows, {names.Length} accounts, four school states. Manifest: {manifestPath}");
}
catch { try { await transaction.RollbackAsync(); } catch { /* Commit may already have completed; the signed journal remains recoverable. */ } throw; }

static async Task<bool> ManifestRowsExist(OrbitIdentityContext db, Manifest manifest)
{
    foreach (var row in manifest.Rows)
    {
        var hash = await OwnedHash(db, row);
        if (hash is null || hash != row.Hash) return false;
    }
    return true;
}

static async Task<int> PresentCount(OrbitIdentityContext db, IReadOnlyList<OwnedRow> rows)
{
    var present = 0;
    foreach (var row in rows) if (await OwnedHash(db, row) is not null) present++;
    return present;
}

static async Task<Manifest> WriteManifest(string path, Manifest manifest, byte[] key, string? fault)
{
    var signed = manifest with { Signature = Sign(manifest, key) };
    var next = path + ".next";
    await using (var output = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
    {
        await JsonSerializer.SerializeAsync(output, signed, new JsonSerializerOptions { WriteIndented = true });
        output.Flush(flushToDisk: true);
    }
    if (fault == "during-manifest") Environment.Exit(97);
    File.Move(next, path, overwrite: true);
    return signed;
}

static async Task<string?> OwnedHash(OrbitIdentityContext db, OwnedRow row)
{
    var type = db.Model.GetEntityTypes().SingleOrDefault(x => x.GetTableName() == row.Table);
    if (type is null) return null;
    var pk = type.FindPrimaryKey()!;
    if (pk.Properties.Count != row.Keys.Length) return null;
    var predicates = new List<string>();
    await using var command = db.Database.GetDbConnection().CreateCommand();
    for (var i = 0; i < pk.Properties.Count; i++)
    {
        predicates.Add($"[{pk.Properties[i].GetColumnName()}]=@p{i}");
        var p = command.CreateParameter(); p.ParameterName = $"@p{i}";
        p.Value = pk.Properties[i].ClrType == typeof(Guid) ? Guid.Parse(row.Keys[i]) : row.Keys[i]; command.Parameters.Add(p);
    }
    command.CommandText = $"SELECT * FROM [dbo].[{row.Table}] WHERE {string.Join(" AND ", predicates)} FOR JSON PATH, WITHOUT_ARRAY_WRAPPER";
    var json = await command.ExecuteScalarAsync() as string;
    return json is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
}

static string Sign(Manifest manifest, byte[] key) => Convert.ToHexString(HMACSHA256.HashData(key, JsonSerializer.SerializeToUtf8Bytes(manifest with { Signature = "" })));
static async Task<string> FileHash(string path)
{
    await using var input = File.OpenRead(path);
    return Convert.ToHexString(await SHA256.HashDataAsync(input));
}

static async Task<string> DatabaseFingerprint(OrbitIdentityContext db)
{
    var names = await db.Database.SqlQueryRaw<string>("SELECT [name] AS [Value] FROM sys.tables WHERE is_ms_shipped=0 ORDER BY [name]").ToListAsync();
    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    foreach (var table in names)
    {
        var keys = await db.Database.SqlQuery<string>($"SELECT c.[name] AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID({"dbo." + table}) AND i.is_primary_key=1 AND ic.key_ordinal>0 ORDER BY ic.key_ordinal").ToListAsync();
        if (keys.Count == 0) throw new InvalidOperationException("Missing primary key: " + table);
        var quoted = "[" + table.Replace("]", "]]", StringComparison.Ordinal) + "]";
        var query = $"SELECT * FROM [dbo].{quoted} ORDER BY {string.Join(",", keys.Select(x => "[" + x.Replace("]", "]]", StringComparison.Ordinal) + "]"))} FOR JSON PATH";
        digest.AppendData(Encoding.UTF8.GetBytes(table + "\n"));
        await using var command = db.Database.GetDbConnection().CreateCommand(); command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) digest.AppendData(Encoding.UTF8.GetBytes(reader.GetString(0)));
        digest.AppendData(new byte[] { 0 });
    }
    return Convert.ToHexString(digest.GetHashAndReset());
}
static byte[] SimplePdf(string line)
{
    var text = line.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
    var stream = $"BT /F1 12 Tf 50 750 Td ({text}) Tj ET";
    var objects = new[] { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>", $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>" };
    var pdf = new StringBuilder("%PDF-1.4\n"); var offsets = new List<int> { 0 };
    for (var i = 0; i < objects.Length; i++) { offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString())); pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n"); }
    var xref = Encoding.ASCII.GetByteCount(pdf.ToString()); pdf.Append("xref\n0 6\n0000000000 65535 f \n");
    foreach (var offset in offsets.Skip(1)) pdf.Append(offset.ToString("D10")).Append(" 00000 n \n");
    pdf.Append("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
    return Encoding.ASCII.GetBytes(pdf.ToString());
}
sealed record OwnedRow(string Table, string[] Keys, string Hash);
sealed record Manifest(string Version, string Server, string Catalog, string State, List<OwnedRow> Rows, string Signature, string RunMarker);
sealed record OwnershipKey(string Table, string[] Keys);
sealed record OwnershipPlan(string Version, List<OwnershipKey> Rows);
