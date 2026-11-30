using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RankMonkey.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SharedValuesAndPlaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Answers_StatId",
                table: "Answers");

            migrationBuilder.AddColumn<DateTime>(
                name: "CityPromptDismissedAt",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CountInPlaceRankings",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "HomeCityChangedAt",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HomeCityId",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InvitesOff",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ShowNameOnPlaceBoards",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Invitations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GroupId = table.Column<int>(type: "INTEGER", nullable: false),
                    StatId = table.Column<int>(type: "INTEGER", nullable: true),
                    ToUserId = table.Column<string>(type: "TEXT", nullable: false),
                    FromDeviceId = table.Column<string>(type: "TEXT", nullable: false),
                    FromUserId = table.Column<string>(type: "TEXT", nullable: true),
                    FromNickname = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    FromShareCode = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RespondedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invitations_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NudgeDismissals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Target = table.Column<string>(type: "TEXT", nullable: false),
                    At = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NudgeDismissals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PersonValueHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    LibraryKey = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<double>(type: "REAL", nullable: false),
                    At = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonValueHistory", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PersonValues",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    LibraryKey = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<double>(type: "REAL", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonValues", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Places",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    ParentPlaceId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Places", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Places_Places_ParentPlaceId",
                        column: x => x.ParentPlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlaceFollows",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    PlaceId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlaceFollows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlaceFollows_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_HomeCityId",
                table: "Users",
                column: "HomeCityId");

            migrationBuilder.CreateIndex(
                name: "IX_Answers_StatId_Value",
                table: "Answers",
                columns: new[] { "StatId", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_FromDeviceId_CreatedAt",
                table: "Invitations",
                columns: new[] { "FromDeviceId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_FromUserId_CreatedAt",
                table: "Invitations",
                columns: new[] { "FromUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_GroupId_ToUserId",
                table: "Invitations",
                columns: new[] { "GroupId", "ToUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_ToUserId_Status",
                table: "Invitations",
                columns: new[] { "ToUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_NudgeDismissals_UserId_Target",
                table: "NudgeDismissals",
                columns: new[] { "UserId", "Target" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonValueHistory_UserId_LibraryKey",
                table: "PersonValueHistory",
                columns: new[] { "UserId", "LibraryKey" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonValues_LibraryKey_Value",
                table: "PersonValues",
                columns: new[] { "LibraryKey", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonValues_UserId_LibraryKey",
                table: "PersonValues",
                columns: new[] { "UserId", "LibraryKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlaceFollows_PlaceId",
                table: "PlaceFollows",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_PlaceFollows_UserId_PlaceId",
                table: "PlaceFollows",
                columns: new[] { "UserId", "PlaceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Places_Code",
                table: "Places",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Places_ParentPlaceId",
                table: "Places",
                column: "ParentPlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Places_Slug",
                table: "Places",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Places_HomeCityId",
                table: "Users",
                column: "HomeCityId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Backfill: each signed-in person's shared value per library stat is their latest answer to it
            // across all their groups. "puzzlebest" asks about a puzzle each group chose, so it stays per group.
            migrationBuilder.Sql("""
                INSERT INTO "PersonValues" ("UserId", "LibraryKey", "Kind", "Unit", "Value", "UpdatedAt")
                SELECT "UserId", "LibraryKey", "Kind", "Unit", "Value", "UpdatedAt" FROM (
                    SELECT m."UserId" AS "UserId", s."LibraryKey" AS "LibraryKey", s."Kind" AS "Kind", s."Unit" AS "Unit",
                           a."Value" AS "Value", a."UpdatedAt" AS "UpdatedAt",
                           ROW_NUMBER() OVER (PARTITION BY m."UserId", s."LibraryKey" ORDER BY a."UpdatedAt" DESC, a."Id" DESC) AS "rn"
                    FROM "Answers" a
                    JOIN "Members" m ON m."Id" = a."MemberId"
                    JOIN "Stats" s ON s."Id" = a."StatId"
                    WHERE m."UserId" IS NOT NULL AND s."LibraryKey" IS NOT NULL AND s."LibraryKey" <> 'puzzlebest')
                WHERE "rn" = 1;
                """);

            // Every value those people submitted so far, so progress carries over.
            migrationBuilder.Sql("""
                INSERT INTO "PersonValueHistory" ("UserId", "LibraryKey", "Value", "At")
                SELECT m."UserId", s."LibraryKey", h."Value", h."At"
                FROM "ValueHistory" h
                JOIN "Members" m ON m."Id" = h."MemberId"
                JOIN "Stats" s ON s."Id" = h."StatId"
                WHERE m."UserId" IS NOT NULL AND s."LibraryKey" IS NOT NULL AND s."LibraryKey" <> 'puzzlebest';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Places_HomeCityId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "Invitations");

            migrationBuilder.DropTable(
                name: "NudgeDismissals");

            migrationBuilder.DropTable(
                name: "PersonValueHistory");

            migrationBuilder.DropTable(
                name: "PersonValues");

            migrationBuilder.DropTable(
                name: "PlaceFollows");

            migrationBuilder.DropTable(
                name: "Places");

            migrationBuilder.DropIndex(
                name: "IX_Users_HomeCityId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Answers_StatId_Value",
                table: "Answers");

            migrationBuilder.DropColumn(
                name: "CityPromptDismissedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CountInPlaceRankings",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HomeCityChangedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HomeCityId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "InvitesOff",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ShowNameOnPlaceBoards",
                table: "Users");

            migrationBuilder.CreateIndex(
                name: "IX_Answers_StatId",
                table: "Answers",
                column: "StatId");
        }
    }
}
