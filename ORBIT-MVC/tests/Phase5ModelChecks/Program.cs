using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Orbit.Web.Data;
using Orbit.Web.Areas.Admin.Controllers;
using System.ComponentModel.DataAnnotations;

Check(AdminWorkspacePreferences.Default.PageSize == 20, "existing MVC account pagination remains default");
Check(AdminWorkspacePreferences.TryCreate("  School desk  ", 50, out var chosen) &&
    chosen is { Name: "School desk", PageSize: 50 }, "workspace settings normalize valid input");
Check(!AdminWorkspacePreferences.TryCreate("", 20, out _) &&
    !AdminWorkspacePreferences.TryCreate("Valid", 1000, out _) &&
    !AdminWorkspacePreferences.TryCreate(new string('A', 81), 10, out _) &&
    !AdminWorkspacePreferences.TryCreate("Line\nBreak", 20, out _), "workspace settings reject invalid input");
Check(AdminWorkspacePreferences.Read("Valid", "999").PageSize == 20,
    "untrusted preference cookie cannot expand a page");
Check(AdminCsvCell.Escape("=SUM(1,1)").StartsWith("\"'=") &&
    AdminCsvCell.Escape("Alice\"\nBob") == "\"Alice\"\" Bob\"",
    "account report cells escape formulas, quotes and newlines");

using var db = new OrbitIdentityContext(new DbContextOptionsBuilder<OrbitIdentityContext>()
    .UseSqlServer(@"Server=(localdb)\ORBIT_Phase6_Integrated_20261203;Database=ORBIT_Phase6_Integrated_20261203;Integrated Security=true;TrustServerCertificate=true")
    .Options);
Check(db.Model.FindEntityType(typeof(ExamMark))!.FindProperty(nameof(ExamMark.Version))!.IsConcurrencyToken,
    "exam marks retain concurrency protection");
Check(db.Model.FindEntityType(typeof(ExamMarkAudit))!.GetForeignKeys().Any(key =>
    key.PrincipalEntityType.ClrType == typeof(ExamMark)), "mark corrections retain audit linkage");
Check(db.Model.FindEntityType(typeof(SemesterReportCard))!.GetIndexes().Any(index => index.IsUnique),
    "semester report versions retain uniqueness");
Check(db.Model.FindEntityType(typeof(AnnualReportCard))!.GetIndexes().Any(index => index.IsUnique),
    "annual report versions retain uniqueness");
Check(db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AdminAccountAudit))!.GetCheckConstraints().Any(rule =>
    rule.Name == "CK_AdminAccountAudits_Transition" && rule.Sql.Contains("ProfileEdit")),
    "profile edits retain status-neutral audit constraint");
Check(db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AdminAccountAudit))!.GetCheckConstraints().Any(rule =>
    rule.Name == "CK_AdminAccountAudits_Transition" && rule.Sql.Contains("'Archive'") &&
    rule.Sql.Contains("[NewStatus]='Archived'")),
    "archive decisions retain the audited status transition");
var profileEdit = new AdminUsersController.ProfileEditInput { Id = Guid.NewGuid(), Name = new string('A', 101),
    Version = "1234567890ABCDEF", ProfileVersion = "1234567890ABCDEF" };
Check(Validator.TryValidateObject(profileEdit, new ValidationContext(profileEdit), [], true) == false,
    "account profile edit rejects overlong names");
Console.WriteLine("Phase 5 model and preference checks passed.");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("Phase 5 check failed: " + name);
}
