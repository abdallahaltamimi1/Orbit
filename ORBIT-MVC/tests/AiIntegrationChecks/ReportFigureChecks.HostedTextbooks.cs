using Microsoft.AspNetCore.Mvc;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Areas.Admin.Models;
using Orbit.Web.Data;

/// <summary>The knowledge-base pages with the one approval, drawn from invented rows. Nothing is stored.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task HostedTextbookPagesAsync(Renderer html)
    {
        Verify.Section("Knowledge-base pages: one approval, and what it covers");
        const string folder = "/Areas/Admin/Views/AdminAiSources/";
        // Scope, licence in force, basis.
        (string Name, string Scope, bool On, string? Basis)[] books = [("sent", "Curriculum", true, "Owned"), ("inside", "Curriculum", true, HostedTextbooks.OrbitOnly), ("older", "Curriculum", true, null),
            ("withdrawn", "Curriculum", false, null), ("teachers", "TeacherOnly", true, null)];
        AiKnowledgeSource Book((string Name, string Scope, bool On, string? Basis) x) => new() { Id = "book-" + x.Name, Title = "Book " + x.Name, Scope = x.Scope, Language = "ar", Subject = "Physics", GradeLevel = "9",
            BookType = "StudentBook", Authorization = x.On ? "Authorized" : "Unverified", LicenseNote = "note" };
        TextbookApproval Approval(string? basis) => new(basis == "Owned", basis, DateTimeOffset.UtcNow);
        foreach (var language in new[] { "ar", "en" })
        {
            var index = await html(new ViewResult { ViewData = Model(new AiSourcesPage([.. books.Select(x => new SourceListRow(Book(x), 1, 0, "Physics", "الفيزياء", Approval(x.Basis)))], [], [], [], 1024 * 1024)) },
                folder + "Index.cshtml", "admin", "Admin", language: language);
            Verify.That(index.Split("data-processing=\"external\"").Length == 2 && index.Split("data-processing=\"local\"").Length == 5 && !index.Contains("Approval.") && !index.Contains("hosted-authorize") && !index.Contains("data-tx-pick"),
                $"{language}: the list shows what each approval covers, and has no second workflow");
            foreach (var book in books)
            {
                AiSourceVersion[] versions = [new() { SourceId = "book-" + book.Name, Number = 2, ApprovalStatus = "Pending" }, new() { SourceId = "book-" + book.Name, Number = 1, ApprovalStatus = "Approved", IsActive = true }];
                var page = await html(new ViewResult { ViewData = Model(new AiSourceDetailsPage(new SourceDetails(Book(book), "Physics", versions, [], new HashSet<int>(), "الفيزياء", [], Approval(book.Basis)), [], 1024, [], false)) },
                    folder + "Details.cshtml", "admin", "Admin", language: language);
                var textbook = book.Scope == "Curriculum";
                Verify.That(!page.Contains("Approval.") && !page.Contains("Hosted.") && !page.Contains("hosted-") && page.Contains("name=\"basis\"") == textbook && page.Contains("data-o-set-number=\"1\"") == textbook &&
                    page.Contains("data-o-set-number=\"2\"") && HostedTextbooks.Bases.All(x => page.Contains($"<option value=\"{x}\" selected=\"selected\">") == (x == book.Basis)) && page.Contains("data-o-open=\"#source-restore\"") == false,
                    $"{language}: the page of the book \"{book.Name}\" has one approval form with the right choices");
            }
        }
    }
}
