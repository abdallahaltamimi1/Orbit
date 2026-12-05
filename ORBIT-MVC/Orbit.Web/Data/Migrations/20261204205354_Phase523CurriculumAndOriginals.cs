using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase523CurriculumAndOriginals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CurriculumNodes_Kind",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CurriculumNodes_Parent",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.AddColumn<Guid>(
                name: "CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OriginalDocuments",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ByteLength = table.Column<long>(type: "bigint", nullable: false),
                    FileExtension = table.Column<string>(type: "varchar(4)", unicode: false, maxLength: 4, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OriginalDocuments", x => x.Id);
                    table.CheckConstraint("CK_OriginalDocuments_Extension", "[FileExtension] IN ('.pdf', '.txt')");
                    table.CheckConstraint("CK_OriginalDocuments_Length", "[ByteLength] > 0");
                    table.ForeignKey(
                        name: "FK_OriginalDocuments_SourceVersions_SourceId_VersionNumber",
                        columns: x => new { x.SourceId, x.VersionNumber },
                        principalSchema: "ai",
                        principalTable: "SourceVersions",
                        principalColumns: new[] { "SourceId", "Number" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeSources_CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "CurriculumEditionId");

            // Existing trees began at Grade. Place them under a clearly unassigned edition without
            // guessing a country or curriculum, then carry their identity onto linked sources.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ai].[CurriculumNodes] WHERE [Kind] = 'Grade' AND [ParentId] IS NULL)
                BEGIN
                    DECLARE @country uniqueidentifier = '8A606DD8-DFE1-47B7-80BB-D36D4684CE01';
                    DECLARE @curriculum uniqueidentifier = '8A606DD8-DFE1-47B7-80BB-D36D4684CE02';
                    DECLARE @edition uniqueidentifier = '8A606DD8-DFE1-47B7-80BB-D36D4684CE03';
                    INSERT INTO [ai].[CurriculumNodes] ([Id],[ParentId],[Kind],[Code],[NameAr],[NameEn],[SortOrder],[IsActive],[CreatedAt],[UpdatedAt])
                    VALUES (@country,NULL,'Country','legacy','غير محدد','Unassigned',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET()),
                           (@curriculum,@country,'Curriculum','legacy','منهج قديم','Legacy curriculum',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET()),
                           (@edition,@curriculum,'Edition','legacy','إصدار قديم','Legacy edition',0,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET());
                    UPDATE [ai].[CurriculumNodes] SET [ParentId] = @edition WHERE [Kind] = 'Grade' AND [ParentId] IS NULL;
                    UPDATE [ai].[KnowledgeSources] SET [CurriculumEditionId] = @edition WHERE [CurriculumNodeId] IS NOT NULL;
                END
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurriculumNodes_Kind",
                schema: "ai",
                table: "CurriculumNodes",
                sql: "[Kind] IN ('Country', 'Curriculum', 'Edition', 'Grade', 'Subject', 'Unit', 'Lesson')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurriculumNodes_Parent",
                schema: "ai",
                table: "CurriculumNodes",
                sql: "([Kind] = 'Country' AND [ParentId] IS NULL) OR ([Kind] <> 'Country' AND [ParentId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_OriginalDocuments_SourceId_VersionNumber",
                schema: "ai",
                table: "OriginalDocuments",
                columns: new[] { "SourceId", "VersionNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_KnowledgeSources_CurriculumNodes_CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "CurriculumEditionId",
                principalSchema: "ai",
                principalTable: "CurriculumNodes",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ai].[OriginalDocuments]) OR
                   EXISTS (SELECT 1 FROM [ai].[CurriculumNodes] WHERE [Kind] IN ('Country','Curriculum','Edition')
                     AND [Id] NOT IN ('8A606DD8-DFE1-47B7-80BB-D36D4684CE01','8A606DD8-DFE1-47B7-80BB-D36D4684CE02','8A606DD8-DFE1-47B7-80BB-D36D4684CE03'))
                    THROW 51023, 'Downgrade would discard original-file metadata or new curriculum identities.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_KnowledgeSources_CurriculumNodes_CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropTable(
                name: "OriginalDocuments",
                schema: "ai");

            migrationBuilder.DropIndex(
                name: "IX_KnowledgeSources_CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CurriculumNodes_Kind",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CurriculumNodes_Parent",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.Sql("""
                UPDATE [ai].[CurriculumNodes] SET [ParentId] = NULL
                    WHERE [Kind] = 'Grade' AND [ParentId] = '8A606DD8-DFE1-47B7-80BB-D36D4684CE03';
                DELETE FROM [ai].[CurriculumNodes] WHERE [Id] IN
                    ('8A606DD8-DFE1-47B7-80BB-D36D4684CE03','8A606DD8-DFE1-47B7-80BB-D36D4684CE02','8A606DD8-DFE1-47B7-80BB-D36D4684CE01');
                """);

            migrationBuilder.DropColumn(
                name: "CurriculumEditionId",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurriculumNodes_Kind",
                schema: "ai",
                table: "CurriculumNodes",
                sql: "[Kind] IN ('Grade', 'Subject', 'Unit', 'Lesson')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurriculumNodes_Parent",
                schema: "ai",
                table: "CurriculumNodes",
                sql: "([Kind] = 'Grade' AND [ParentId] IS NULL) OR ([Kind] <> 'Grade' AND [ParentId] IS NOT NULL)");
        }
    }
}
