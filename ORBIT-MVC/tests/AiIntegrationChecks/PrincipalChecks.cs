using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai;

/// <summary>Checks that the signed-in ORBIT user is translated into the right AI principal, and that doubtful cases fail closed.</summary>
internal static class PrincipalChecks
{
    public static async Task RunAsync(TestWorld w)
    {
        Verify.Section("Principal resolver: ORBIT identity -> AI principal");

        Verify.That(await ResolveAsync(w, TestWorld.SignedIn(w.StudentA, "Student")) == w.Student,
            "student: role Student and the school of the enrolled roster");
        Verify.That(await ResolveAsync(w, TestWorld.SignedIn(w.TeacherA, "Teacher")) == w.Teacher,
            "teacher: role Teacher and the school of the active roster");
        Verify.That(await ResolveAsync(w, TestWorld.SignedIn(w.SchoolAdminA, "School")) == w.SchoolManager,
            "school administrator: role SchoolAdmin and the managed school");
        Verify.That(await ResolveAsync(w, TestWorld.SignedIn(w.PlatformAdmin, "Admin")) == w.Admin,
            "platform admin: role PlatformAdmin, no school");

        Verify.Section("Principal resolver: doubtful cases give LESS access, never more");
        Verify.That((await ResolveAsync(w, new System.Security.Claims.ClaimsPrincipal())).Role == AiRole.Anonymous,
            "a visitor who is not signed in becomes Anonymous");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.StudentA, "Moderator"))).Role == AiRole.Anonymous,
            "an unknown role becomes Anonymous");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.StudentA))).Role == AiRole.Anonymous,
            "a user with no role becomes Anonymous");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.StudentA, "Student", "Admin"))).Role == AiRole.Anonymous,
            "a user with two ORBIT roles becomes Anonymous (no accidental privilege)");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.StudentInTwoSchools, "Student"))) is { Role: AiRole.Student, SchoolId: null },
            "a student enrolled in two schools gets no school, so no school material");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.TeacherInTwoSchools, "Teacher"))) is { Role: AiRole.Teacher, SchoolId: null },
            "a teacher on two school rosters gets no school (ambiguous)");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.TeacherInactive, "Teacher"))) is { Role: AiRole.Teacher, SchoolId: null },
            "a teacher whose roster entry is inactive gets no school");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.SchoolAdminPending, "School"))) is { Role: AiRole.SchoolAdmin, SchoolId: null },
            "a manager of a school that is not approved yet gets no school");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(w.TeacherA, "Student"))) is { Role: AiRole.Student, SchoolId: null },
            "a role claim does not borrow another person's roster: a 'Student' with a teacher record has no student school");
        Verify.That((await ResolveAsync(w, TestWorld.SignedIn(Guid.NewGuid(), "Student"))) is { Role: AiRole.Student, SchoolId: null },
            "an unknown user id gets no school");
    }

    private static async Task<AiPrincipal> ResolveAsync(TestWorld w, System.Security.Claims.ClaimsPrincipal user)
    {
        await using var scope = w.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(user);
    }
}
