using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LastClue.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProgression : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TitleCode",
                table: "AspNetUsers",
                type: "varchar(40)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlayerXp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Amount = table.Column<int>(type: "int", nullable: false),
                    BreakdownJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    AwardedAt = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerXp", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.CheckConstraint("CK_PlayerXp_Amount", "[Amount] >= 0");
                    table.ForeignKey(
                        name: "FK_PlayerXp_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerXp_GameId_UserId",
                table: "PlayerXp",
                columns: new[] { "GameId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerXp_UserId_AwardedAt",
                table: "PlayerXp",
                columns: new[] { "UserId", "AwardedAt" });

            // The secret achievements join the latest published settings, so games started from
            // now on can award them. Older versions keep what they had.
            migrationBuilder.Sql("""
                DECLARE @latest uniqueidentifier = (SELECT TOP 1 Id FROM SettingsVersions ORDER BY VersionNo DESC);
                IF @latest IS NOT NULL
                BEGIN
                    DECLARE @secrets TABLE (Code varchar(40), Name nvarchar(80), Metric varchar(40), Minimum int);
                    INSERT INTO @secrets VALUES
                        ('in-the-dark', N'In the Dark', 'blackoutWins', 1),
                        ('whisper-campaign', N'Whisper Campaign', 'tipWins', 1),
                        ('lie-detector', N'Lie Detector', 'contradictionsFound', 3),
                        ('hidden-talent', N'Hidden Talent', 'abilityWins', 1);

                    DECLARE @code varchar(40), @name nvarchar(80), @metric varchar(40), @minimum int;
                    DECLARE secret_cursor CURSOR LOCAL FAST_FORWARD FOR SELECT Code, Name, Metric, Minimum FROM @secrets;
                    OPEN secret_cursor;
                    FETCH NEXT FROM secret_cursor INTO @code, @name, @metric, @minimum;
                    WHILE @@FETCH_STATUS = 0
                    BEGIN
                        IF NOT EXISTS (SELECT 1 FROM AchievementDefinitions WHERE SettingsVersionId = @latest AND Code = @code)
                        BEGIN
                            INSERT INTO AchievementDefinitions (Id, SettingsVersionId, Code, Name, CriteriaJson)
                            VALUES (NEWID(), @latest, @code, @name,
                                CONCAT('{"metric":"', @metric, '","minimum":', @minimum, '}'));
                            UPDATE SettingsVersions
                            SET ValuesJson = JSON_MODIFY(ValuesJson, 'append $.achievements', JSON_QUERY(
                                CONCAT('{"code":"', @code, '","name":"', @name, '","criteria":{"metric":"', @metric, '","minimum":', @minimum, '}}')))
                            WHERE Id = @latest;
                        END
                        FETCH NEXT FROM secret_cursor INTO @code, @name, @metric, @minimum;
                    END
                    CLOSE secret_cursor;
                    DEALLOCATE secret_cursor;
                END
                """);

            // Games finished before XP existed still count: each gives the finish and win XP.
            migrationBuilder.Sql("""
                INSERT INTO PlayerXp (Id, GameId, UserId, Amount, BreakdownJson, AwardedAt)
                SELECT NEWID(), g.Id, p.UserId,
                    CASE WHEN w.Won = 1 THEN 90 ELSE 50 END,
                    CASE WHEN w.Won = 1 THEN '[{"code":"finished","amount":50},{"code":"won","amount":40}]'
                         ELSE '[{"code":"finished","amount":50}]' END,
                    COALESCE(g.CompletedAt, g.CreatedAt)
                FROM Games g
                JOIN GamePlayers p ON p.GameId = g.Id
                CROSS APPLY (SELECT CASE
                    WHEN p.Role = 'Criminal' AND g.Outcome = 'CriminalWin' THEN 1
                    WHEN p.Role <> 'Criminal' AND g.Outcome = 'DetectivesWin' THEN 1
                    ELSE 0 END AS Won) w
                WHERE g.Status = 'Completed' AND g.Outcome IS NOT NULL AND p.DepartedAt IS NULL
                  AND NOT EXISTS (SELECT 1 FROM PlayerXp x WHERE x.GameId = g.Id AND x.UserId = p.UserId);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayerXp");

            migrationBuilder.DropColumn(
                name: "TitleCode",
                table: "AspNetUsers");
        }
    }
}
