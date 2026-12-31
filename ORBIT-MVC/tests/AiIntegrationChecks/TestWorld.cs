using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Commercial;
using Orbit.Web.Data;

/// <summary>
/// Everything the checks share: the safety guard for the isolated database, the dependency-injection container built with
/// the REAL production registration (AddOrbitAiIntegration), and a small fictional school world to test against.
/// </summary>
internal sealed class TestWorld
{
    // The ONLY database these checks may touch. The values are constants on purpose: they cannot be redirected to
    // ORBIT_Development (or any other database) through arguments or environment variables.
    // The AI Core integration branch (2026-12-18) uses its own dedicated instance and catalog, so it never collides with the older
    // ORBIT_AiJopacc_Integration_20261215 catalog (its data file is still on disk) or with another agent's AI check database.
    public const string SqlInstance = @"(localdb)\ORBIT_AiCoreIntegration_20261218";
    private const string BaseName = "ORBIT_AiCoreIntegration_20261218";
    /// <summary>"--part 1" to "--part 5" runs one part of the full suite in its own database on the same dedicated instance, so the parts can run side by side.</summary>
    public static readonly int Part = Environment.GetCommandLineArgs() is var args && Array.IndexOf(args, "--part") is >= 0 and var at && at + 1 < args.Length && args[at + 1] is "1" or "2" or "3" or "4" or "5"
        ? int.Parse(args[at + 1]) : 0;
    private static readonly string Suffix = Part == 0 ? "" : "_Part" + Part;
    public static readonly string DatabaseName = BaseName + Suffix;
    internal static readonly string ConnectionString =
        $"Server={SqlInstance};Database={DatabaseName};Integrated Security=true;TrustServerCertificate=true";

    // The migration upgrade-path checks use their own throw-away database on the SAME dedicated instance, so the main check database
    // is never rolled back (some migrations refuse a rollback on purpose). The checks drop it when they finish.
    public static readonly string UpgradeDatabaseName = DatabaseName + "_Upgrade";
    public static OrbitIdentityContext CreateUpgradeContext() => new(new DbContextOptionsBuilder<OrbitIdentityContext>()
        .UseSqlServer($"Server={SqlInstance};Database={UpgradeDatabaseName};Integrated Security=true;TrustServerCertificate=true").Options);

    // Fictional people. Ids are fixed so failures are easy to read.
    public readonly Guid SchoolA = Guid.NewGuid(), SchoolB = Guid.NewGuid(), SchoolPending = Guid.NewGuid();
    public readonly Guid StudentA = Guid.NewGuid(), StudentB = Guid.NewGuid(), StudentInTwoSchools = Guid.NewGuid(), IndependentStudent = Guid.NewGuid();
    public readonly Guid TeacherA = Guid.NewGuid(), TeacherA2 = Guid.NewGuid(), TeacherInTwoSchools = Guid.NewGuid(), TeacherInactive = Guid.NewGuid(), IndependentTeacher = Guid.NewGuid();
    public readonly Guid SchoolAdminA = Guid.NewGuid(), SchoolAdminPending = Guid.NewGuid(), PlatformAdmin = Guid.NewGuid();
    // Phase 5.2.4: a manager of school B, one who manages BOTH schools (ambiguous), and one who was removed from school A.
    public readonly Guid SchoolAdminB = Guid.NewGuid(), SchoolAdminBoth = Guid.NewGuid(), SchoolAdminRemoved = Guid.NewGuid();
    public readonly Guid SuspendedAdmin = Guid.NewGuid();

    // Uploads are written here while a job waits (a throw-away folder, never inside the repository).
    public static readonly string UploadFolder = @"C:\Projects\ORBIT-Verification\phase529\phase3-check-uploads" + Suffix;
    public static readonly string OriginalFolder = @"C:\Projects\ORBIT-Verification\phase529\phase3-check-originals" + Suffix;

    public ServiceProvider Services { get; private set; } = null!;

    /// <summary>Builds the container exactly like Program.cs does (AddOrbitAiIntegration) on top of the isolated database.</summary>
    public static ServiceProvider BuildServices(bool? aiEnabled, Dictionary<string, string?>? extraSettings = null, Action<IServiceCollection>? customize = null)
    {
        var settings = new Dictionary<string, string?> { ["Orbit:Ai:Ingestion:UploadDirectory"] = UploadFolder,
            ["Orbit:Ai:Ingestion:OriginalDirectory"] = OriginalFolder };
        if (aiEnabled is not null) settings["Orbit:Ai:Enabled"] = aiEnabled.Value ? "true" : "false";
        foreach (var (key, value) in extraSettings ?? []) settings[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();   // the real web host registers it; the controller needs IStringLocalizer
        services.AddHttpContextAccessor();
        services.AddScoped<PublicationClock>();
        services.AddScoped<SubscriptionEntitlements>();
        services.AddScoped<NotificationWriter>();   // sharing a lesson tells the class
        var environment = new TestEnvironment();
        services.AddSingleton<IWebHostEnvironment>(environment);   // the real web host provides this
        services.AddSingleton<IConfiguration>(configuration);   // the real web host registers this automatically
        services.AddDbContext<OrbitIdentityContext>(options => options.UseSqlServer(ConnectionString));
        services.AddOrbitCommercialSystem(configuration, environment);
        services.AddOrbitAiIntegration(configuration);
        customize?.Invoke(services);   // a check may replace a service (for example the model) before the container is built
        // validateScopes catches the classic mistake of a long-lived (singleton) service holding a per-request one.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>Verifies we are connected to the isolated database, recreates it from the real migration chain, and seeds the people.</summary>
    public async Task PrepareAsync()
    {
        await using (var probe = new SqlConnection(ConnectionString.Replace("Database=" + DatabaseName, "Database=master")))
        {
            await probe.OpenAsync();
            await using var command = probe.CreateCommand();
            // LocalDB reports a generated instance name, so identity is checked by content instead: this dedicated instance
            // may hold NO database except (possibly) our own. Any other user database means "wrong server": stop.
            command.CommandText = "SELECT name FROM sys.databases WHERE database_id > 4 AND name <> @base AND name <> @base + '_Upgrade' AND name NOT LIKE @base + '[_]Part[1-5]%'";
            command.Parameters.AddWithValue("@base", BaseName);
            var strangers = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync()) strangers.Add(reader.GetString(0));
            if (strangers.Count > 0)
                throw new InvalidOperationException($"Refusing to run: the SQL instance also holds other databases ({string.Join(", ", strangers)}).");
        }

        Services = BuildServices(aiEnabled: true);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        if (db.Database.GetDbConnection().Database != DatabaseName)
            throw new InvalidOperationException("Refusing to run: the DbContext does not point at the isolated database.");

        await db.Database.EnsureDeletedAsync();   // safe: instance and database name were verified just above
        await db.Database.MigrateAsync();          // applies the complete migration chain, including Phase52AiStorage
        await SeedPeopleAsync(db);
    }

    private async Task SeedPeopleAsync(OrbitIdentityContext db)
    {
        db.Set<School>().AddRange(School("School A", SchoolA, "Approved"), School("School B", SchoolB, "Approved"),
            School("School Pending", SchoolPending, "Pending"));
        foreach (var id in new[] { StudentA, StudentB, StudentInTwoSchools, IndependentStudent, TeacherA, TeacherA2, TeacherInTwoSchools, TeacherInactive, IndependentTeacher,
                     SchoolAdminA, SchoolAdminPending, PlatformAdmin, SuspendedAdmin, SchoolAdminB, SchoolAdminBoth, SchoolAdminRemoved })
            db.Users.Add(new OrbitUser
            {
                Id = id, UserName = $"u{id:N}", NormalizedUserName = $"U{id:N}", Email = $"{id:N}@example.test",
                NormalizedEmail = $"{id:N}@EXAMPLE.TEST", DisplayName = "Test user", SecurityStamp = Guid.NewGuid().ToString("N"),
                ConcurrencyStamp = Guid.NewGuid().ToString("N")
            });
        await db.SaveChangesAsync();

        // The Admin and School roles matter for the server-side access checks (the other roles are claims in these tests).
        var adminRole = new IdentityRole<Guid>("Admin") { Id = Guid.NewGuid(), NormalizedName = "ADMIN", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
        var schoolRole = new IdentityRole<Guid>("School") { Id = Guid.NewGuid(), NormalizedName = "SCHOOL", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
        var teacherRole = new IdentityRole<Guid>("Teacher") { Id = Guid.NewGuid(), NormalizedName = "TEACHER", ConcurrencyStamp = Guid.NewGuid().ToString("N") };
        db.Roles.AddRange(adminRole, schoolRole, teacherRole);
        db.UserRoles.AddRange(new IdentityUserRole<Guid> { UserId = PlatformAdmin, RoleId = adminRole.Id },
            new IdentityUserRole<Guid> { UserId = SuspendedAdmin, RoleId = adminRole.Id },
            new IdentityUserRole<Guid> { UserId = SchoolAdminA, RoleId = schoolRole.Id },
            new IdentityUserRole<Guid> { UserId = SchoolAdminB, RoleId = schoolRole.Id },
            new IdentityUserRole<Guid> { UserId = SchoolAdminBoth, RoleId = schoolRole.Id },
            new IdentityUserRole<Guid> { UserId = SchoolAdminRemoved, RoleId = schoolRole.Id },
            new IdentityUserRole<Guid> { UserId = TeacherA, RoleId = teacherRole.Id },
            new IdentityUserRole<Guid> { UserId = TeacherA2, RoleId = teacherRole.Id },
            new IdentityUserRole<Guid> { UserId = TeacherInTwoSchools, RoleId = teacherRole.Id },
            new IdentityUserRole<Guid> { UserId = IndependentTeacher, RoleId = teacherRole.Id });
        (await db.Users.SingleAsync(x => x.Id == SuspendedAdmin)).AccountStatus = "Suspended";
        await db.SaveChangesAsync();

        // Students: StudentA in school A, StudentB in school B, one student enrolled in both schools (ambiguous).
        await AddStudentAsync(db, StudentA, SchoolA);
        await AddStudentAsync(db, StudentB, SchoolB);
        await AddStudentAsync(db, StudentInTwoSchools, SchoolA, SchoolB);
        await AddStudentAsync(db, IndependentStudent);
        // Teachers: two in school A, one in both schools, one whose roster entry is inactive.
        await AddTeacherAsync(db, TeacherA, "Active", SchoolA);
        await AddTeacherAsync(db, TeacherA2, "Active", SchoolA);
        await AddTeacherAsync(db, TeacherInTwoSchools, "Active", SchoolA, SchoolB);
        await AddTeacherAsync(db, TeacherInactive, "Inactive", SchoolA);
        await AddTeacherAsync(db, IndependentTeacher, "Active");
        // School managers: one for approved school A, one for a school that is still pending approval.
        db.Set<SchoolMembership>().AddRange(Manager(SchoolAdminA, SchoolA), Manager(SchoolAdminPending, SchoolPending),
            Manager(SchoolAdminB, SchoolB), Manager(SchoolAdminBoth, SchoolA), Manager(SchoolAdminBoth, SchoolB));
        // A manager whose membership has ended (removed from the school) must lose access at once.
        var removed = Manager(SchoolAdminRemoved, SchoolA);
        removed.Status = "Removed";
        removed.EndedAt = DateTime.UtcNow;
        db.Set<SchoolMembership>().Add(removed);
        await db.SaveChangesAsync();
    }

    private static School School(string name, Guid id, string status) => new()
    {
        Id = id, Name = name, NormalizedName = name.ToUpperInvariant(), Type = "Public", Location = "Amman", Contact = "contact", Status = status
    };

    private static SchoolMembership Manager(Guid userId, Guid schoolId) => new()
    {
        SchoolId = schoolId, UserId = userId, MembershipRole = "Manager", Status = "Active", JoinedAt = DateTime.UtcNow
    };

    private static async Task AddStudentAsync(OrbitIdentityContext db, Guid userId, params Guid[] schools)
    {
        var record = new StudentRecord { Id = Guid.NewGuid(), UserId = userId, FullName = "Student" };
        db.Set<StudentRecord>().Add(record);
        foreach (var schoolId in schools)
            db.Set<SchoolStudent>().Add(new SchoolStudent
            {
                SchoolId = schoolId, StudentId = record.Id, StudentCode = "S" + userId.ToString("N")[..6],
                NormalizedCode = "S" + userId.ToString("N")[..6], Status = "Enrolled"
            });
        await db.SaveChangesAsync();
    }

    private static async Task AddTeacherAsync(OrbitIdentityContext db, Guid userId, string status, params Guid[] schools)
    {
        var record = new TeacherRecord { Id = Guid.NewGuid(), UserId = userId, FullName = "Teacher" };
        db.Set<TeacherRecord>().Add(record);
        foreach (var schoolId in schools)
            db.Set<SchoolTeacher>().Add(new SchoolTeacher { SchoolId = schoolId, TeacherId = record.Id, Status = status });
        await db.SaveChangesAsync();
    }

    /// <summary>Empties the AI tables so every check starts from a clean slate. Only ever runs on the verified isolated database.</summary>
    public async Task ResetAiTablesAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM ai.AiJobs; DELETE FROM ai.LearningQuizAttempts; DELETE FROM ai.ChatConversations;
            UPDATE ai.CurriculumNodes SET ExtractionId = NULL; DELETE FROM ai.CurriculumExtractions;
            DELETE FROM ai.SchoolMaterialSections; DELETE FROM ai.SchoolMaterials; DELETE FROM ai.SchoolMaterialSettings;
            DELETE FROM ai.TeacherStudioDrafts; DELETE FROM ai.LearningSessions; DELETE FROM ai.KnowledgeChunks; DELETE FROM ai.OriginalDocuments; DELETE FROM ai.IngestionJobs; DELETE FROM ai.SourceVersions; DELETE FROM ai.KnowledgeSources;
            DELETE FROM ai.CurriculumNodes; DELETE FROM ai.QuotaRules; DELETE FROM ai.AdminAudit;
            DELETE FROM ai.UsageLog; UPDATE ai.StoreRevision SET Revision = 0;
            UPDATE ai.FeatureSwitches SET IsEnabled = 0, UpdatedByUserId = NULL;
            """);
        if (Directory.Exists(UploadFolder)) Directory.Delete(UploadFolder, recursive: true);
        if (Directory.Exists(OriginalFolder)) Directory.Delete(OriginalFolder, recursive: true);
    }

    // ---- principals exactly as the resolver produces them (lower-case Guid text) ------------------------------------
    public AiPrincipal Student => new(StudentA.ToString(), AiRole.Student, SchoolA.ToString());
    public AiPrincipal Independent => new(IndependentStudent.ToString(), AiRole.Student);
    public AiPrincipal OtherSchoolStudent => new(StudentB.ToString(), AiRole.Student, SchoolB.ToString());
    public AiPrincipal Teacher => new(TeacherA.ToString(), AiRole.Teacher, SchoolA.ToString());
    public AiPrincipal IndependentTeacherPrincipal => new(IndependentTeacher.ToString(), AiRole.Teacher);
    public AiPrincipal OtherTeacher => new(TeacherA2.ToString(), AiRole.Teacher, SchoolA.ToString());
    public AiPrincipal SchoolManager => new(SchoolAdminA.ToString(), AiRole.SchoolAdmin, SchoolA.ToString());
    public AiPrincipal OtherSchoolManager => new(SchoolAdminB.ToString(), AiRole.SchoolAdmin, SchoolB.ToString());
    public AiPrincipal Admin => new(PlatformAdmin.ToString(), AiRole.PlatformAdmin);

    /// <summary>A signed-in user as the web layer sees it: an id claim plus role claims.</summary>
    public static ClaimsPrincipal SignedIn(Guid userId, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test"));
    }
}

/// <summary>The smallest possible web host environment, so services that need IWebHostEnvironment can be built in a console test.</summary>
internal sealed class TestEnvironment : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "AiIntegrationChecks";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "orbit-ai-checks-wwwroot") + Path.DirectorySeparatorChar;
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = Path.GetTempPath();
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
