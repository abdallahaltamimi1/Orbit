using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AdminAccountAuditFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdminAccountAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    PreviousStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    NewStatus = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminAccountAudits", x => x.Id);
                    table.CheckConstraint("CK_AdminAccountAudits_Action", "[Action] IN ('Suspend','Reactivate')");
                    table.CheckConstraint("CK_AdminAccountAudits_DistinctUsers", "[ActorId] <> [TargetId]");
                    table.CheckConstraint("CK_AdminAccountAudits_Transition", "([Action]='Suspend' AND [PreviousStatus]='Active' AND [NewStatus]='Suspended') OR ([Action]='Reactivate' AND [PreviousStatus]='Suspended' AND [NewStatus]='Active')");
                    table.ForeignKey(
                        name: "FK_AdminAccountAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AdminAccountAudits_AspNetUsers_TargetId",
                        column: x => x.TargetId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAccountAudits_ActorId_OccurredAt",
                schema: "dbo",
                table: "AdminAccountAudits",
                columns: new[] { "ActorId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAccountAudits_TargetId_OccurredAt",
                schema: "dbo",
                table: "AdminAccountAudits",
                columns: new[] { "TargetId", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminAccountAudits",
                schema: "dbo");
        }
    }
}
