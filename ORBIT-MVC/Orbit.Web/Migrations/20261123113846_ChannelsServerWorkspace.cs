using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class ChannelsServerWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "JoinCodeExpiresAt",
                schema: "dbo",
                table: "Channels",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JoinCodeHash",
                schema: "dbo",
                table: "Channels",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ChannelPosts",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: 10000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelPosts", x => x.Id);
                    table.CheckConstraint("CK_ChannelPosts_Kind", "[Kind] IN ('Post','Announcement')");
                    table.ForeignKey(
                        name: "FK_ChannelPosts_AspNetUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelPosts_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelComments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelComments", x => x.Id);
                    table.UniqueConstraint("AK_ChannelComments_PostId_Id", x => new { x.PostId, x.Id });
                    table.ForeignKey(
                        name: "FK_ChannelComments_AspNetUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelComments_ChannelComments_PostId_ParentId",
                        columns: x => new { x.PostId, x.ParentId },
                        principalSchema: "dbo",
                        principalTable: "ChannelComments",
                        principalColumns: new[] { "PostId", "Id" });
                    table.ForeignKey(
                        name: "FK_ChannelComments_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelPostFiles",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelPostFiles", x => x.Id);
                    table.CheckConstraint("CK_ChannelPostFiles_Size", "[Size] > 0 AND [Size] <= 5242880");
                    table.ForeignKey(
                        name: "FK_ChannelPostFiles_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelPostLikes",
                schema: "dbo",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelPostLikes", x => new { x.PostId, x.UserId });
                    table.ForeignKey(
                        name: "FK_ChannelPostLikes_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelPostLikes_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelComments_AuthorId",
                schema: "dbo",
                table: "ChannelComments",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelComments_PostId_CreatedAt",
                schema: "dbo",
                table: "ChannelComments",
                columns: new[] { "PostId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelComments_PostId_ParentId",
                schema: "dbo",
                table: "ChannelComments",
                columns: new[] { "PostId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostFiles_PostId",
                schema: "dbo",
                table: "ChannelPostFiles",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostLikes_UserId",
                schema: "dbo",
                table: "ChannelPostLikes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPosts_AuthorId",
                schema: "dbo",
                table: "ChannelPosts",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPosts_ChannelId_CreatedAt",
                schema: "dbo",
                table: "ChannelPosts",
                columns: new[] { "ChannelId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChannelComments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelPostFiles",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelPostLikes",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelPosts",
                schema: "dbo");

            migrationBuilder.DropColumn(
                name: "JoinCodeExpiresAt",
                schema: "dbo",
                table: "Channels");

            migrationBuilder.DropColumn(
                name: "JoinCodeHash",
                schema: "dbo",
                table: "Channels");
        }
    }
}
