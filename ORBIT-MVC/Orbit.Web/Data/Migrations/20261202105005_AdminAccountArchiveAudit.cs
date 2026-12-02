using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AdminAccountArchiveAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AdminAccountAudits_Action",
                schema: "dbo",
                table: "AdminAccountAudits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AdminAccountAudits_Transition",
                schema: "dbo",
                table: "AdminAccountAudits");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AdminAccountAudits_Action",
                schema: "dbo",
                table: "AdminAccountAudits",
                sql: "[Action] IN ('Suspend','Reactivate','ProfileEdit','Archive')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AdminAccountAudits_Transition",
                schema: "dbo",
                table: "AdminAccountAudits",
                sql: "([Action]='Suspend' AND [PreviousStatus]='Active' AND [NewStatus]='Suspended') OR ([Action]='Reactivate' AND [PreviousStatus]='Suspended' AND [NewStatus]='Active') OR ([Action]='ProfileEdit' AND [PreviousStatus]=[NewStatus]) OR ([Action]='Archive' AND [PreviousStatus] IN ('Active','Suspended') AND [NewStatus]='Archived')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.AdminAccountAudits WHERE [Action]='Archive') THROW 51002, 'Cannot remove account archive audit support while archive history exists.', 1;");
            migrationBuilder.DropCheckConstraint(
                name: "CK_AdminAccountAudits_Action",
                schema: "dbo",
                table: "AdminAccountAudits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AdminAccountAudits_Transition",
                schema: "dbo",
                table: "AdminAccountAudits");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AdminAccountAudits_Action",
                schema: "dbo",
                table: "AdminAccountAudits",
                sql: "[Action] IN ('Suspend','Reactivate','ProfileEdit')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AdminAccountAudits_Transition",
                schema: "dbo",
                table: "AdminAccountAudits",
                sql: "([Action]='Suspend' AND [PreviousStatus]='Active' AND [NewStatus]='Suspended') OR ([Action]='Reactivate' AND [PreviousStatus]='Suspended' AND [NewStatus]='Active') OR ([Action]='ProfileEdit' AND [PreviousStatus]=[NewStatus])");
        }
    }
}
