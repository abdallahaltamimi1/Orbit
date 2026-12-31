using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SmartClassrooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChannelTopics",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelTopics", x => x.Id);
                    table.CheckConstraint("CK_ChannelTopics_Parent", "[ParentId] IS NULL OR [ParentId] <> [Id]");
                    table.CheckConstraint("CK_ChannelTopics_Title", "LEN(LTRIM(RTRIM([Title]))) > 0");
                    table.ForeignKey(
                        name: "FK_ChannelTopics_ChannelTopics_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "dbo",
                        principalTable: "ChannelTopics",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelTopics_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ContentEmbeddings",
                schema: "ai",
                columns: table => new
                {
                    Kind = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    ContentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TextHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Model = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    Vector = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentEmbeddings", x => new { x.Kind, x.ContentId });
                    table.CheckConstraint("CK_ContentEmbeddings_Kind", "[Kind] IN ('Post','Video','LessonPlan')");
                });

            migrationBuilder.CreateTable(
                name: "ContentSuggestions",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentSuggestions", x => x.Id);
                    table.CheckConstraint("CK_ContentSuggestions_Kind", "[Kind] IN ('AssignmentDraft','VideoDetails','AnswerReview')");
                    table.CheckConstraint("CK_ContentSuggestions_Size", "DATALENGTH([ResultJson]) <= 262144");
                    table.ForeignKey(
                        name: "FK_ContentSuggestions_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "EducationalVideos",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Source = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    YouTubeId = table.Column<string>(type: "varchar(11)", unicode: false, maxLength: 11, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ContentType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Seconds = table.Column<int>(type: "int", nullable: true),
                    HasThumbnail = table.Column<bool>(type: "bit", nullable: false),
                    Visibility = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    PublishAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeLevel = table.Column<byte>(type: "tinyint", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Lesson = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    TagsJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationalVideos", x => x.Id);
                    table.CheckConstraint("CK_EducationalVideos_Grade", "[GradeLevel] BETWEEN 1 AND 12");
                    table.CheckConstraint("CK_EducationalVideos_Json", "DATALENGTH([QuestionsJson]) <= 262144 AND DATALENGTH([TagsJson]) <= 4000");
                    table.CheckConstraint("CK_EducationalVideos_Language", "[Language] IN ('ar','en')");
                    table.CheckConstraint("CK_EducationalVideos_Source", "([Source] = 'Upload' AND [YouTubeId] IS NULL AND [ContentType] IS NOT NULL AND [Size] > 0)\nOR ([Source] = 'YouTube' AND LEN([YouTubeId]) = 11 AND [ContentType] IS NULL AND [Size] = 0)");
                    table.CheckConstraint("CK_EducationalVideos_Status", "[Status] IN ('Draft','Published','Removed')");
                    table.CheckConstraint("CK_EducationalVideos_Title", "LEN(LTRIM(RTRIM([Title]))) > 0");
                    table.CheckConstraint("CK_EducationalVideos_Visibility", "[Visibility] IN ('Channels','Platform')");
                    table.ForeignKey(
                        name: "FK_EducationalVideos_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EducationalVideos_SubjectCatalog_SubjectId",
                        column: x => x.SubjectId,
                        principalSchema: "dbo",
                        principalTable: "SubjectCatalog",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubmissionAnswerSets",
                schema: "dbo",
                columns: table => new
                {
                    SubmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnswersJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubmissionAnswerSets", x => x.SubmissionId);
                    table.CheckConstraint("CK_SubmissionAnswerSets_Size", "DATALENGTH([AnswersJson]) <= 131072");
                    table.ForeignKey(
                        name: "FK_SubmissionAnswerSets_AssignmentSubmissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalSchema: "dbo",
                        principalTable: "AssignmentSubmissions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelPostSettings",
                schema: "dbo",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TopicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PinnedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    PublishAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelPostSettings", x => x.PostId);
                    table.ForeignKey(
                        name: "FK_ChannelPostSettings_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelPostSettings_ChannelTopics_TopicId",
                        column: x => x.TopicId,
                        principalSchema: "dbo",
                        principalTable: "ChannelTopics",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelPostSettings_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssignmentSettings",
                schema: "dbo",
                columns: table => new
                {
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TopicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    AcceptsText = table.Column<bool>(type: "bit", nullable: false),
                    AcceptsFiles = table.Column<bool>(type: "bit", nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Rubric = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    VideoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LessonPostId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentSettings", x => x.AssignmentId);
                    table.CheckConstraint("CK_AssignmentSettings_Questions", "DATALENGTH([QuestionsJson]) <= 262144");
                    table.ForeignKey(
                        name: "FK_AssignmentSettings_ChannelPosts_LessonPostId",
                        column: x => x.LessonPostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssignmentSettings_ChannelTopics_TopicId",
                        column: x => x.TopicId,
                        principalSchema: "dbo",
                        principalTable: "ChannelTopics",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssignmentSettings_EducationalAssignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalSchema: "dbo",
                        principalTable: "EducationalAssignments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssignmentSettings_EducationalVideos_VideoId",
                        column: x => x.VideoId,
                        principalSchema: "dbo",
                        principalTable: "EducationalVideos",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "EducationalVideoChannels",
                schema: "dbo",
                columns: table => new
                {
                    VideoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TopicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationalVideoChannels", x => new { x.VideoId, x.ChannelId });
                    table.ForeignKey(
                        name: "FK_EducationalVideoChannels_ChannelTopics_TopicId",
                        column: x => x.TopicId,
                        principalSchema: "dbo",
                        principalTable: "ChannelTopics",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EducationalVideoChannels_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EducationalVideoChannels_EducationalVideos_VideoId",
                        column: x => x.VideoId,
                        principalSchema: "dbo",
                        principalTable: "EducationalVideos",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "EducationalVideoFiles",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VideoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationalVideoFiles", x => x.Id);
                    table.CheckConstraint("CK_EducationalVideoFiles_Size", "[Size] BETWEEN 1 AND 5242880 AND DATALENGTH([Content]) = [Size]");
                    table.ForeignKey(
                        name: "FK_EducationalVideoFiles_EducationalVideos_VideoId",
                        column: x => x.VideoId,
                        principalSchema: "dbo",
                        principalTable: "EducationalVideos",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSettings_LessonPostId",
                schema: "dbo",
                table: "AssignmentSettings",
                column: "LessonPostId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSettings_PublishAt",
                schema: "dbo",
                table: "AssignmentSettings",
                column: "PublishAt",
                filter: "[PublishAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSettings_TopicId",
                schema: "dbo",
                table: "AssignmentSettings",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSettings_VideoId",
                schema: "dbo",
                table: "AssignmentSettings",
                column: "VideoId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostSettings_ChannelId",
                schema: "dbo",
                table: "ChannelPostSettings",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostSettings_PublishAt",
                schema: "dbo",
                table: "ChannelPostSettings",
                column: "PublishAt",
                filter: "[PublishAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostSettings_TopicId",
                schema: "dbo",
                table: "ChannelPostSettings",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelTopics_ChannelId_ParentId_Position",
                schema: "dbo",
                table: "ChannelTopics",
                columns: new[] { "ChannelId", "ParentId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelTopics_ParentId",
                schema: "dbo",
                table: "ChannelTopics",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentSuggestions_OwnerUserId_CreatedAt",
                schema: "ai",
                table: "ContentSuggestions",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideoChannels_ChannelId",
                schema: "dbo",
                table: "EducationalVideoChannels",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideoChannels_TopicId",
                schema: "dbo",
                table: "EducationalVideoChannels",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideoFiles_VideoId",
                schema: "dbo",
                table: "EducationalVideoFiles",
                column: "VideoId");

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideos_OwnerUserId_CreatedAt",
                schema: "dbo",
                table: "EducationalVideos",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideos_PublishAt",
                schema: "dbo",
                table: "EducationalVideos",
                column: "PublishAt",
                filter: "[PublishAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideos_Status_Visibility_GradeLevel_SubjectId",
                schema: "dbo",
                table: "EducationalVideos",
                columns: new[] { "Status", "Visibility", "GradeLevel", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationalVideos_SubjectId",
                schema: "dbo",
                table: "EducationalVideos",
                column: "SubjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssignmentSettings",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelPostSettings",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ContentEmbeddings",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ContentSuggestions",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "EducationalVideoChannels",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "EducationalVideoFiles",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SubmissionAnswerSets",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelTopics",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "EducationalVideos",
                schema: "dbo");
        }
    }
}
