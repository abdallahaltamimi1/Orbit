using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Data;

internal static class SchoolGrowthChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Core school growth is independent of subscription quantity limits");
        await using var scope = world.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        var entitlements = scope.ServiceProvider.GetRequiredService<SubscriptionEntitlements>();
        var yearId = Guid.NewGuid();
        var gradeId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.Set<AcademicYear>().Add(new AcademicYear { Id = yearId, SchoolId = world.SchoolA,
            Name = "2026", NormalizedName = "2026", StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31), Status = "Active", CreatedAt = now, UpdatedAt = now });
        db.Set<Grade>().Add(new Grade { Id = gradeId, SchoolId = world.SchoolA,
            Name = "10", NormalizedName = "10", NumericLevel = 10, CreatedAt = now, UpdatedAt = now });
        db.Set<Section>().Add(new Section { Id = sectionId, SchoolId = world.SchoolA,
            AcademicYearId = yearId, GradeId = gradeId, Name = "A", NormalizedName = "A",
            CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var free = await entitlements.School(world.SchoolA, DateTimeOffset.UtcNow, default);
        Verify.That(free?.Plan.Id == SubscriptionCatalog.SchoolFreeId, "approved school uses the free plan");
        Verify.That(await entitlements.CanAddTeacher(world.SchoolA, default), "free school can add a teacher");
        Verify.That(await entitlements.CanAddStudent(world.SchoolA, yearId, sectionId, default),
            "free school can add a student to its active section");
        Verify.That(await entitlements.CanAddSections(world.SchoolA, yearId,
            free!.Plan.Limits.Classes + 1, default), "sections requested beyond the former plan cap are allowed");
        Verify.That(!await entitlements.CanAddTeacher(world.SchoolPending, default) &&
            !await entitlements.CanAddStudent(world.SchoolPending, yearId, sectionId, default) &&
            !await entitlements.CanAddSections(world.SchoolPending, yearId, 1, default),
            "unapproved school remains blocked");
        Verify.That(!await entitlements.CanAddStudent(world.SchoolB, yearId, sectionId, default) &&
            !await entitlements.CanAddSections(world.SchoolB, yearId, 1, default),
            "another school's year and section remain isolated");
        Verify.That(!await entitlements.CanAddStudent(world.SchoolA, yearId, Guid.NewGuid(), default) &&
            !await entitlements.CanAddSections(world.SchoolA, yearId, 0, default),
            "invalid target and nonpositive section request remain blocked");
    }
}
