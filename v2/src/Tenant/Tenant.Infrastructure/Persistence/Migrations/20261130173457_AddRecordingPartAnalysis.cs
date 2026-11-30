using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tenant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordingPartAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recording_part_analyses",
                columns: table => new
                {
                    recording_part_id = table.Column<int>(type: "integer", nullable: false),
                    projected = table.Column<bool>(type: "boolean", nullable: false),
                    has_model_metadata = table.Column<bool>(type: "boolean", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recording_part_analyses", x => x.recording_part_id);
                    table.ForeignKey(
                        name: "FK_recording_part_analyses_recording_parts_recording_part_id",
                        column: x => x.recording_part_id,
                        principalTable: "recording_parts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recording_part_analyses");
        }
    }
}
