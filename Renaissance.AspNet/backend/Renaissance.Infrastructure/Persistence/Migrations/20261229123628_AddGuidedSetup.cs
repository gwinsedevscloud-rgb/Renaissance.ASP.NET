using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuidedSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DaysSupplied",
                table: "ren_pharmacy_prescription",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KitName",
                table: "outreach_stock_item",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServicePoints",
                table: "care_program",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "SetupStep",
                table: "care_program",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "outreach_stock_day",
                columns: table => new
                {
                    StockItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateTime>(type: "date", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outreach_stock_day", x => new { x.StockItemId, x.Date });
                    table.ForeignKey(
                        name: "FK_outreach_stock_day_outreach_stock_item_StockItemId",
                        column: x => x.StockItemId,
                        principalTable: "outreach_stock_item",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outreach_stock_day");

            migrationBuilder.DropColumn(
                name: "DaysSupplied",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "KitName",
                table: "outreach_stock_item");

            migrationBuilder.DropColumn(
                name: "ServicePoints",
                table: "care_program");

            migrationBuilder.DropColumn(
                name: "SetupStep",
                table: "care_program");
        }
    }
}
