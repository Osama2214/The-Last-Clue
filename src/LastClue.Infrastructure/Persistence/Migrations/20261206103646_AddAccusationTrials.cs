using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LastClue.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccusationTrials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EvidenceJson",
                table: "AccusationVotes",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "AccusationVotes",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccusationTrials",
                columns: table => new
                {
                    GameId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Round = table.Column<byte>(type: "tinyint", nullable: false),
                    TargetId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Stage = table.Column<byte>(type: "tinyint", nullable: false),
                    FiledAt = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    NotesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BallotsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Guilty = table.Column<bool>(type: "bit", nullable: true),
                    GuiltyVotes = table.Column<byte>(type: "tinyint", nullable: false),
                    InnocentVotes = table.Column<byte>(type: "tinyint", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccusationTrials", x => new { x.GameId, x.Round })
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_AccusationTrials_Round", "[Round] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_AccusationTrials_GamePlayers_GameId_TargetId",
                        columns: x => new { x.GameId, x.TargetId },
                        principalTable: "GamePlayers",
                        principalColumns: new[] { "GameId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccusationTrials_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccusationTrials_GameId_TargetId",
                table: "AccusationTrials",
                columns: new[] { "GameId", "TargetId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccusationTrials");

            migrationBuilder.DropColumn(
                name: "EvidenceJson",
                table: "AccusationVotes");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "AccusationVotes");
        }
    }
}
