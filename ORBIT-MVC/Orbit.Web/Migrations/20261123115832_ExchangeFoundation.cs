using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class ExchangeFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeListings",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Category = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Condition = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Contact = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    LoanDays = table.Column<int>(type: "int", nullable: true),
                    ReturnTerms = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeListings", x => x.Id);
                    table.CheckConstraint("CK_ExchangeListings_Category", "[Category] IN ('book','tool','equipment')");
                    table.CheckConstraint("CK_ExchangeListings_Condition", "[Condition] IN ('new','good','used')");
                    table.CheckConstraint("CK_ExchangeListings_Quantity", "[Quantity] BETWEEN 1 AND 100");
                    table.CheckConstraint("CK_ExchangeListings_Terms", "([Type]='sale' AND [Price] IS NOT NULL AND [Price] BETWEEN 0 AND 10000 AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL) OR ([Type]='lend' AND [Price] IS NULL AND [LoanDays] IS NOT NULL AND [LoanDays] BETWEEN 1 AND 365 AND [ReturnTerms] IS NOT NULL AND LEN(LTRIM(RTRIM([ReturnTerms])))>0)");
                    table.CheckConstraint("CK_ExchangeListings_Type", "[Type] IN ('sale','lend')");
                    table.ForeignKey(
                        name: "FK_ExchangeListings_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExchangeListings_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ExchangeImages",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeImages", x => x.Id);
                    table.CheckConstraint("CK_ExchangeImages_Size", "[Size] > 0 AND [Size] <= 5242880");
                    table.ForeignKey(
                        name: "FK_ExchangeImages_ExchangeListings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "dbo",
                        principalTable: "ExchangeListings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ExchangeRequests",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Contact = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRequests", x => x.Id);
                    table.CheckConstraint("CK_ExchangeRequests_Status", "[Status] IN ('Pending','Accepted','Rejected')");
                    table.ForeignKey(
                        name: "FK_ExchangeRequests_AspNetUsers_RequesterId",
                        column: x => x.RequesterId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExchangeRequests_ExchangeListings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "dbo",
                        principalTable: "ExchangeListings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeImages_ListingId",
                schema: "dbo",
                table: "ExchangeImages",
                column: "ListingId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeListings_OwnerId_DeletedAt",
                schema: "dbo",
                table: "ExchangeListings",
                columns: new[] { "OwnerId", "DeletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeListings_SchoolId_DeletedAt_CreatedAt",
                schema: "dbo",
                table: "ExchangeListings",
                columns: new[] { "SchoolId", "DeletedAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRequests_ListingId_RequesterId",
                schema: "dbo",
                table: "ExchangeRequests",
                columns: new[] { "ListingId", "RequesterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRequests_RequesterId_CreatedAt",
                schema: "dbo",
                table: "ExchangeRequests",
                columns: new[] { "RequesterId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExchangeImages",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ExchangeRequests",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ExchangeListings",
                schema: "dbo");
        }
    }
}
