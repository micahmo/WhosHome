using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WhosHome.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResumableStop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "PreviousStopLatitude",
                table: "People",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PreviousStopLeftUtc",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PreviousStopLongitude",
                table: "People",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PreviousStopSinceUtc",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "StationaryAnchoredUtc",
                table: "People",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreviousStopLatitude",
                table: "People");

            migrationBuilder.DropColumn(
                name: "PreviousStopLeftUtc",
                table: "People");

            migrationBuilder.DropColumn(
                name: "PreviousStopLongitude",
                table: "People");

            migrationBuilder.DropColumn(
                name: "PreviousStopSinceUtc",
                table: "People");

            migrationBuilder.DropColumn(
                name: "StationaryAnchoredUtc",
                table: "People");
        }
    }
}
