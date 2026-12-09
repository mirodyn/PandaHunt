using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PandaHunt.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveFixedGameSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstPlayerBonusPoints",
                table: "GameSettings");

            migrationBuilder.DropColumn(
                name: "HuntIntro",
                table: "GameSettings");

            migrationBuilder.DropColumn(
                name: "HuntStartsAt",
                table: "GameSettings");

            migrationBuilder.DropColumn(
                name: "PandaFeedingBonusPoints",
                table: "GameSettings");

            migrationBuilder.DropColumn(
                name: "PandaPesteringPenaltyPoints",
                table: "GameSettings");

            migrationBuilder.DropColumn(
                name: "Phase0BonusPoints",
                table: "GameSettings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FirstPlayerBonusPoints",
                table: "GameSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "HuntIntro",
                table: "GameSettings",
                type: "TEXT",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HuntStartsAt",
                table: "GameSettings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PandaFeedingBonusPoints",
                table: "GameSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PandaPesteringPenaltyPoints",
                table: "GameSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Phase0BonusPoints",
                table: "GameSettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }
    }
}
