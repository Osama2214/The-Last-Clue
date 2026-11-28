using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LastClue.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGenerationJobTiming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AiWaitMs",
                table: "GenerationJobs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LeaseOwner",
                table: "GenerationJobs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LocalLoadMs",
                table: "GenerationJobs",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AiWaitMs",
                table: "GenerationJobs");

            migrationBuilder.DropColumn(
                name: "LeaseOwner",
                table: "GenerationJobs");

            migrationBuilder.DropColumn(
                name: "LocalLoadMs",
                table: "GenerationJobs");
        }
    }
}
