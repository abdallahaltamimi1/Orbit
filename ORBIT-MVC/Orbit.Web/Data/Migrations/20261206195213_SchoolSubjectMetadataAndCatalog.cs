using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SchoolSubjectMetadataAndCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "dbo",
                table: "SchoolSubjects",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameAr",
                schema: "dbo",
                table: "SchoolSubjects",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameEn",
                schema: "dbo",
                table: "SchoolSubjects",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            // Add only missing global entries. Existing catalog rows and school links are retained.
            migrationBuilder.Sql("""
                INSERT dbo.SubjectCatalog (Code, NormalizedCode, NameEn, NameAr)
                SELECT seed.Code, UPPER(seed.Code), seed.NameEn, seed.NameAr
                FROM (VALUES
                    (N'science', N'Science', N'العلوم'),
                    (N'history', N'History', N'التاريخ'),
                    (N'geography', N'Geography', N'الجغرافيا'),
                    (N'islamic-education', N'Islamic Education', N'التربية الإسلامية'),
                    (N'computer-science', N'Computer Science', N'الحاسوب'),
                    (N'national-education', N'National Education', N'التربية الوطنية'),
                    (N'physical-education', N'Physical Education', N'التربية الرياضية'),
                    (N'art', N'Art', N'التربية الفنية'),
                    (N'vocational-education', N'Vocational Education', N'التربية المهنية'),
                    (N'french', N'French', N'اللغة الفرنسية')
                ) AS seed(Code, NameEn, NameAr)
                WHERE NOT EXISTS (SELECT 1 FROM dbo.SubjectCatalog WITH (UPDLOCK, HOLDLOCK)
                    WHERE NormalizedCode = UPPER(seed.Code));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Removing these columns would discard school-authored translations and descriptions.
            throw new InvalidOperationException("School subject metadata requires a reviewed data-preserving rollback.");
        }
    }
}
