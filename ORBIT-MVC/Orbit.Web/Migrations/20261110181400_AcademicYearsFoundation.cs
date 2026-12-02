using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AcademicYearsFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcademicYears",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Upcoming", collation: "Latin1_General_100_BIN2"),
                    ActivatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicYears", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_AcademicYears_SchoolId_Id", x => new { x.SchoolId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_AcademicYears_SchoolId_NormalizedName", x => new { x.SchoolId, x.NormalizedName });
                    table.CheckConstraint("CK_AcademicYears_Dates", "[EndDate] > [StartDate]");
                    table.CheckConstraint("CK_AcademicYears_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_AcademicYears_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
                    table.CheckConstraint("CK_AcademicYears_Status_Values", "[Status] IN ('Upcoming', 'Active', 'Archived')");
                    table.ForeignKey(
                        name: "FK_AcademicYears_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcademicYears_SchoolId",
                schema: "dbo",
                table: "AcademicYears",
                column: "SchoolId",
                unique: true,
                filter: "[Status] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_AcademicYears_SchoolId_StartDate_EndDate",
                schema: "dbo",
                table: "AcademicYears",
                columns: new[] { "SchoolId", "StartDate", "EndDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcademicYears",
                schema: "dbo");
        }
    }
}
