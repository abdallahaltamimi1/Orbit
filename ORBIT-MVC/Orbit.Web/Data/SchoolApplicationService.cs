using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace Orbit.Web.Data;

/// <summary>The application fields shared by registration and resubmission.</summary>
public class SchoolApplicationInput
{
    [Required, StringLength(160)] public string Name { get; set; } = "";
    public string? SchoolType { get; set; }
    public string? Governorate { get; set; }
    [StringLength(120)] public string? EducationDirectorate { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(40)] public string? Phone { get; set; }
    [EmailAddress, StringLength(256)] public string? OfficialEmail { get; set; }
    [StringLength(160)] public string? ApplicantName { get; set; }
    [StringLength(120)] public string? ApplicantJobTitle { get; set; }
    [StringLength(40)] public string? LicenseNumber { get; set; }
    [StringLength(20)] public string? NationalNumber { get; set; }
    public IFormFile? Evidence { get; set; }
    public IFormFile? AuthorizationLetter { get; set; }
}

public static partial class SchoolApplicationRules
{
    private static readonly Dictionary<string, string> ArabicGovernorates = new()
    {
        ["Amman"] = "عمّان", ["Irbid"] = "إربد", ["Zarqa"] = "الزرقاء", ["Balqa"] = "البلقاء", ["Mafraq"] = "المفرق", ["Karak"] = "الكرك",
        ["Madaba"] = "مادبا", ["Jerash"] = "جرش", ["Ajloun"] = "عجلون", ["Aqaba"] = "العقبة", ["Maan"] = "معان", ["Tafilah"] = "الطفيلة"
    };
    public static readonly string[] Governorates = [.. ArabicGovernorates.Keys];

    /// <summary>The governorate in the page's language.</summary>
    public static string GovernorateName(string code) =>
        ArabicGovernorates.TryGetValue(code, out var arabic) ? ServerText.Say(arabic, code == "Maan" ? "Ma'an" : code) : code;

    /// <summary>Private and foreign schools hold a Ministry license and a national establishment number; government schools do not.</summary>
    public static bool NeedsLicense(string? type) => type is "Private" or "International";

    /// <summary>Trims the input and writes numbers in one form, so "١٢٣ ٤" and "1234" are the same number.</summary>
    public static void Normalize(SchoolApplicationInput input)
    {
        input.Name = input.Name?.Trim() ?? "";
        input.EducationDirectorate = input.EducationDirectorate?.Trim();
        input.Address = input.Address?.Trim();
        input.Phone = CanonicalPhone(input.Phone);
        input.OfficialEmail = input.OfficialEmail?.Trim();
        input.ApplicantName = input.ApplicantName?.Trim();
        input.ApplicantJobTitle = input.ApplicantJobTitle?.Trim();
        var needsLicense = NeedsLicense(input.SchoolType);
        input.LicenseNumber = needsLicense ? WithoutSpaces(input.LicenseNumber)?.ToUpperInvariant() : null;
        input.NationalNumber = needsLicense ? WithoutSpaces(input.NationalNumber) : null;
    }

    public static bool IsPersonName(string? value) => !string.IsNullOrWhiteSpace(value) && PersonNamePattern().IsMatch(value.Trim());

    public static bool IsJordanMobilePhone(string? value) => value is not null &&
        Regex.IsMatch(value, @"^\+962(?:7[789][0-9]{7}|722[0-9]{6})\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Replaces the model-binding errors of the application fields with this class's own rules, so registration and resubmission
    /// refuse the same values with the same localized messages. <paramref name="emailField"/> is the form's name for the official email.
    /// </summary>
    public static void AddErrors(ModelStateDictionary state, SchoolApplicationInput input, IStringLocalizer text, string emailField)
    {
        foreach (var field in TextFields.Append(emailField).Append(nameof(input.OfficialEmail)))
        {
            state.ClearValidationState(field);
            state.MarkFieldValid(field);
        }
        foreach (var (field, error, limit) in Validate(input))
            state.AddModelError(field == nameof(input.OfficialEmail) ? emailField : field, text[error, limit]);
    }

    private static readonly string[] TextFields =
    [
        nameof(SchoolApplicationInput.Name), nameof(SchoolApplicationInput.SchoolType), nameof(SchoolApplicationInput.Governorate),
        nameof(SchoolApplicationInput.EducationDirectorate), nameof(SchoolApplicationInput.Address), nameof(SchoolApplicationInput.Phone),
        nameof(SchoolApplicationInput.ApplicantName), nameof(SchoolApplicationInput.ApplicantJobTitle),
        nameof(SchoolApplicationInput.LicenseNumber), nameof(SchoolApplicationInput.NationalNumber)
    ];

    /// <summary>
    /// The refused fields as (field, RegistrationResource key, length limit for the message). At most one error per field.
    /// Call <see cref="Normalize"/> first. The browser may repeat these rules, but only this method decides.
    /// </summary>
    public static IEnumerable<(string Field, string Error, int Limit)> Validate(SchoolApplicationInput input)
    {
        var errors = new (string Field, string? Error, int Limit)[]
        {
            (nameof(input.Name), TextError(input.Name, 160), 160),
            (nameof(input.SchoolType), input.SchoolType is "Private" or "Public" or "International" ? null : "Registration.SchoolTypeInvalid", 0),
            (nameof(input.Governorate), string.IsNullOrEmpty(input.Governorate) ? Required :
                Governorates.Contains(input.Governorate) ? null : "SchoolApplication.GovernorateInvalid", 0),
            (nameof(input.EducationDirectorate), TextError(input.EducationDirectorate, 120), 120),
            (nameof(input.Address), TextError(input.Address, 300), 300),
            (nameof(input.Phone), string.IsNullOrEmpty(input.Phone) ? Required :
                JordanPhonePattern().IsMatch(input.Phone) ? null : "SchoolApplication.PhoneInvalid", 0),
            (nameof(input.OfficialEmail), string.IsNullOrEmpty(input.OfficialEmail) ? Required :
                IsEmail(input.OfficialEmail) ? null : "Registration.EmailInvalid", 0),
            (nameof(input.ApplicantName), TextError(input.ApplicantName, 160) ??
                (PersonNamePattern().IsMatch(input.ApplicantName!) ? null : "SchoolApplication.PersonNameInvalid"), 160),
            (nameof(input.ApplicantJobTitle), TextError(input.ApplicantJobTitle, 120), 120),
            (nameof(input.LicenseNumber), !NeedsLicense(input.SchoolType) ? null : string.IsNullOrEmpty(input.LicenseNumber) ? Required :
                LicensePattern().IsMatch(input.LicenseNumber) ? null : "SchoolApplication.LicenseNumberInvalid", 0),
            (nameof(input.NationalNumber), !NeedsLicense(input.SchoolType) ? null : string.IsNullOrEmpty(input.NationalNumber) ? Required :
                NationalNumberPattern().IsMatch(input.NationalNumber) ? null : "SchoolApplication.NationalNumberInvalid", 0)
        };
        foreach (var (field, error, limit) in errors)
            if (error is not null) yield return (field, error, limit);
    }

    private const string Required = "Registration.FieldRequired";

    /// <summary>A name, title or address must be readable text: at least two letters, one line, no control characters.</summary>
    private static string? TextError(string? value, int limit) =>
        string.IsNullOrEmpty(value) ? Required :
        value.Length > limit ? "SchoolApplication.TooLong" :
        value.Count(char.IsLetter) < 2 || value.Any(char.IsControl) ? "SchoolApplication.TextInvalid" : null;

    /// <summary>One plain address with a full domain. Display names, spaces, comments and "user@localhost" are refused.</summary>
    public static bool IsEmail(string value) => value.Length <= 256 && EmailPattern().IsMatch(value) &&
        System.Net.Mail.MailAddress.TryCreate(value, out var address) && address.Address == value;

    /// <summary>
    /// Writes a Jordanian number as +962 and nine or eight digits, from 07…, 06…, +962…, 00962… or 962…, with spaces, hyphens or
    /// brackets. Anything else is returned as typed, so the applicant sees it again and validation refuses it.
    /// </summary>
    internal static string? CanonicalPhone(string? value)
    {
        var typed = WesternDigits(value)?.Trim();
        if (string.IsNullOrEmpty(typed)) return null;
        if (typed[0] == '-') return typed;   // a negative number is not a phone number
        var compact = PhoneSeparators().Replace(typed, "");
        var national = PhonePrefix().Replace(compact, "");
        return national != compact && JordanPhonePattern().IsMatch("+962" + national) ? "+962" + national : typed;
    }

    /// <summary>True when a free-text location names the governorate, in Arabic or English.</summary>
    public static bool IsIn(string location, string governorate) => NameKey(location) is var text &&
        (text.Contains(NameKey(governorate)) || text.Contains(NameKey(ArabicGovernorates[governorate])));

    public static string IdentityKey(SchoolApplicationInput input) =>
        $"{NameKey(input.Name)}|{input.Governorate}|{NameKey(input.EducationDirectorate!)}";

    /// <summary>One spelling for a name: no diacritics, punctuation or repeated spaces, and one form of alef, yeh and teh marbuta.</summary>
    public static string NameKey(string value)
    {
        var text = new StringBuilder();
        foreach (var letter in value.Normalize(NormalizationForm.FormKD))
        {
            var kind = CharUnicodeInfo.GetUnicodeCategory(letter);
            if (kind is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format || letter == 'ـ') continue;
            if (!char.IsLetterOrDigit(letter)) { if (text.Length > 0 && text[^1] != ' ') text.Append(' '); continue; }
            text.Append(letter switch { 'ى' => 'ي', 'ة' => 'ه', 'ٱ' => 'ا', _ => char.ToLowerInvariant(letter) });
        }
        // A name written only with symbols still needs a key.
        var key = text.ToString().TrimEnd();
        if (key.Length == 0) key = value.Trim();
        return key[..Math.Min(180, key.Length)];   // two names and a governorate always fit the key column
    }

    private static string? WesternDigits(string? value) => value is null ? null :
        string.Concat(value.Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c));

    /// <summary>Only spaces are removed. Any other unexpected character stays, so validation can refuse it instead of hiding it.</summary>
    private static string? WithoutSpaces(string? value)
    {
        var text = string.Concat((WesternDigits(value) ?? "").Where(c => !char.IsWhiteSpace(c)));
        return text.Length == 0 ? null : text;
    }

    [GeneratedRegex(@"[\s()\-]")] private static partial Regex PhoneSeparators();
    [GeneratedRegex(@"^(?:(?:\+|00)?9620?|0)")] private static partial Regex PhonePrefix();
    // Mobile 77, 78 and 79 (and 722), or a landline: 2 north, 3 south, 5 Zarqa and Balqa, 6 Amman.
    [GeneratedRegex(@"^\+962(?:7[789][0-9]{7}|722[0-9]{6}|[2356][0-9]{7})\z")] private static partial Regex JordanPhonePattern();
    [GeneratedRegex(@"^[A-Za-z0-9.!#$%&'*+/=?^_`{|}~\-]+@(?:[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}\z")] private static partial Regex EmailPattern();
    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} .'’\-]+\z")] private static partial Regex PersonNamePattern();
    // No public source states the Ministry's license format: letters, digits, "/" and "-" with at least one digit, not starting with a sign.
    [GeneratedRegex(@"^(?=.{1,40}\z)(?=.*[0-9])[\p{L}0-9]+(?:[/\-][\p{L}0-9]+)*\z")] private static partial Regex LicensePattern();
    // The Ministry publishes the school's national number but does not publish a fixed length here.
    // Keep it as text so leading zeros survive and the reviewer can compare it with the official document.
    [GeneratedRegex(@"^[0-9]{1,20}\z")] private static partial Regex NationalNumberPattern();
}

/// <summary>Saves an application, on registration and on resubmission. The caller owns the transaction.</summary>
public sealed class SchoolApplicationService(OrbitIdentityContext db)
{
    public const int DocumentBytes = 5 * 1024 * 1024;

    /// <summary>Reads one document, or says why it is refused (a RegistrationResource key). The content must match its type.</summary>
    public static async Task<(SubmissionAttachment? File, string? Error)> ReadDocumentAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length > DocumentBytes) return (null, "SchoolApplication.DocumentTooLarge");
        var document = await SubmissionUploads.Read(file, new SubmissionUploadLimits { FileBytes = DocumentBytes }, ct);
        return (document, document is null ? "SchoolApplication.DocumentInvalid" : null);
    }

    /// <summary>True when another application that is not rejected, or an existing school, is already this school.</summary>
    public async Task<bool> IsDuplicateAsync(SchoolApplicationInput input, Guid? ownSchoolId, CancellationToken ct)
    {
        var key = SchoolApplicationRules.IdentityKey(input);
        if (await db.Set<SchoolApplication>().AnyAsync(x => x.IsActive && x.SchoolId != ownSchoolId && (x.IdentityKey == key ||
                x.LicenseNumber != null && x.LicenseNumber == input.LicenseNumber ||
                x.NationalNumber != null && x.NationalNumber == input.NationalNumber), ct)) return true;
        // Schools registered before this workflow have a name and a free-text location only.
        var name = SchoolApplicationRules.NameKey(input.Name);
        var older = await db.Set<School>().AsNoTracking()
            .Where(x => x.Id != ownSchoolId && x.Status != "Rejected" && x.Status != "Archived" &&
                !db.Set<SchoolApplication>().Any(a => a.SchoolId == x.Id))
            .Select(x => new { x.Name, x.Location }).ToListAsync(ct);
        return older.Any(x => SchoolApplicationRules.NameKey(x.Name) == name && SchoolApplicationRules.IsIn(x.Location, input.Governorate!));
    }

    /// <summary>Writes the submitted values. New values always clear the recorded checks: the admin verifies what is there now.</summary>
    public async Task SaveAsync(School school, SchoolApplicationInput input, SubmissionAttachment? evidence, SubmissionAttachment? letter, CancellationToken ct)
    {
        school.Name = input.Name;
        school.NormalizedName = input.Name.ToUpperInvariant();
        school.Type = input.SchoolType!;
        school.Location = input.Governorate!;
        school.Address = input.Address;
        school.Phone = input.Phone;
        school.Contact = input.OfficialEmail!.Length <= 200 ? input.OfficialEmail : input.Phone!;
        school.UpdatedAt = DateTime.UtcNow;

        var row = await db.Set<SchoolApplication>().SingleOrDefaultAsync(x => x.SchoolId == school.Id, ct);
        if (row is null) db.Add(row = new SchoolApplication { SchoolId = school.Id });
        row.Governorate = input.Governorate!;
        row.EducationDirectorate = input.EducationDirectorate!;
        row.OfficialEmail = input.OfficialEmail;
        row.ApplicantName = input.ApplicantName!;
        row.ApplicantJobTitle = input.ApplicantJobTitle!;
        row.LicenseNumber = input.LicenseNumber;
        row.NationalNumber = input.NationalNumber;
        row.IdentityKey = SchoolApplicationRules.IdentityKey(input);
        row.LegitimacyVerifiedById = row.InformationVerifiedById = row.AuthorizationVerifiedById = null;
        row.AuthorizationNote = null;
        row.SubmittedAt = DateTime.UtcNow;
        await PutDocumentAsync(school.Id, SchoolApplicationDocument.Evidence, evidence, ct);
        await PutDocumentAsync(school.Id, SchoolApplicationDocument.Authorization, letter, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task PutDocumentAsync(Guid schoolId, string kind, SubmissionAttachment? file, CancellationToken ct)
    {
        if (file is null) return;
        var row = await db.Set<SchoolApplicationDocument>().SingleOrDefaultAsync(x => x.SchoolId == schoolId && x.Kind == kind, ct);
        if (row is null) db.Add(row = new SchoolApplicationDocument { Id = Guid.NewGuid(), SchoolId = schoolId, Kind = kind });
        row.DisplayName = file.DisplayName;
        row.ContentType = file.ContentType;
        row.Size = file.Size;
        row.Content = file.Content;
        row.UploadedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Locks the review row until the transaction ends. Every change to an application takes this lock first, so a decision,
    /// a request for information and a resubmission happen one after the other.
    /// </summary>
    public Task LockReviewAsync(Guid reviewId, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync(
        $"DECLARE @id uniqueidentifier; SELECT @id = Id FROM dbo.SchoolRegistrationReviews WITH (UPDLOCK, HOLDLOCK) WHERE Id = {reviewId};", ct);

    /// <summary>The document list of an application, without the file contents.</summary>
    public Task<List<DocumentRow>> DocumentsAsync(Guid schoolId, CancellationToken ct) =>
        db.Set<SchoolApplicationDocument>().AsNoTracking().Where(x => x.SchoolId == schoolId).OrderByDescending(x => x.Kind)
            .Select(x => new DocumentRow(x.Id, x.Kind, x.DisplayName, x.ContentType, x.Size, x.UploadedAt)).ToListAsync(ct);

    /// <summary>Two applicants submitted the same school at the same moment: the unique indexes let only one through.</summary>
    public static bool IsDuplicateError(Exception error) =>
        error.GetBaseException() is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("SchoolApplications", StringComparison.Ordinal);

    public sealed record DocumentRow(Guid Id, string Kind, string Name, string ContentType, int Size, DateTime UploadedAt);
}
