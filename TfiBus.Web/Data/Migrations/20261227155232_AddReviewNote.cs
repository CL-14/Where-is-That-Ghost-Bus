using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TfiBus.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewNote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "MissedBusReports",
                type: "TEXT",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "MissedBusReports");
        }
    }
}
