using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class LessonChannelPublication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ChannelPosts_Kind",
                schema: "dbo",
                table: "ChannelPosts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ChannelPosts_Kind",
                schema: "dbo",
                table: "ChannelPosts",
                sql: "[Kind] IN ('Post','Announcement','Lesson')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ChannelPosts_Kind",
                schema: "dbo",
                table: "ChannelPosts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ChannelPosts_Kind",
                schema: "dbo",
                table: "ChannelPosts",
                sql: "[Kind] IN ('Post','Announcement')");
        }
    }
}
