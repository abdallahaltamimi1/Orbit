using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpPost(Planned + "/workloads")]
    public Task<IActionResult> SaveWorkloads(Guid schoolId, Guid yearId, [FromBody] WorkloadChanges input, CancellationToken ct) =>
        Changing(schoolId, yearId, _ => WeeklyWorkloads.SaveAsync(db, schoolId, yearId, input, ct), ct);

    [HttpGet(Planned + "/workloads/{kind}/template")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> WorkloadTemplate(Guid schoolId, Guid yearId, string kind, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (kind is not ("subjects" or "teachers")) return NotFound();
        var sheet = await WorkbookAsync(schoolId, yearId, kind, ct);
        return File(sheet.Template(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"ORBIT-{kind}.xlsx");
    }

    // Import is a preview. The user can review the cells, correct them and save one validated batch.
    [HttpPost(Planned + "/workloads/{kind}/import")]
    [RequestSizeLimit(WorkloadWorkbook.MaxBytes + 65536)]
    public async Task<IActionResult> PreviewWorkloads(Guid schoolId, Guid yearId, string kind, IFormFile? file, CancellationToken ct)
    {
        var (year, refused) = await Reading(schoolId, yearId, ct);
        if (year is null) return refused!;
        if (year.Status == "Archived") return Answer(ReadOnly());
        if (kind is not ("subjects" or "teachers")) return NotFound();
        if (file is null || file.Length is < 100 or > WorkloadWorkbook.MaxBytes || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return Answer(Bad(Say("اختر ملف xlsx بحجم لا يتجاوز 2 ميغابايت.", "Choose an .xlsx file up to 2 MB.")));
        var sheet = await WorkbookAsync(schoolId, yearId, kind, ct);
        using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        stream.Position = 0;
        try { return Data(sheet.Read(stream)); }
        catch (WorkloadRowException ex)
        {
            return Answer(Bad(ex.Message));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException
            or System.Xml.XmlException or ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException or NotSupportedException)
        {
            return Answer(Bad(Say("تحقق من قالب المدرسة والقيم. لا تُقبل الصيغ أو الأوراق الإضافية.",
                "Check the school template and values. Formulas and extra sheets are unsupported.")));
        }
    }

    private async Task<WorkloadWorkbook> WorkbookAsync(Guid schoolId, Guid yearId, string kind, CancellationToken ct)
    {
        var store = new SchedulingStore(db);
        var facts = await store.ReadAsync(schoolId, yearId, ct);
        var needs = await store.ReadNeedsAsync(schoolId, yearId, ct);
        var catalog = await WorkloadCatalog.ReadAsync(db, schoolId, yearId, facts, needs, ct);
        return new(kind == "teachers", catalog, facts, needs);
    }
}

