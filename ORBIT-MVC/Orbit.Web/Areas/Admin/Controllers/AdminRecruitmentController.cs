using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("admin/recruitment")]
public sealed class AdminRecruitmentController(OrbitIdentityContext db, UserManager<OrbitUser> users) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? search, string? status, int page = 1, CancellationToken ct = default)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var id) || !await (from account in db.Users.AsNoTracking()
            join link in db.UserRoles.AsNoTracking() on account.Id equals link.UserId
            join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
            where account.Id == id && account.AccountStatus == "Active" && !account.MustChangePassword && role.NormalizedName == "ADMIN"
            select account.Id).AnyAsync(ct)) return Forbid();
        if (search?.Length > 100 || status is not (null or "Draft" or "Published" or "Closed") || page is < 1 or > 100000)
            return BadRequest();
        var jobs = db.Set<RecruitmentOpportunity>().AsNoTracking();
        var counts = new Summary(await jobs.CountAsync(ct), await jobs.CountAsync(x => x.Status == "Draft", ct),
            await jobs.CountAsync(x => x.Status == "Published", ct), await jobs.CountAsync(x => x.Status == "Closed", ct),
            await db.Set<RecruitmentApplication>().AsNoTracking().CountAsync(ct));
        if (status is not null) jobs = jobs.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            jobs = jobs.Where(x => x.Title.Contains(term) || db.Set<Orbit.Web.Data.School>().Any(s => s.Id == x.SchoolId && s.Name.Contains(term)));
        }
        var total = await jobs.CountAsync(ct);
        var rows = await (from job in jobs
            join school in db.Set<Orbit.Web.Data.School>().AsNoTracking() on job.SchoolId equals school.Id
            orderby job.CreatedAt descending, job.Id descending
            select new VacancyRow(job.Id, job.Title, job.SchoolId, school.Name, job.Status,
                db.Set<RecruitmentApplication>().Count(a => a.OpportunityId == job.Id), job.CreatedAt))
            .Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        return View(new Directory(rows, counts, search, status, page, total));
    }

    public sealed record Summary(int Total, int Draft, int Published, int Closed, int Applications);
    public sealed record VacancyRow(Guid Id, string Title, Guid SchoolId, string School, string Status, int Applications, DateTimeOffset CreatedAt);
    public sealed record Directory(IReadOnlyList<VacancyRow> Rows, Summary Counts, string? Search, string? Status, int Page, int Total);
}
