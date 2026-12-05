using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase53AudienceKnowledgeAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Audience",
                schema: "ai",
                table: "KnowledgeSources",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // KEEP EVERY EXISTING PERMISSION EXACTLY AS IT IS TODAY. Until now the classification decided the audience:
            //   * learning material (CurriculumResource, EducationalMaterial) was readable by the school's management, teachers and students
            //     -> 7 = management (1) + teachers (2) + students (4);
            //   * everything else (policies, instructions, a source without a classification) was staff-only
            //     -> 3 = management (1) + teachers (2).
            // Students are never added to a previously staff-only source. Sources of other scopes keep Audience 0 (their scope decides).
            // EXEC(...) because a script runs the new column and the UPDATE in one batch, and SQL Server must not look for the column before it exists.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE [ai].[KnowledgeSources] SET [Audience] = CASE WHEN [SchoolKind] IN (''CurriculumResource'', ''EducationalMaterial'') THEN 7 ELSE 3 END WHERE [Scope] = ''School''')");

            // The two rules are also created through EXEC(...): in a generated script they follow the new column in the same batch.
            migrationBuilder.Sql(
                "EXEC(N'ALTER TABLE [ai].[KnowledgeSources] ADD CONSTRAINT [CK_KnowledgeSources_Audience_Scope] CHECK (([Scope] = ''School'' AND [Audience] BETWEEN 1 AND 7) OR ([Scope] <> ''School'' AND [Audience] = 0))')");

            migrationBuilder.Sql(
                "EXEC(N'ALTER TABLE [ai].[KnowledgeSources] ADD CONSTRAINT [CK_KnowledgeSources_Audience_Values] CHECK ([Audience] BETWEEN 0 AND 7)')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Going back removes the per-source audience; the classification decides again (see AccessPolicy before this migration).
            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_Audience_Scope",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_Audience_Values",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropColumn(
                name: "Audience",
                schema: "ai",
                table: "KnowledgeSources");
        }
    }
}
