using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LastClue.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameIncidents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Round = table.Column<byte>(type: "tinyint", nullable: false),
                    EventKey = table.Column<string>(type: "varchar(40)", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", nullable: false),
                    RecipientId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    At = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameIncidents", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_GameIncidents_Round", "[Round] BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_GameIncidents_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameIncidents_GameId_EventKey",
                table: "GameIncidents",
                columns: new[] { "GameId", "EventKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameIncidents");
        }
    }
}
