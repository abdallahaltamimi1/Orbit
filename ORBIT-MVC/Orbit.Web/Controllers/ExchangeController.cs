using System.Data;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Student")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("exchange")]
public sealed partial class ExchangeController(OrbitIdentityContext db, UserManager<OrbitUser> users,
    IOptions<SubmissionUploadLimits> uploadOptions, IStringLocalizer<WorkspaceResource> text,
    NotificationWriter notifications) : Controller
{
    // The database still recognizes historical exchanges. Only these types can enter the market.
    private static readonly string[] MarketTypes = ["sale", "lend", "donate"];
    private static readonly HashSet<string> Governorates = new(StringComparer.OrdinalIgnoreCase)
        { "Amman", "Irbid", "Zarqa", "Balqa", "Madaba", "Karak", "Tafileh", "Maan", "Aqaba", "Jerash", "Ajloun", "Mafraq" };
    private static readonly Regex PublicContact = new(@"\+?[\p{Nd}][\p{Nd}\s()\-]{6,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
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

    private async Task<bool> Eligible(Guid userId, Guid? schoolId, CancellationToken ct) =>
        schoolId is null || await EligibleSchools(userId, DateTime.UtcNow).ContainsAsync(schoolId.Value, ct);

    /// <summary>The subjects to choose from, in the language of the page.</summary>
    private async Task<List<ExchangeSubject>> Subjects(CancellationToken ct) => (await db.Set<SubjectCatalogEntry>().AsNoTracking().Where(x => x.IsActive)
        .OrderBy(x => x.NameEn).ToListAsync(ct)).Select(x => new ExchangeSubject(x.Id, ServerText.Say(x.NameAr ?? x.NameEn, x.NameEn))).ToList();

    private async Task<bool> Lock(Guid id, CancellationToken ct) => await db.Database.SqlQuery<int>($"""
        SELECT 1 AS [Value] FROM dbo.ExchangeListings WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}
        """).AnyAsync(ct);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? type, string? category, string? search, bool mine,
        byte? grade, Guid? subjectId, string? governorate, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var schoolIds = await EligibleSchools(actor.Id, DateTime.UtcNow).ToListAsync(ct);
        if ((type is not null && !MarketTypes.Contains(type)) || category is not (null or "book") ||
            search?.Length > 100 || grade is < 1 or > 12 ||
            governorate is not null && !Governorates.Contains(governorate)) return BadRequest();
        var visible = db.Set<ExchangeListing>().AsNoTracking().Where(x =>
            (x.SchoolId == null || schoolIds.Contains(x.SchoolId.Value)) && x.DeletedAt == null);
        var query = visible.Where(x => x.Category == "book" && MarketTypes.Contains(x.Type));
        if (type is not null) query = query.Where(x => x.Type == type);
        if (grade.HasValue) query = query.Where(x => x.GradeLevel == grade);
        if (subjectId.HasValue) query = query.Where(x => x.CatalogSubjectId == subjectId);
        if (governorate is not null) query = query.Where(x => x.Governorate == governorate);
        if (mine) query = query.Where(x => x.OwnerId == actor.Id);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Title.Contains(search.Trim()) || x.Description.Contains(search.Trim()));
        // Fetch only public card data. Count accepted requests and pick a cover without loading image bytes.
        var listings = await query.OrderByDescending(x => x.CreatedAt)
            .Select(x => new BookCard(x.Id, x.SchoolId, x.OwnerId, x.Title, x.Type, x.Price, x.LoanDays,
                x.GradeLevel, x.CatalogSubjectId, x.Governorate,
                x.Quantity - db.Set<ExchangeRequest>().Count(r => r.ListingId == x.Id && r.Status == "Accepted"),
                db.Set<ExchangeImage>().Where(i => i.ListingId == x.Id).OrderBy(i => i.UploadedAt).ThenBy(i => i.Id)
                    .Select(i => (Guid?)i.Id).FirstOrDefault())).ToListAsync(ct);
        var archive = new List<ArchivedBook>();
        if (mine && type is null && search is null && grade is null && subjectId is null && governorate is null)
            archive = await visible.Where(x => x.OwnerId == actor.Id && x.Type == "exchange")
                .Select(x => new ArchivedBook(x.Id, x.Title)).ToListAsync(ct);
        var incoming = await (from request in db.Set<ExchangeRequest>().AsNoTracking()
                              join listing in db.Set<ExchangeListing>().AsNoTracking() on request.ListingId equals listing.Id
                              where listing.OwnerId == actor.Id && (listing.SchoolId == null || schoolIds.Contains(listing.SchoolId.Value))
                              orderby request.CreatedAt descending
                              select new ExchangeRequestItem(request.Id, listing.Id, listing.Title, request.RequesterId,
                                  request.Contact, request.Message, request.Status, request.Version)).ToListAsync(ct);
        var outgoing = await (from request in db.Set<ExchangeRequest>().AsNoTracking()
                              join listing in db.Set<ExchangeListing>().AsNoTracking() on request.ListingId equals listing.Id
                              where request.RequesterId == actor.Id && (listing.SchoolId == null || schoolIds.Contains(listing.SchoolId.Value))
                              orderby request.CreatedAt descending
                              select new ExchangeRequestItem(request.Id, listing.Id, listing.Title, request.RequesterId,
                                  request.Contact, request.Message, request.Status, request.Version)).ToListAsync(ct);
        var names = await db.Users.AsNoTracking().Where(x => incoming.Select(r => r.RequesterId).Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        var subjects = await Subjects(ct);
        return View(new ExchangeIndex(listings, archive, incoming, outgoing, names, subjects,
            actor.Id, type, category, search, mine, grade, subjectId, governorate));
    }

    [HttpGet("new")]
    public async Task<IActionResult> New(CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var ids = await EligibleSchools(actor.Id, DateTime.UtcNow).ToListAsync(ct);
        var schools = await db.Set<School>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new ExchangeSchool(x.Id, x.Name)).ToListAsync(ct);
        var subjects = await Subjects(ct);
        return View("Form", new ExchangeFormPage(null, new ListingInput(), schools, subjects));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await db.Set<ExchangeListing>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var requested = await db.Set<ExchangeRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.ListingId == id && x.RequesterId == actor.Id, ct);
        var archived = !MarketTypes.Contains(listing.Type);
        if (archived && listing.OwnerId != actor.Id && requested is null) return NotFound();
        var subject = await db.Set<SubjectCatalogEntry>().AsNoTracking()
            .Where(x => x.Id == listing.CatalogSubjectId).Select(x => new { x.NameAr, x.NameEn }).SingleOrDefaultAsync(ct);
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        var images = await db.Set<ExchangeImage>().AsNoTracking().Where(x => x.ListingId == id)
            .OrderBy(x => x.UploadedAt).ThenBy(x => x.Id)
            .Select(x => new ExchangeImageItem(x.Id, x.DisplayName)).ToListAsync(ct);
        var owner = await db.Users.AsNoTracking().Where(x => x.Id == listing.OwnerId).Select(x => x.DisplayName).SingleAsync(ct);
        return View(new ExchangeDetail(listing, owner, accepted, images, requested?.Status, actor.Id,
            requested?.Status == "Accepted" ? listing.Contact : null, archived,
            subject is null ? null : ServerText.Say(subject.NameAr ?? subject.NameEn, subject.NameEn)));
    }

    private IQueryable<ExchangeListing> EditableListings(Guid ownerId) =>
        db.Set<ExchangeListing>().Where(x => x.OwnerId == ownerId && x.DeletedAt == null && MarketTypes.Contains(x.Type));

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        var listing = await EditableListings(actor.Id).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (listing is null || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        var input = new ListingInput { SchoolId = listing.SchoolId, Type = listing.Type, Category = listing.Category,
            Condition = listing.Condition, Title = listing.Title, Description = listing.Description, Location = listing.Location,
            Contact = listing.Contact, ContactConsent = !string.IsNullOrEmpty(listing.Contact), Quantity = listing.Quantity,
            Governorate = listing.Governorate, GradeLevel = listing.GradeLevel, CatalogSubjectId = listing.CatalogSubjectId,
            Price = listing.Price, LoanDays = listing.LoanDays,
            ReturnTerms = listing.ReturnTerms, Version = Convert.ToHexString(listing.Version) };
        var schools = await db.Set<School>().AsNoTracking().Where(x => x.Id == listing.SchoolId)
            .Select(x => new ExchangeSchool(x.Id, x.Name)).ToListAsync(ct);
        var subjects = await Subjects(ct);
        return View("Form", new ExchangeFormPage(id, input, schools, subjects));
    }

    [HttpPost("")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Create([FromForm] ListingInput input, List<IFormFile>? images, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!await Eligible(actor.Id, input.SchoolId, ct)) return NotFound();
        if (!await Valid(input, ct)) return BadRequest(text["Exchange.InvalidListing"].Value);
        var files = await ReadImages(images, ct); if (files is null) return BadRequest(text["Exchange.InvalidImages"].Value);
        var now = DateTimeOffset.UtcNow;
        var listing = new ExchangeListing { Id = Guid.NewGuid(), SchoolId = input.SchoolId, OwnerId = actor.Id,
            CreatedAt = now, UpdatedAt = now };
        Copy(input, listing);
        db.Add(listing);
        db.AddRange(files.Select(x => new ExchangeImage { Id = x.Id, ListingId = listing.Id,
            DisplayName = x.DisplayName, ContentType = x.ContentType, Size = x.Size, Content = x.Content, UploadedAt = now }));
        await db.SaveChangesAsync(ct);
        TempData["ExchangeSuccess"] = text["Exchange.Published"].Value;
        return RedirectToAction(nameof(Details), new { id = listing.Id });
    }

    [HttpPost("{id:guid}/edit")]
    [ServiceFilter(typeof(SubmissionRequestLimit), Order = 900)]
    public async Task<IActionResult> Update(Guid id, [FromForm] ListingInput input, List<IFormFile>? images, CancellationToken ct)
    {
        var actor = await Actor(); if (actor is null) return Forbid();
        if (!await Ready(ct)) return StatusCode(503);
        if (!await Valid(input, ct)) return BadRequest(text["Exchange.InvalidListing"].Value);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Lock(id, ct)) return NotFound();
        var listing = await EditableListings(actor.Id).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (listing is null || input.SchoolId != listing.SchoolId || !await Eligible(actor.Id, listing.SchoolId, ct)) return NotFound();
        if (Convert.ToHexString(listing.Version) != input.Version) return Conflict(text["Exchange.Changed"].Value);
        var accepted = await db.Set<ExchangeRequest>().CountAsync(x => x.ListingId == id && x.Status == "Accepted", ct);
        if (input.Quantity < accepted) return BadRequest(text["Exchange.QuantityConflict"].Value);
        var existing = await db.Set<ExchangeImage>().Where(x => x.ListingId == id).ToListAsync(ct);
        var files = await ReadImages(images, ct); if (files is null || (input.RemoveImages ? 0 : existing.Count) + files.Count > 3) return BadRequest(text["Exchange.InvalidImages"].Value);
        Copy(input, listing); listing.UpdatedAt = DateTimeOffset.UtcNow;
        if (input.RemoveImages) db.RemoveRange(existing);
        db.AddRange(files.Select(x => new ExchangeImage { Id = x.Id, ListingId = id, DisplayName = x.DisplayName,
            ContentType = x.ContentType, Size = x.Size, Content = x.Content, UploadedAt = DateTimeOffset.UtcNow }));
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(text["Exchange.Changed"].Value); }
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
        var listing = await EditableListings(actor.Id).SingleOrDefaultAsync(x => x.Id == id, ct);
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

    private async Task<bool> Valid(ListingInput x, CancellationToken ct) =>
        ModelState.IsValid && MarketTypes.Contains(x.Type) && x.Category == "book" &&
        x.Condition is "new" or "good" or "used" &&
        !string.IsNullOrWhiteSpace(x.Title) && x.Title.Trim().Length <= 150 && !PublicContact.IsMatch(x.Title) &&
        !string.IsNullOrWhiteSpace(x.Description) && x.Description.Trim().Length <= 2000 &&
        !PublicContact.IsMatch(x.Description) &&
        x.GradeLevel is >= 1 and <= 12 &&
        x.CatalogSubjectId is Guid subject &&
        await db.Set<SubjectCatalogEntry>().AnyAsync(row => row.Id == subject && row.IsActive, ct) &&
        x.Governorate is not null && Governorates.Contains(x.Governorate) &&
        (string.IsNullOrWhiteSpace(x.Contact) || x.ContactConsent && x.Contact.Trim().Length <= 30 &&
            Regex.IsMatch(x.Contact.Trim(), @"^\+?[\p{Nd}\s()\-]{7,30}$")) &&
        x.Quantity is >= 1 and <= 100 && ValidListingTerms(x);

    private static bool ValidListingTerms(ListingInput x) => x.Type switch
    {
        "sale" => x.Price is > 0 and <= 10000 && decimal.Round(x.Price.Value, 2) == x.Price &&
            x.LoanDays is null && string.IsNullOrWhiteSpace(x.ReturnTerms),
        "lend" => x.Price is null && x.LoanDays is >= 1 and <= 365 &&
            !string.IsNullOrWhiteSpace(x.ReturnTerms) && x.ReturnTerms.Trim().Length <= 1000,
        "donate" => x.Price is null && x.LoanDays is null && string.IsNullOrWhiteSpace(x.ReturnTerms),
        _ => false
    };

    private static void Copy(ListingInput input, ExchangeListing row)
    {
        row.Type = input.Type; row.Category = input.Category; row.Condition = input.Condition;
        row.Title = input.Title.Trim(); row.Description = input.Description.Trim();
        row.Location = input.Governorate!; row.Governorate = input.Governorate;
        row.GradeLevel = input.GradeLevel; row.CatalogSubjectId = input.CatalogSubjectId;
        row.Contact = input.Contact?.Trim() ?? ""; row.Quantity = input.Quantity;
        row.Price = input.Type == "sale" ? input.Price : null;
        row.LoanDays = input.Type == "lend" ? input.LoanDays : null;
        row.ReturnTerms = input.Type == "lend" ? input.ReturnTerms?.Trim() : null;
    }

    public sealed class ListingInput
    {
        public Guid? SchoolId { get; set; }
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired]
        public string Type { get; set; } = "donate";
        public string Category { get; set; } = "book";
        public string Condition { get; set; } = "good";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Location { get; set; } = "";
        public string? Governorate { get; set; }
        public byte? GradeLevel { get; set; }
        public Guid? CatalogSubjectId { get; set; }
        public string? Contact { get; set; }
        public bool ContactConsent { get; set; }
        public int Quantity { get; set; } = 1;
        // Number inputs submit a decimal point even when the page culture uses a comma.
        [ModelBinder(BinderType = typeof(Orbit.Web.Models.AssignmentDecimalBinder))]
        public decimal? Price { get; set; }
        public int? LoanDays { get; set; }
        public string? ReturnTerms { get; set; }
        public bool RemoveImages { get; set; }
        public string? Version { get; set; }
    }
    public sealed record ExchangeSchool(Guid Id, string Name);
    public sealed record ExchangeSubject(Guid Id, string Name);
    public sealed record ExchangeRequestItem(Guid Id, Guid ListingId, string Title, Guid RequesterId,
        string Contact, string Message, string Status, byte[] Version);
    public sealed record ExchangeImageItem(Guid Id, string Name);
    public sealed record BookCard(Guid Id, Guid? SchoolId, Guid OwnerId, string Title, string Type, decimal? Price,
        int? LoanDays, byte? GradeLevel, Guid? CatalogSubjectId, string? Governorate, int Available, Guid? CoverId);
    public sealed record ArchivedBook(Guid Id, string Title);
    public sealed record ExchangeIndex(IReadOnlyList<BookCard> Listings, IReadOnlyList<ArchivedBook> Archive,
        IReadOnlyList<ExchangeRequestItem> Incoming, IReadOnlyList<ExchangeRequestItem> Outgoing,
        IReadOnlyDictionary<Guid, string> Names,
        IReadOnlyList<ExchangeSubject> Subjects, Guid ActorId,
        string? Type, string? Category, string? Search, bool Mine, byte? Grade, Guid? SubjectId, string? Governorate);
    public sealed record ExchangeFormPage(Guid? Id, ListingInput Input, IReadOnlyList<ExchangeSchool> Schools,
        IReadOnlyList<ExchangeSubject> Subjects);
    public sealed record ExchangeDetail(ExchangeListing Listing, string Owner, int Accepted,
        IReadOnlyList<ExchangeImageItem> Images, string? RequestStatus, Guid ActorId, string? OwnerContact, bool Archived, string? Subject);
}
