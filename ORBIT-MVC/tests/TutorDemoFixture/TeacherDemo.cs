using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

/// <summary>The invented school of the teacher lesson trial: one teacher, two physics classes with a channel each, and one student in the Arabic class.</summary>
internal static class TeacherDemo
{
    public static async Task<OrbitUser> CreateAsync(OrbitIdentityContext db, UserManager<OrbitUser> users, Guid studentUserId, Guid reviewerId, string password)
    {
        var now = DateTime.UtcNow;
        var user = new OrbitUser { Id = Guid.NewGuid(), UserName = "lesson-demo-teacher@example.test", Email = "lesson-demo-teacher@example.test", EmailConfirmed = true, DisplayName = "Demo Teacher" };
        foreach (var result in new[] { await users.CreateAsync(user, password), await users.AddToRoleAsync(user, "Teacher") })
            if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));

        var school = new School { Id = Guid.NewGuid(), Name = "Demo School", NormalizedName = "DEMO SCHOOL", Type = "Public", Location = "Demo", Contact = "demo", Status = "Approved" };
        var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = user.Id, FullName = "Demo Teacher" };
        var member = new SchoolTeacher { SchoolId = school.Id, TeacherId = teacher.Id, Status = "Active" };
        var catalog = new SubjectCatalogEntry { Id = Guid.NewGuid(), Code = "physics", NormalizedCode = "PHYSICS", NameEn = "Physics", NameAr = "الفيزياء", IsActive = true };
        var year = new AcademicYear { Id = Guid.NewGuid(), SchoolId = school.Id, Name = "Demo year", NormalizedName = "DEMO YEAR", StartDate = DateOnly.FromDateTime(now).AddMonths(-3),
            EndDate = DateOnly.FromDateTime(now).AddMonths(9), Status = "Active", ActivatedAt = now, CreatedAt = now, UpdatedAt = now };
        var subject = new SchoolSubject { Id = Guid.NewGuid(), SchoolId = school.Id, CatalogSubjectId = catalog.Id, Name = "Physics", NameAr = "الفيزياء", NameEn = "Physics",
            NormalizedName = "PHYSICS", Status = "Active", CreatedAt = now, UpdatedAt = now };
        // Saved step by step: the tables refer to each other and not every reference is known to the model.
        await SaveAsync(db, school);
        await SaveAsync(db, teacher, catalog);
        await SaveAsync(db, member, year);
        await SaveAsync(db, subject);

        Section? first = null;
        foreach (var (level, language) in new[] { (9, "Arabic lessons"), (10, "English lessons") })
        {
            var grade = new Grade { Id = Guid.NewGuid(), SchoolId = school.Id, Name = $"Grade {level}", NormalizedName = $"GRADE {level}", NumericLevel = (byte)level, Status = "Active", CreatedAt = now, UpdatedAt = now };
            var section = new Section { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, GradeId = grade.Id, Name = $"{level}A", NormalizedName = $"{level}A", Status = "Active", CreatedAt = now, UpdatedAt = now };
            var channel = new EducationalChannel { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, SubjectId = subject.Id, OwnerUserId = user.Id, Kind = "School",
                NameEn = $"Physics {level}A ({language})", NameAr = level == 9 ? "فيزياء 9A (دروس عربية)" : "فيزياء 10A (دروس إنجليزية)",
                SchoolTargetKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(section.Id.ToString()))), CreatedAt = now, UpdatedAt = now };
            await SaveAsync(db, grade);
            await SaveAsync(db, section);
            await SaveAsync(db, new TeachingAssignment { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, SectionId = section.Id, SubjectId = subject.Id,
                SchoolTeacherId = member.Id, Status = "Active", CreatedAt = now, UpdatedAt = now });
            await SaveAsync(db, channel);
            await SaveAsync(db, new ChannelSection { ChannelId = channel.Id, SchoolId = school.Id, AcademicYearId = year.Id, SectionId = section.Id, SubjectId = subject.Id });
            first ??= section;
        }

        // The student only receives what the teacher shares with class 9A. Student AI features stay off in this trial.
        var studentId = await db.Set<StudentRecord>().Where(x => x.UserId == studentUserId).Select(x => x.Id).SingleAsync();
        var link = new SchoolStudent { Id = Guid.NewGuid(), SchoolId = school.Id, StudentId = studentId, StudentCode = "DEMO-1", NormalizedCode = "DEMO-1", CreatedAt = now, UpdatedAt = now };
        var enrollment = new StudentEnrollment { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, SchoolStudentId = link.Id, StudentId = studentId, EnrolledAt = now, CreatedAt = now, UpdatedAt = now };
        await SaveAsync(db, link);
        await SaveAsync(db, enrollment);
        await SaveAsync(db, new EnrollmentPlacement { Id = Guid.NewGuid(), SchoolId = school.Id, AcademicYearId = year.Id, EnrollmentId = enrollment.Id, SectionId = first!.Id, EffectiveFrom = now,
            GradeNameSnapshot = "Grade 9", SectionNameSnapshot = "9A", ActorId = reviewerId, CreatedAt = now });
        return user;
    }

    private static async Task SaveAsync(OrbitIdentityContext db, params object[] rows)
    {
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }
}
