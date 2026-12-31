// dotnet run --project tests/ProfileOwnershipChecks
// Isolated controller and Identity tests. No host, SQL connection, email delivery or external requests.
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Resources;

var checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"PASS {++checks} {name}");
}

var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder(new Microsoft.AspNetCore.Builder.WebApplicationOptions
{
    ApplicationName = typeof(AccountController).Assembly.FullName
});
var services = builder.Services;
services.AddDataProtection().UseEphemeralDataProtectionProvider();
services.AddControllersWithViews();
services.AddLogging();
services.AddLocalization();
services.AddDbContext<OrbitIdentityContext>(options =>
    options.UseInMemoryDatabase("ORBIT_ProfileOwnershipChecks_" + Guid.NewGuid()));
services.AddIdentityCore<OrbitUser>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<OrbitIdentityContext>().AddDefaultTokenProviders();
using var app = builder.Build(); // MVC view services only. Never call Run or Start.
using var scope = app.Services.CreateScope();
var sp = scope.ServiceProvider;
var db = sp.GetRequiredService<OrbitIdentityContext>();
var users = sp.GetRequiredService<UserManager<OrbitUser>>();
var accounts = new Dictionary<string, Guid>();
var school = new School { Id = Guid.NewGuid(), Name = "Registered School", Phone = "+962799999999",
    Address = "Official address", Contact = "official@example.test", Status = "Approved" };
db.Add(school);
foreach (var role in new[] { "Student", "Teacher", "School", "Admin" })
{
    var id = accounts[role] = Guid.NewGuid();
    var email = role + "@example.test";
    var member = new IdentityRole<Guid>(role) { Id = Guid.NewGuid(), NormalizedName = role.ToUpperInvariant() };
    db.AddRange(member, new IdentityUserRole<Guid> { UserId = id, RoleId = member.Id },
        new OrbitUser { Id = id, DisplayName = role, Email = email, UserName = email,
            NormalizedEmail = users.NormalizeEmail(email), NormalizedUserName = users.NormalizeName(email),
            SecurityStamp = Guid.NewGuid().ToString("N"), Version = BitConverter.GetBytes(2L) },
        new UserProfile { UserId = id, Version = BitConverter.GetBytes(3L) });
    if (role == "Student") db.Add(new StudentRecord { Id = Guid.NewGuid(), UserId = id, FullName = role });
    if (role == "Teacher") db.Add(new TeacherRecord { Id = Guid.NewGuid(), UserId = id, FullName = role });
    if (role == "School") db.Add(new SchoolMembership { Id = Guid.NewGuid(), SchoolId = school.Id,
        UserId = id, MembershipRole = "Manager", Status = "Active" });
}
await db.SaveChangesAsync();
db.ChangeTracker.Clear();

ControllerContext Context(string role, string? claim = null)
{
    var http = new DefaultHttpContext { RequestServices = sp };
    http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
        new Claim(ClaimTypes.NameIdentifier, accounts[role].ToString()), new Claim(ClaimTypes.Role, claim ?? role) }, "test"));
    return new ControllerContext { HttpContext = http, RouteData = new(), ActionDescriptor = new() };
}
AccountController Editor(string role, string? claim = null) =>
    new(db, sp.GetRequiredService<DbContextOptions<OrbitIdentityContext>>(), users, null!, null!, null!, null!,
        null!, null!, sp.GetRequiredService<IStringLocalizer<RegistrationResource>>(), null!, null!, null!)
    { ControllerContext = Context(role, claim) };

var fields = typeof(AccountController.ProfileEdit).GetProperties().Select(p => p.Name).ToHashSet();
Check(fields.SetEquals(["FullName", "Address", "Contact", "Location", "Version", "AccountVersion"]),
    "No target id, login email, role, permission, status or school fields can bind");
Check(typeof(AccountController).IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute)) &&
    typeof(AdminUsersController).IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute)), "Anti-forgery on both editors");
Check(typeof(AccountController).GetMethods().Where(m => m.Name == "EditProfile").All(m =>
    m.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Student,Teacher,School"), "GET and POST require personal roles");

foreach (var role in new[] { "Student", "Teacher", "School" })
{
    var controller = Editor(role);
    var result = (ViewResult)await controller.EditProfile(default);
    var input = (AccountController.ProfileEdit)result.Model!;
    Check(input.FullName == role, role + " reads own data");
    input.FullName = "  Updated " + role + "  ";
    input.Contact = "٠٧٩ ١٢٣ ٤٥٦٧";
    input.Location = "  Amman ";
    input.Address = " New address ";
    controller.Request.QueryString = new QueryString("?id=" + accounts["Admin"] + "&role=Admin&email=bad@example.test");
    Check(await controller.EditProfile(input, default) is RedirectToActionResult { ActionName: "Profile" }, role + " saves");
    db.ChangeTracker.Clear();
    var owner = await db.Users.SingleAsync(u => u.Id == accounts[role]);
    var profile = await db.Set<UserProfile>().SingleAsync(p => p.UserId == owner.Id);
    Check(owner.DisplayName == "Updated " + role && owner.Email == role + "@example.test" &&
        owner.AccountStatus == "Active" && (await users.GetRolesAsync(owner)).SequenceEqual([role]) &&
        profile.Location == "Amman" && profile.Address == "New address" && profile.Contact == "+962791234567",
        role + " updates own personal data only");
}
Check((await db.Set<StudentRecord>().SingleAsync()).FullName == "Updated Student" &&
    (await db.Set<TeacherRecord>().SingleAsync()).FullName == "Updated Teacher", "Linked roster names agree");
var official = await db.Set<School>().SingleAsync();
Check(official.Name == school.Name && official.Phone == school.Phone && official.Address == school.Address &&
    official.Contact == school.Contact && official.Status == school.Status, "Official registration remains separate");
Check((await db.Users.SingleAsync(u => u.Id == accounts["Admin"])).DisplayName == "Admin", "Forged target ignored");

var admin = new AdminUsersController(db, users, null!) { ControllerContext = Context("Admin") };
var target = accounts["Student"];
var forged = new AdminUsersController.ProfileEditInput { Id = target, Name = "Other Name" };
Check(await admin.Edit(target, default) is ForbidResult && await admin.Edit(target, forged, default) is ForbidResult,
    "Administrator cannot open or submit another user's editor");
Check(await admin.Edit(accounts["Admin"], forged, default) is ForbidResult, "Conflicting route and form ids refused");
Check(await Editor("Admin").EditProfile(new(), default) is ForbidResult &&
    await Editor("Admin", "Student").EditProfile(default) is ForbidResult, "Admin cannot bypass audited editor with a stale claim");
Check(await Editor("School", "Student").EditProfile(default) is ForbidResult, "Database role must match the principal");

var student = Editor("Student");
var model = (AccountController.ProfileEdit)((ViewResult)await student.EditProfile(default)).Model!;
model.FullName = "12345";
model.Contact = "bad number";
Check(await student.EditProfile(model, default) is ViewResult { Model: var retained } && ReferenceEquals(retained, model)
    && student.ModelState.ContainsKey("FullName") && student.ModelState.ContainsKey("Contact"), "Both field errors and input retained");
var blank = new AccountController.ProfileEdit { FullName = " ", Version = "1", AccountVersion = "2" };
Check(!Validator.TryValidateObject(blank, new ValidationContext(blank), [], true), "Blank name rejected");

student = Editor("Student");
model.FullName = "Not Saved";
model.Contact = null;
model.AccountVersion = "FFFFFFFFFFFFFFFF";
Check(await student.EditProfile(model, default) is ViewResult && !student.ModelState.IsValid &&
    (await db.Users.AsNoTracking().SingleAsync(u => u.Id == target)).DisplayName == "Updated Student", "Stale edit refused");
var blocked = await db.Users.SingleAsync(u => u.Id == target);
blocked.AccountStatus = "Suspended";
await db.SaveChangesAsync();
Check(await Editor("Student").EditProfile(model, default) is ForbidResult, "Suspended account refused");
blocked.AccountStatus = "Active";
blocked.MustChangePassword = true;
await db.SaveChangesAsync();
Check(await Editor("Student").EditProfile(model, default) is ForbidResult, "Required password change cannot be skipped");

var teacher = Editor("Teacher");
var taken = typeof(AccountController).GetMethod("EmailTaken", BindingFlags.NonPublic | BindingFlags.Instance)!;
Task<bool> Taken(string email) => (Task<bool>)taken.Invoke(teacher, [email, CancellationToken.None])!;
Check(await Taken("STUDENT@EXAMPLE.TEST") && !await Taken("unused@example.test"), "Case-insensitive address availability");
Check(await teacher.ChangeEmail(new AccountController.ChangeEmailInput { Email = "bad@domain", CurrentPassword = "unused" },
    null!, default) is ViewResult && teacher.ModelState.ContainsKey("Email"), "Invalid email rejected before sending");
Check(await Editor("Teacher").ConfirmEmailChange(new() { Id = Guid.NewGuid(), Token = "!" }, default) is ViewResult { ViewName: "SecurityMessage" }
    && (await db.Users.AsNoTracking().SingleAsync(u => u.Id == accounts["Teacher"])).Email == "Teacher@example.test",
    "Malformed confirmation leaves the sign-in address unchanged");

// Use the real Identity provider with throwaway keys. No SMTP or SQL Server needed.
const string requested = "new-address@example.test";
var recipient = await db.Users.SingleAsync(u => u.Id == accounts["Teacher"]);
var another = await db.Users.SingleAsync(u => u.Id == accounts["School"]);
var code = await users.GenerateChangeEmailTokenAsync(recipient, requested);
Check(recipient.Email == "Teacher@example.test", "Generating a verification token does not change the address");
Check(!(await users.ChangeEmailAsync(another, requested, code)).Succeeded &&
    another.Email == "School@example.test", "Email token cannot be used on a different account");
Check(!(await users.ChangeEmailAsync(recipient, "other-address@example.test", code)).Succeeded &&
    recipient.Email == "Teacher@example.test", "Email token cannot be used for a different address");
Check((await users.ChangeEmailAsync(recipient, requested, code)).Succeeded &&
    recipient.EmailConfirmed && recipient.Email == requested, "Matching Identity token confirms the new address");
Check(!(await users.ChangeEmailAsync(recipient, requested, code)).Succeeded, "Used token cannot be replayed");
