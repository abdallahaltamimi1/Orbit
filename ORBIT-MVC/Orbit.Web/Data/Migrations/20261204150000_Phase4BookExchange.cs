using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4BookExchange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ExchangeListings_Terms",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExchangeListings_Type",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.AlterColumn<Guid>(
                name: "SchoolId",
                schema: "dbo",
                table: "ExchangeListings",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Governorate",
                schema: "dbo",
                table: "ExchangeListings",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "GradeLevel",
                schema: "dbo",
                table: "ExchangeListings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeListings_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings",
                column: "CatalogSubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeListings_Governorate_GradeLevel_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings",
                columns: new[] { "Governorate", "GradeLevel", "CatalogSubjectId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExchangeListings_GradeLevel",
                schema: "dbo",
                table: "ExchangeListings",
                sql: "[GradeLevel] IS NULL OR [GradeLevel] BETWEEN 1 AND 12");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExchangeListings_Terms",
                schema: "dbo",
                table: "ExchangeListings",
                sql: "([Type]='sale' AND [Price] IS NOT NULL AND [Price] BETWEEN 0 AND 10000 AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL) OR ([Type]='lend' AND [Price] IS NULL AND [LoanDays] IS NOT NULL AND [LoanDays] BETWEEN 1 AND 365 AND [ReturnTerms] IS NOT NULL AND LEN(LTRIM(RTRIM([ReturnTerms])))>0) OR ([Type] IN ('donate','exchange') AND [Price] IS NULL AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExchangeListings_Type",
                schema: "dbo",
                table: "ExchangeListings",
                sql: "[Type] IN ('sale','lend','donate','exchange')");

            migrationBuilder.AddForeignKey(
                name: "FK_ExchangeListings_SubjectCatalog_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings",
                column: "CatalogSubjectId",
                principalSchema: "dbo",
                principalTable: "SubjectCatalog",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.ExchangeListings WHERE SchoolId IS NULL OR Type IN ('donate','exchange'))
                    THROW 51004, 'Book Exchange rollback would discard approved listings.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_ExchangeListings_SubjectCatalog_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropIndex(
                name: "IX_ExchangeListings_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropIndex(
                name: "IX_ExchangeListings_Governorate_GradeLevel_CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExchangeListings_GradeLevel",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExchangeListings_Terms",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ExchangeListings_Type",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropColumn(
                name: "CatalogSubjectId",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropColumn(
                name: "Governorate",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.DropColumn(
                name: "GradeLevel",
                schema: "dbo",
                table: "ExchangeListings");

            migrationBuilder.AlterColumn<Guid>(
                name: "SchoolId",
                schema: "dbo",
                table: "ExchangeListings",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExchangeListings_Terms",
                schema: "dbo",
                table: "ExchangeListings",
                sql: "([Type]='sale' AND [Price] IS NOT NULL AND [Price] BETWEEN 0 AND 10000 AND [LoanDays] IS NULL AND [ReturnTerms] IS NULL) OR ([Type]='lend' AND [Price] IS NULL AND [LoanDays] IS NOT NULL AND [LoanDays] BETWEEN 1 AND 365 AND [ReturnTerms] IS NOT NULL AND LEN(LTRIM(RTRIM([ReturnTerms])))>0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExchangeListings_Type",
                schema: "dbo",
                table: "ExchangeListings",
                sql: "[Type] IN ('sale','lend')");
        }
    }
}
