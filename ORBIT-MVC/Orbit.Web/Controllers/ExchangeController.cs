using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("exchange")]
public sealed partial class ExchangeController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    IOptions<SubmissionUploadLimits> uploadOptions) : Controller
{
    private async Task<OrbitUser?> Actor() =>
        (await users.GetUserAsync(User)) is { AccountStatus: "Active", MustChangePassword: false } user ? user : null;

    private async Task<bool> Ready(CancellationToken ct) => await db.Database.SqlQueryRaw<int>(
        "SELECT CASE WHEN OBJECT_ID(N'dbo.ExchangeListings',N'U') IS NOT NULL AND OBJECT_ID(N'dbo.ExchangeRequests',N'U') IS NOT NULL AND OBJECT_ID(N'dbo.ExchangeImages',N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
        .SingleAsync(ct) == 1;

    private IQueryable<Guid> EligibleSchools(Guid userId, DateTime now) =>
        (from student in db.Set<StudentRecord>()
         join enrollment in db.Set<StudentEnrollment>() on student.Id equals enrollment.StudentId
         join member in db.Set<SchoolStudent>() on enrollment.SchoolStudentId equals member.Id
         join school in db.Set<School>() on enrollment.SchoolId equals school.Id
         join year in db.Set<AcademicYear>() on enrollment.AcademicYearId equals year.Id
         where student.UserId == userId && enrollment.Status == "Enrolled" && enrollment.EndedAt == null &&
               enrollment.EnrolledAt <= now && member.SchoolId == enrollment.SchoolId &&
               member.StudentId == student.Id && member.Status == "Enrolled" &&
               school.Status == "Approved" && year.SchoolId == school.Id && year.Status == "Active"
         select school.Id).Distinct();

    private async Task<bool> Eligible(Guid userId, Guid schoolId, CancellationToken ct) =>
        await EligibleSchools(userId, DateTime.UtcNow).ContainsAsync(schoolId, ct);

    private async Task<bool> Lock(Guid id, CancellationToken ct) => await db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.ExchangeListings WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}
        """).AnyAsync(ct);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? type, string? category, string? search, bool mine, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var schoolIds = await EligibleSchools(actor.Id, DateTime.UtcNow).ToListAsync(ct);
        if (schoolIds.Count == 0) return Forbid();
        if (type is not (null or "sale" or "lend") || category is not (null or "book" or "tool" or "equipment") || search?.Length > 100) return BadRequest();
        var query = db.Set<ExchangeListing>().AsNoTracking().Where(x => schoolIds.Contains(x.SchoolId) && x.DeletedAt == null);
        if (type is not null) query = query.Where(x => x.Type == type);
        if (category is not null) query = query.Where(x => x.Category == category);
        if (mine) query = query.Where(x => x.OwnerId == actor.Id);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Title.Contains(search.Trim()) || x.Description.Contains(search.Trim()));
        var listings = await query.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var ids = listings.Select(x => x.Id).ToArray();
        var images = await db.Set<ExchangeImage>().AsNoTracking().Where(x => ids.Contains(x.ListingId))
            .GroupBy(x => x.ListingId).Select(x => new { ListingId = x.Key, ImageId = x.Min(i => i.Id) }).ToDictionaryAsync(x => x.ListingId, x => x.ImageId, ct);
        var incoming = await (from request in db.Set<ExchangeRequest>().AsNoTracking()
                              join listing in db.Set<ExchangeListing>().AsNoTracking() on request.ListingId equals listing.Id
                              where listing.OwnerId == actor.Id && schoolIds.Contains(listing.SchoolId)
                              orderby request.CreatedAt descending
                              select new ExchangeRequestItem(request.Id, listing.Id, listing.Title, request.RequesterId,
                                  request.Contact, request.Message, request.Status, request.Version)).ToListAsync(ct);
        var outgoing = await (from request in db.Set<ExchangeRequest>().AsNoTracking()
                              join listing in db.Set<ExchangeListing>().AsNoTracking() on request.ListingId equals listing.Id
                              where request.RequesterId == actor.Id && schoolIds.Contains(listing.SchoolId)
                              orderby request.CreatedAt descending
                              select new ExchangeRequestItem(request.Id, listing.Id, listing.Title, request.RequesterId,
                                  request.Contact, request.Message, request.Status, request.Version)).ToListAsync(ct);
        var names = await db.Users.AsNoTracking().Where(x => incoming.Select(r => r.RequesterId).Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var schools = await db.Set<School>().AsNoTracking().Where(x => schoolIds.Contains(x.Id))
            .Select(x => new ExchangeSchool(x.Id, x.Name)).ToListAsync(ct);
        return View(new ExchangeIndex(listings, images, incoming, outgoing, names, schools, actor.Id, type, category, search, mine));
    }

    [HttpGet("new")]
    public async Task<IActionResult> New(CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var ids = await EligibleSchools(actor.Id, DateTime.UtcNow).ToListAsync(ct);
        if (ids.Count == 0) return Forbid();
        var schools = await db.Set<School>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new ExchangeSchool(x.Id, x.Name)).ToListAsync(ct);
        return View("Form", new ExchangeFormPage(null, new ListingInput(), schools));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        var images = await db.Set<ExchangeImage>().AsNoTracking().Where(x => x.ListingId == id)
            .Select(x => new ExchangeImageItem(x.Id, x.DisplayName)).ToListAsync(ct);
        var requested = await db.Set<ExchangeRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.ListingId == id && x.RequesterId == actor.Id, ct);
        var owner = await db.Users.AsNoTracking().Where(x => x.Id == listing.OwnerId).Select(x => x.DisplayName).SingleAsync(ct);
        return View(new ExchangeDetail(listing, owner, accepted, images, requested?.Status, actor.Id));
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == actor.Id && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var input = new ListingInput { SchoolId = listing.SchoolId, Type = listing.Type, Category = listing.Category,
            Condition = listing.Condition, Title = listing.Title, Description = listing.Description, Location = listing.Location,
            Contact = listing.Contact, Quantity = listing.Quantity, Price = listing.Price, LoanDays = listing.LoanDays,
            ReturnTerms = listing.ReturnTerms, Version = Convert.ToHexString(listing.Version) };
        var schools = await db.Set<School>().AsNoTracking().Where(x => x.Id == listing.SchoolId)
            .Select(x => new ExchangeSchool(x.Id, x.Name)).ToListAsync(ct);
        return View("Form", new ExchangeFormPage(id, input, schools));
    }

    [HttpPost("")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Create([FromForm] ListingInput input, List<IFormFile>? images, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!await Eligible(actor.Id, input.SchoolId, ct)) return NotFound();
        if (!Valid(input)) return BadRequest("بيانات الإعلان غير صالحة.");
        var files = await ReadImages(images, ct); if (files is null) return BadRequest("الصور غير صالحة.");
        var now = DateTimeOffset.UtcNow;
        var listing = new ExchangeListing { Id = Guid.NewGuid(), SchoolId = input.SchoolId, OwnerId = actor.Id,
            CreatedAt = now, UpdatedAt = now };
        Copy(input, listing);
        db.Add(listing);
        db.AddRange(files.Select(x => new ExchangeImage { Id = x.Id, ListingId = listing.Id,
            DisplayName = x.DisplayName, ContentType = x.ContentType, Size = x.Size, Content = x.Content, UploadedAt = now }));
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Details), new { id = listing.Id });
    }

    [HttpPost("{id:guid}/edit")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Update(Guid id, [FromForm] ListingInput input, List<IFormFile>? images, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!Valid(input)) return BadRequest("بيانات الإعلان غير صالحة.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var listing = await db.Set<ExchangeListing>().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == actor.Id && x.DeletedAt == null, ct);
        if (listing is null || input.SchoolId != listing.SchoolId || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (Convert.ToHexString(listing.Version) != input.Version) return Conflict("تغير الإعلان. أعد تحميل الصفحة.");
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        if (input.Quantity < accepted) return BadRequest("الكمية أقل من الطلبات المقبولة.");
        var existing = await db.Set<ExchangeImage>().Where(x => x.ListingId == id).ToListAsync(ct);
        var files = await ReadImages(images, ct); if (files is null || (input.RemoveImages ? 0 : existing.Count) + files.Count > 3) return BadRequest("الصور غير صالحة.");
        Copy(input, listing); listing.UpdatedAt = DateTimeOffset.UtcNow;
        if (input.RemoveImages) db.RemoveRange(existing);
        db.AddRange(files.Select(x => new ExchangeImage { Id = x.Id, ListingId = id, DisplayName = x.DisplayName,
            ContentType = x.ContentType, Size = x.Size, Content = x.Content, UploadedAt = DateTimeOffset.UtcNow }));
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict("تغير الإعلان. أعد تحميل الصفحة."); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id, string version, bool confirmed, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!confirmed) return BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var listing = await db.Set<ExchangeListing>().SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == actor.Id && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (Convert.ToHexString(listing.Version) != version) return Conflict();
        listing.DeletedAt = DateTimeOffset.UtcNow; listing.UpdatedAt = listing.DeletedAt.Value;
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return RedirectToAction(nameof(Index));
    }

    private async Task<List<SubmissionAttachment>?> ReadImages(List<IFormFile>? images, CancellationToken ct)
    {
        images ??= [];
        var limits = uploadOptions.Value;
        if (images.Count > 3 || images.Any(x => x.Length > 5 * 1024 * 1024) ||
            images.Sum(x => x.Length) > limits.TotalBytes) return null;
        var result = new List<SubmissionAttachment>();
        foreach (var image in images)
        {
            var file = await SubmissionUploads.Read(image, limits, ct);
            if (file is null || file.ContentType is not ("image/jpeg" or "image/png" or "image/webp")) return null;
            result.Add(file);
        }
        return result;
    }

    private static bool Valid(ListingInput x) =>
        x.Type is "sale" or "lend" && x.Category is "book" or "tool" or "equipment" &&
        x.Condition is "new" or "good" or "used" &&
        !string.IsNullOrWhiteSpace(x.Title) && x.Title.Trim().Length <= 150 &&
        !string.IsNullOrWhiteSpace(x.Description) && x.Description.Trim().Length <= 2000 &&
        !string.IsNullOrWhiteSpace(x.Location) && x.Location.Trim().Length <= 200 &&
        !string.IsNullOrWhiteSpace(x.Contact) && x.Contact.Trim().Length <= 200 &&
        x.Quantity is >= 1 and <= 100 &&
        (x.Type == "sale" ? x.Price is >= 0 and <= 10000 && x.LoanDays is null && x.ReturnTerms is null :
            x.Price is null && x.LoanDays is >= 1 and <= 365 &&
            !string.IsNullOrWhiteSpace(x.ReturnTerms) && x.ReturnTerms.Trim().Length <= 1000);

    private static void Copy(ListingInput input, ExchangeListing row)
    {
        row.Type = input.Type; row.Category = input.Category; row.Condition = input.Condition;
        row.Title = input.Title.Trim(); row.Description = input.Description.Trim();
        row.Location = input.Location.Trim(); row.Contact = input.Contact.Trim(); row.Quantity = input.Quantity;
        row.Price = input.Type == "sale" ? input.Price : null;
        row.LoanDays = input.Type == "lend" ? input.LoanDays : null;
        row.ReturnTerms = input.Type == "lend" ? input.ReturnTerms?.Trim() : null;
    }

    public sealed class ListingInput
    {
        public Guid SchoolId { get; set; }
        public string Type { get; set; } = "sale";
        public string Category { get; set; } = "book";
        public string Condition { get; set; } = "good";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Location { get; set; } = "";
        public string Contact { get; set; } = "";
        public int Quantity { get; set; } = 1;
        public decimal? Price { get; set; }
        public int? LoanDays { get; set; }
        public string? ReturnTerms { get; set; }
        public bool RemoveImages { get; set; }
        public string? Version { get; set; }
    }
    public sealed record ExchangeSchool(Guid Id, string Name);
    public sealed record ExchangeRequestItem(Guid Id, Guid ListingId, string Title, Guid RequesterId,
        string Contact, string Message, string Status, byte[] Version);
    public sealed record ExchangeImageItem(Guid Id, string Name);
    public sealed record ExchangeIndex(IReadOnlyList<ExchangeListing> Listings, IReadOnlyDictionary<Guid, Guid> Images,
        IReadOnlyList<ExchangeRequestItem> Incoming, IReadOnlyList<ExchangeRequestItem> Outgoing,
        IReadOnlyDictionary<Guid, string> Names, IReadOnlyList<ExchangeSchool> Schools, Guid ActorId,
        string? Type, string? Category, string? Search, bool Mine);
    public sealed record ExchangeFormPage(Guid? Id, ListingInput Input, IReadOnlyList<ExchangeSchool> Schools);
    public sealed record ExchangeDetail(ExchangeListing Listing, string Owner, int Accepted,
        IReadOnlyList<ExchangeImageItem> Images, string? RequestStatus, Guid ActorId);
}
