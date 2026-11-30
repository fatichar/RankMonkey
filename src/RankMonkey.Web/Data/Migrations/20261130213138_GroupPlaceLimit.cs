using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RankMonkey.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class GroupPlaceLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PlaceId",
                table: "Groups",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Groups_PlaceId",
                table: "Groups",
                column: "PlaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Groups_Places_PlaceId",
                table: "Groups",
                column: "PlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Groups_Places_PlaceId",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Groups_PlaceId",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "PlaceId",
                table: "Groups");
        }
    }
}
