// dotnet run --project tests/ApplicantPortfolioChecks
// Runs the real controller and EF queries. Never connects to an ORBIT database or starts the host.
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Controllers;
using Orbit.Web.Data;

var checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"PASS {++checks} {name}");
}

var action = typeof(RecruitmentController).GetMethod("ApplicantPortfolio");
Check(action?.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "School", "School-only endpoint");
var verbs = action!.GetCustomAttributes<HttpMethodAttribute>().ToArray();
Check(verbs.Length == 1 && verbs[0] is HttpGetAttribute { Template: "/applications/{id:guid}/portfolio" }, "Only GET by application ID");
Check(typeof(RecruitmentController).GetCustomAttribute<ResponseCacheAttribute>()?.NoStore == true, "Responses cannot be cached");

var services = new ServiceCollection();
services.AddLogging();
services.AddDbContext<OrbitIdentityContext>(builder => builder.UseInMemoryDatabase("ORBIT_ApplicantPortfolioChecks_" + Guid.NewGuid()));
services.AddIdentityCore<OrbitUser>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<OrbitIdentityContext>();
using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
var users = scope.ServiceProvider.GetRequiredService<UserManager<OrbitUser>>();
var schools = new SchoolAccess(db);
var controller = new RecruitmentController(db, schools, users, null!, null!, null!, null!);
var manager = new OrbitUser { Id = Guid.NewGuid() };
var author = new OrbitUser { Id = Guid.NewGuid() };
var role = new IdentityRole<Guid>("School") { Id = Guid.NewGuid(), NormalizedName = "SCHOOL" };
var school = new School { Id = Guid.NewGuid(), Status = "Approved", Name = "Test school" };
var membership = new SchoolMembership { Id = Guid.NewGuid(), SchoolId = school.Id, UserId = manager.Id, MembershipRole = "Manager", Status = "Active" };
var teacher = new TeacherRecord { Id = Guid.NewGuid(), UserId = author.Id, Available = true, ShareWithSchools = true, FullName = "Test teacher", Skills = "Physics", Certifications = "Teaching certificate" };
var job = new RecruitmentOpportunity { Id = Guid.NewGuid(), SchoolId = school.Id, Title = "Physics", Status = "Published" };
var application = new RecruitmentApplication { Id = Guid.NewGuid(), SchoolId = school.Id, OpportunityId = job.Id, TeacherId = teacher.Id, TeacherName = teacher.FullName };
var other = new RecruitmentApplication { Id = Guid.NewGuid(), SchoolId = Guid.NewGuid(), OpportunityId = Guid.NewGuid(), TeacherId = teacher.Id };
db.AddRange(manager, author, role, new IdentityUserRole<Guid> { UserId = manager.Id, RoleId = role.Id }, school, membership, teacher, job, application, other,
    new UserProfile { UserId = author.Id, ProfessionalTitle = "Physics educator", Contact = "PRIVATE" });

EducationalChannel Channel(bool hidden = false, string kind = "Independent", string status = "Active")
{
    var channel = new EducationalChannel { Id = Guid.NewGuid(), OwnerUserId = author.Id, Kind = kind, IsPrivate = hidden, Status = status, NameEn = "Science" };
    db.Add(channel);
    return channel;
}
ChannelPost Post(EducationalChannel channel, string title = "PRIVATE")
{
    var post = new ChannelPost { Id = Guid.NewGuid(), ChannelId = channel.Id, AuthorId = author.Id, Title = title, Kind = "Lesson", Body = title, CreatedAt = DateTimeOffset.UtcNow };
    db.Add(post);
    db.Add(new ChannelPostLike { PostId = post.Id, UserId = Guid.NewGuid() });
    return post;
}
var channel = Channel();
var lesson = Post(channel, "Motion");
var closed = Channel(hidden: true);
Post(closed);
Post(Channel(kind: "School"));
Post(Channel(status: "Archived"));
Post(channel).IsHidden = true;
Post(channel).DeletedAt = DateTimeOffset.UtcNow;
Post(channel).AuthorId = Guid.NewGuid();
var scheduled = Post(channel);
db.Add(new ChannelPostSetting { ChannelId = channel.Id, PostId = scheduled.Id, PublishAt = DateTimeOffset.UtcNow.AddHours(1) });
db.Add(new ChannelComment { Id = Guid.NewGuid(), PostId = lesson.Id, Body = "PRIVATE", AuthorId = Guid.NewGuid() });
db.Add(new ChannelComment { Id = Guid.NewGuid(), PostId = lesson.Id, Body = "PRIVATE", DeletedAt = DateTimeOffset.UtcNow });
await db.SaveChangesAsync();

void SignIn(params string[] roles)
{
    var identity = new ClaimsIdentity("test");
    identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, manager.Id.ToString()));
    foreach (var name in roles) identity.AddClaim(new Claim(ClaimTypes.Role, name));
    controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
}
Task<IActionResult> Read(Guid id, int page = 1) => controller.ApplicantPortfolio(id, page, default);
async Task Denied(string reason) => Check(await Read(application.Id) is NotFoundResult, reason);
SignIn("Teacher");
await Denied("Teacher cannot use the school route");
SignIn("School");
Check(await Read(other.Id) is NotFoundResult && await Read(Guid.NewGuid()) is NotFoundResult, "Unmanaged and nonexistent applications are indistinguishable");
controller.Request.QueryString = new QueryString($"?schoolId={other.SchoolId}&teacherId={Guid.NewGuid()}&preview=true");
var result = (ViewResult)await Read(application.Id);
var model = (TeacherWorkspaceController.ProfileModel)result.Model!;
Check(result.ViewName == "~/Views/TeacherWorkspace/Profile.cshtml" && model.Id == teacher.Id && model.Applicant?.ApplicationId == application.Id, "Existing profile bound to the application");
Check(model.ProfessionalTitle == "Physics educator" && model.Skills == teacher.Skills && model.Certifications == teacher.Certifications, "Professional fields included");
Check(model.InviteYearId == null && !model.Preview && !model.HasCv && model.InterviewOpportunities.Count == 0, "No invitations, owner preview or CV");
Check(model.Applicant is { PostCount: 1, LessonCount: 1, Likes: 1, Comments: 1 } && model.Applicant.Posts.Single().Body == "Motion", "Only published public work contributes to totals");
Check(!JsonSerializer.Serialize(model).Contains("PRIVATE"), "No private text, scheduled content, commenter data or contact details");
Check(!db.ChangeTracker.HasChanges(), "The GET made no changes");
Check(((RecruitmentController.ApplicationPage)((ViewResult)await controller.Application(application.Id, default)).Model!).CanViewPortfolio, "Authorized manager sees the button");
foreach (int index in Enumerable.Range(1, 6)) Post(channel, "Lesson " + index);
await db.SaveChangesAsync();
var pageTwo = (TeacherWorkspaceController.ProfileModel)((ViewResult)await Read(application.Id, 2)).Model!;
Check(pageTwo.Applicant is { PostCount: 7, Posts.Count: 1, Likes: 7 }, "Pagination keeps engagement totals across pages");

teacher.ShareWithSchools = false;
await db.SaveChangesAsync();
await Denied("Sharing revoked after viewing");
Check(!((RecruitmentController.ApplicationPage)((ViewResult)await controller.Application(application.Id, default)).Model!).CanViewPortfolio, "Private portfolio not offered");
teacher.ShareWithSchools = true;
teacher.Available = false;
await db.SaveChangesAsync();
await Denied("Unavailable teacher");
teacher.Available = true;
author.AccountStatus = "Suspended";
await db.SaveChangesAsync();
await Denied("Inactive teacher account");
author.AccountStatus = "Active";
membership.MembershipRole = "Teacher";
await db.SaveChangesAsync();
await Denied("Non-manager membership");
membership.MembershipRole = "Manager";
membership.EndedAt = DateTime.UtcNow;
await db.SaveChangesAsync();
await Denied("Ended membership");
membership.EndedAt = null;
membership.Status = "Removed";
await db.SaveChangesAsync();
await Denied("Removed membership");
membership.Status = "Active";
school.Status = "Suspended";
await db.SaveChangesAsync();
await Denied("Suspended school");
school.Status = "Approved";
manager.AccountStatus = "Suspended";
await db.SaveChangesAsync();
await Denied("Inactive school account");
manager.AccountStatus = "Active";
await db.SaveChangesAsync();

// Exercise the same independent-channel grant used by the write handlers, even for a mixed-role identity.
SignIn("School", "Student");
db.Add(new ChannelMembership { ChannelId = channel.Id, UserId = manager.Id, Status = "Active" });
await db.SaveChangesAsync();
var workspace = new ChannelWorkspaceController(db, users, null!, schools, null!, null!, null!, null!, null!, null!, null!)
    { ControllerContext = controller.ControllerContext };
var grantMethod = typeof(ChannelWorkspaceController).GetMethod("Grant", BindingFlags.Instance | BindingFlags.NonPublic)!;
Task<ChannelWorkspaceController.ChannelGrant?> Grant(Guid id) =>
    (Task<ChannelWorkspaceController.ChannelGrant?>)grantMethod.Invoke(workspace, [id, manager, CancellationToken.None])!;
var grant = await Grant(channel.Id);
Check(grant is { CanRead: true, Writable: false, CanInteract: false, CanPost: false, CanModerate: false } &&
    !grant.CanEdit(author.Id, manager.Id) && !grant.CanRemove(author.Id, manager.Id), "No comment, like, publish, edit or delete permission");
Check(await Grant(closed.Id) == null, "No private channel grant");
Console.WriteLine($"{checks} applicant portfolio checks passed.");
