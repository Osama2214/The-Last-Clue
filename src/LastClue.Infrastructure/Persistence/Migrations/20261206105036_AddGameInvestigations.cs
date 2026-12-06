using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LastClue.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameInvestigations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameInvestigations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Round = table.Column<byte>(type: "tinyint", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TargetId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Text = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Found = table.Column<bool>(type: "bit", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameInvestigations", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_GameInvestigations_Round", "[Round] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_GameInvestigations_GamePlayers_GameId_ActorId",
                        columns: x => new { x.GameId, x.ActorId },
                        principalTable: "GamePlayers",
                        principalColumns: new[] { "GameId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GameInvestigations_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameInvestigations_GameId_ActorId",
                table: "GameInvestigations",
                columns: new[] { "GameId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_GameInvestigations_GameId_Round",
                table: "GameInvestigations",
                columns: new[] { "GameId", "Round" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameInvestigations");
        }
    }
}
