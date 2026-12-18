using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CommercialStoragePackageUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "UX_CommercialExtensionPackageDefs_ActiveStorage",
                schema: "dbo",
                table: "CommercialExtensionPackageDefs",
                columns: new[] { "Kind", "AppliesToOwnerKind", "Quantity" },
                unique: true,
                filter: "[Kind] = 'Storage' AND [IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_CommercialExtensionPackageDefs_ActiveStorage",
                schema: "dbo",
                table: "CommercialExtensionPackageDefs");
        }
    }
}
