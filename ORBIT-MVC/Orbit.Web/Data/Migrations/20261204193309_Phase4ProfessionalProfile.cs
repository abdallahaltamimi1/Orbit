using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4ProfessionalProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Certifications",
                schema: "dbo",
                table: "Teachers",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Education",
                schema: "dbo",
                table: "Teachers",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Skills",
                schema: "dbo",
                table: "Teachers",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TeacherCvs",
                schema: "dbo",
                columns: table => new
                {
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherCvs", x => x.TeacherId);
                    table.CheckConstraint("CK_TeacherCvs_Size", "[Size] BETWEEN 1 AND 5242880");
                    table.ForeignKey(
                        name: "FK_TeacherCvs_Teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "Teachers",
                        principalColumn: "Id");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.TeacherCvs) OR EXISTS (SELECT 1 FROM dbo.Teachers WHERE Education IS NOT NULL OR Certifications IS NOT NULL OR Skills IS NOT NULL) THROW 51071, 'Export professional profile data before rolling back.', 1;");
            migrationBuilder.DropTable(
                name: "TeacherCvs",
                schema: "dbo");

            migrationBuilder.DropColumn(
                name: "Certifications",
                schema: "dbo",
                table: "Teachers");

            migrationBuilder.DropColumn(
                name: "Education",
                schema: "dbo",
                table: "Teachers");

            migrationBuilder.DropColumn(
                name: "Skills",
                schema: "dbo",
                table: "Teachers");
        }
    }
}
