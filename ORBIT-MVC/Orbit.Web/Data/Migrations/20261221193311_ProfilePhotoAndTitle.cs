using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProfilePhotoAndTitle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProfessionalTitle",
                schema: "dbo",
                table: "UserProfiles",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "UserPhotos",
                schema: "dbo",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPhotos", x => x.UserId);
                    table.CheckConstraint("CK_UserPhotos_ContentType", "[ContentType] IN ('image/png', 'image/jpeg', 'image/webp')");
                    table.CheckConstraint("CK_UserPhotos_Size", "[Size] BETWEEN 1 AND 2097152");
                    table.ForeignKey(
                        name: "FK_UserPhotos_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserProfiles_ProfessionalTitle_Nonblank",
                schema: "dbo",
                table: "UserProfiles",
                sql: "[ProfessionalTitle] IS NULL OR LEN(LTRIM(RTRIM([ProfessionalTitle]))) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserPhotos",
                schema: "dbo");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UserProfiles_ProfessionalTitle_Nonblank",
                schema: "dbo",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "ProfessionalTitle",
                schema: "dbo",
                table: "UserProfiles");
        }
    }
}
