using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PandaHunt.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWebHuntProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WebHuntProgress",
                columns: table => new
                {
                    TaskId = table.Column<int>(type: "INTEGER", nullable: false),
                    PlayerId = table.Column<string>(type: "TEXT", nullable: false),
                    RulesSeenAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Phase1DoneAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Phase2DoneAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Phase3DoneAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    WrongAnswers = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WebHuntProgress", x => new { x.TaskId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_WebHuntProgress_HuntTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "HuntTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WebHuntProgress_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WebHuntProgress_PlayerId",
                table: "WebHuntProgress",
                column: "PlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WebHuntProgress");
        }
    }
}
