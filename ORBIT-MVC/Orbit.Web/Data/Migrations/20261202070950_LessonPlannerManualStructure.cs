using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LessonPlannerManualStructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Curriculum",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Equipment",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FollowUpsJson",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FromDate",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HorizontalIntegration",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriorLearning",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionChallenges",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionImprovements",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionSatisfied",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SessionCount",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "StageRowsJson",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StrategyCode",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StudentNeeds",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ToDate",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitTitle",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerticalIntegration",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Curriculum",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Equipment",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FollowUpsJson",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FromDate",
                schema: "dbo",
                table: "LessonPlans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HorizontalIntegration",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriorLearning",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionChallenges",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionImprovements",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReflectionSatisfied",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SessionCount",
                schema: "dbo",
                table: "LessonPlans",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "StageRowsJson",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StrategyCode",
                schema: "dbo",
                table: "LessonPlans",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StudentNeeds",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ToDate",
                schema: "dbo",
                table: "LessonPlans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitTitle",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerticalIntegration",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LessonPlanTemplates_SessionCount",
                schema: "dbo",
                table: "LessonPlanTemplates",
                sql: "[SessionCount] BETWEEN 1 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LessonPlans_SessionCount",
                schema: "dbo",
                table: "LessonPlans",
                sql: "[SessionCount] BETWEEN 1 AND 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LessonPlanTemplates_SessionCount",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LessonPlans_SessionCount",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "Curriculum",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "Equipment",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "FollowUpsJson",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "FromDate",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "HorizontalIntegration",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "PriorLearning",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "ReflectionChallenges",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "ReflectionImprovements",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "ReflectionSatisfied",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "SessionCount",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "StageRowsJson",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "StrategyCode",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "StudentNeeds",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "ToDate",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "UnitTitle",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "VerticalIntegration",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "Curriculum",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "Equipment",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "FollowUpsJson",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "FromDate",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "HorizontalIntegration",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "PriorLearning",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "ReflectionChallenges",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "ReflectionImprovements",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "ReflectionSatisfied",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "SessionCount",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "StageRowsJson",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "StrategyCode",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "StudentNeeds",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "ToDate",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "UnitTitle",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "VerticalIntegration",
                schema: "dbo",
                table: "LessonPlans");
        }
    }
}
