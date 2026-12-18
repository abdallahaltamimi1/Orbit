using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbit.Web.Data.Migrations;

[DbContext(typeof(OrbitIdentityContext))]
[Migration("20261213190000_AiChunkRegionMetadata")]
public sealed class AiChunkRegionMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RegionMetadata", schema: "ai", table: "KnowledgeChunks",
            type: "nvarchar(max)", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "RegionMetadata", schema: "ai", table: "KnowledgeChunks");
    }
}
