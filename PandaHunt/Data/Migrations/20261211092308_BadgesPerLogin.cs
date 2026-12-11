using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PandaHunt.Data.Migrations
{
    /// <inheritdoc />
    public partial class BadgesPerLogin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HiddenUserBadges",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiddenUserBadges", x => new { x.UserId, x.Kind });
                    table.ForeignKey(
                        name: "FK_HiddenUserBadges_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserBadges",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    GrantedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Seen = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserBadges", x => new { x.UserId, x.Kind });
                    table.ForeignKey(
                        name: "FK_UserBadges_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Badges used to belong to the player (shared by a team). They go to the login the player belongs to: the one whose
            // id is the player's id (the "kept" member of a team), else the oldest login of that player. Teammates start without.
            migrationBuilder.Sql(@"
INSERT INTO UserBadges (UserId, Kind, GrantedAtUtc, Seen)
SELECT UserId, Kind, GrantedAtUtc, Seen FROM (
    SELECT COALESCE(
               (SELECT u.Id FROM AspNetUsers u WHERE u.Id = b.PlayerId),
               (SELECT u.Id FROM AspNetUsers u WHERE u.PlayerId = b.PlayerId ORDER BY u.RegisteredAtUtc LIMIT 1)) AS UserId,
           b.Kind, b.GrantedAtUtc, b.Seen
    FROM PlayerBadges b)
WHERE UserId IS NOT NULL;");

            migrationBuilder.Sql(@"
INSERT INTO HiddenUserBadges (UserId, Kind)
SELECT UserId, Kind FROM (
    SELECT COALESCE(
               (SELECT u.Id FROM AspNetUsers u WHERE u.Id = h.PlayerId),
               (SELECT u.Id FROM AspNetUsers u WHERE u.PlayerId = h.PlayerId ORDER BY u.RegisteredAtUtc LIMIT 1)) AS UserId,
           h.Kind
    FROM HiddenBadges h)
WHERE UserId IS NOT NULL;");

            migrationBuilder.DropTable(
                name: "HiddenBadges");

            migrationBuilder.DropTable(
                name: "PlayerBadges");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HiddenUserBadges");

            migrationBuilder.DropTable(
                name: "UserBadges");

            migrationBuilder.CreateTable(
                name: "HiddenBadges",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiddenBadges", x => new { x.PlayerId, x.Kind });
                    table.ForeignKey(
                        name: "FK_HiddenBadges_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerBadges",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    GrantedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Seen = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerBadges", x => new { x.PlayerId, x.Kind });
                    table.ForeignKey(
                        name: "FK_PlayerBadges_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }
    }
}
