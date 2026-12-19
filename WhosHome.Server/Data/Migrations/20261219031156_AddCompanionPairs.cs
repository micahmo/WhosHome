using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WhosHome.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanionPairs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionPairs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FirstPersonId = table.Column<int>(type: "INTEGER", nullable: false),
                    SecondPersonId = table.Column<int>(type: "INTEGER", nullable: false),
                    TogetherSinceUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    PartedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                    PartedFromSinceUtc = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionPairs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompanionPairs_People_FirstPersonId",
                        column: x => x.FirstPersonId,
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CompanionPairs_People_SecondPersonId",
                        column: x => x.SecondPersonId,
                        principalTable: "People",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionPairs_FirstPersonId_SecondPersonId",
                table: "CompanionPairs",
                columns: new[] { "FirstPersonId", "SecondPersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanionPairs_SecondPersonId",
                table: "CompanionPairs",
                column: "SecondPersonId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanionPairs");
        }
    }
}
